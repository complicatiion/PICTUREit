using System.Collections.ObjectModel;
using PICTUREit.Core.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Files;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Settings;
using SkiaSharp;

namespace PICTUREit.App.ViewModels;

public sealed partial class GalleryItem : ObservableObject
{
    private bool _infoRequested;

    /// <summary>Image file (null for folder tiles).</summary>
    public ImageFileInfo? File { get; init; }

    /// <summary>Subfolder (folder tiles).</summary>
    public string? FolderPath { get; init; }

    public bool IsFolder => FolderPath is not null;

    public bool IsImage => File is not null;

    /// <summary>Index in the main file list (−1 for folders).</summary>
    public required int Index { get; init; }

    public string Name => File?.Name ?? System.IO.Path.GetFileName(FolderPath!.TrimEnd(System.IO.Path.DirectorySeparatorChar));

    public string Path => File?.Path ?? FolderPath!;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isCurrent;

    /// <summary>Hover badge: type, dimensions (read from the header on first hover) and file size.</summary>
    [ObservableProperty]
    private string _badge = "";

    public void RequestInfo()
    {
        if (_infoRequested || File is not { } file)
        {
            return;
        }

        _infoRequested = true;
        Badge = $"{SupportedFormats.TypeName(file.Path)} · {Loc.Size(file.Size)}";
        Task.Run(() =>
        {
            try
            {
                using var codec = SKCodec.Create(file.Path);
                if (codec is null)
                {
                    return;
                }

                var text = $"{codec.Info.Width} × {codec.Info.Height} · {Loc.Size(file.Size)}";
                Avalonia.Threading.Dispatcher.UIThread.Post(() => Badge = text);
            }
            catch (Exception caught)
            {
                PICTUREit.Core.Diagnostics.Log.Debug("GalleryViewModel:67", caught);
            }
        }).Forget("GalleryViewModel background job");
    }
}

public sealed record Crumb(string Name, string Path);

public sealed partial class TypeFilter : ObservableObject
{
    public required string Name { get; init; }

    [ObservableProperty]
    private bool _isActive;
}

/// <summary>One row of the virtualized grid (only visible rows exist as controls).</summary>
public sealed class GalleryRow
{
    public required IReadOnlyList<GalleryItem> Items { get; init; }
}

/// <summary>
/// Folder grid: breadcrumb with subfolders, search, type filters, sorting, tile size, multi-selection with a selection bar,
/// rename (F2) and drag &amp; drop to other apps. Rows are virtualized, so thousands of images scroll smoothly.
/// </summary>
public sealed partial class GalleryViewModel : ObservableObject
{
    private const double Spacing = 8;
    private const double Padding = 12;

    private readonly MainViewModel _main;
    private List<GalleryItem> _all = [];
    private List<GalleryItem> _items = [];
    private int _columns = 6;
    private int _anchor = -1;
    private double _width;

    public GalleryViewModel(MainViewModel main)
    {
        _main = main;
        _tileSize = AppServices.Settings.GalleryTileSize;
        _sortDescending = AppServices.Settings.SortDescending;
        _selectedSort = SortOptions.FirstOrDefault(o => o.Value == AppServices.Settings.SortMode) ?? SortOptions[0];
        Loc.LanguageChanged += () =>
        {
            OnPropertyChanged(nameof(SummaryText));
            OnPropertyChanged(nameof(SelectionText));
        };
    }

    public ObservableCollection<GalleryRow> Rows { get; } = [];

    public ObservableCollection<Crumb> Crumbs { get; } = [];

    public ObservableCollection<TypeFilter> Types { get; } = [];

    public bool HasTypes => Types.Count > 1;

    public IReadOnlyList<LocChoice<string>> SortOptions { get; } =
    [
        new(SortModes.Name, "SortName"),
        new(SortModes.Date, "SortDate"),
        new(SortModes.Size, "SortSize"),
        new(SortModes.Type, "SortType")
    ];

    [ObservableProperty]
    private LocChoice<string> _selectedSort;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortDirectionTip))]
    private bool _sortDescending;

    public string SortDirectionTip => Loc.T(SortDescending ? "TipSortDescending" : "TipSortAscending");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DecodeSize), nameof(TilePresetTip))]
    private int _tileSize;

    /// <summary>Tile presets of the button left of the slider: small, medium, large, extra large.</summary>
    public static readonly int[] TilePresets = [112, 160, 224, 320];

    public string TilePresetTip => Loc.F("TipTilePreset", Loc.T("TilePreset" + Array.FindIndex(TilePresets, p => p >= TileSize) switch
    {
        0 => "S",
        1 => "M",
        2 => "L",
        _ => "XL"
    }));

    /// <summary>Next larger preset; after the largest the smallest again.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void NextTilePreset() => TileSize = TilePresets.FirstOrDefault(p => p > TileSize, TilePresets[0]);

    /// <summary>Actual tile width: the columns fill the row exactly (no gap on the right).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TileHeight))]
    private double _tileWidth = 160;

    public double TileHeight => TileWidth + 30;

    /// <summary>Thumbnail decode size: the tile size rounded to steps so the cache stays useful.</summary>
    public int DecodeSize => TileSize <= 128 ? 160 : TileSize <= 200 ? 256 : 320;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SummaryText), nameof(SelectionText), nameof(IsSingleSelection), nameof(AllSelected))]
    private int _selectedCount;

    public bool HasSelection => SelectedCount > 0;

    public bool IsSingleSelection => SelectedCount == 1;

    public string SummaryText => Loc.F("GalleryCount", _items.Count(i => i.IsImage));

    public string SelectionText => Loc.F("GallerySelectedShort", SelectedCount);

    public string FolderName => _main.Folder is { } f ? Path.GetFileName(f.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } n ? n : f : "";

    public bool CanGoUp => _main.Folder is { } f && !PicturesLibrary.IsToken(f) && (UpOf(f) is not null);

    /// <summary>Library folders (cached for a few seconds; read from disk).</summary>
    private IReadOnlyList<string> Locations
    {
        get
        {
            if (_locations is null || DateTime.UtcNow - _locationsAt > TimeSpan.FromSeconds(5))
            {
                _locations = PicturesLibrary.Locations();
                _locationsAt = DateTime.UtcNow;
            }

            return _locations;
        }
    }

    private IReadOnlyList<string>? _locations;
    private DateTime _locationsAt;

    /// <summary>Folder above: the library for its own folders (library as default), otherwise the parent.</summary>
    private string? UpOf(string folder)
    {
        if (AppServices.Settings.GalleryFolder == GalleryFolders.Library && Locations.Any(l =>
                string.Equals(l.TrimEnd(Path.DirectorySeparatorChar), folder.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)))
        {
            return PicturesLibrary.Token;
        }

        return Directory.GetParent(folder.TrimEnd(Path.DirectorySeparatorChar))?.FullName;
    }

    private static bool Exists(string folder) => PicturesLibrary.IsToken(folder) || Directory.Exists(folder);

    /// <summary>Home button: the default picture folder of the settings.</summary>
    public bool HasHome => _main.DefaultGalleryFolder() is not null;

    public string HomeTip => Loc.F("TipGalleryHome", AppServices.Settings.GalleryFolder == GalleryFolders.Library ? Loc.T("GalLibrary") : AppServices.Settings.GalleryFolder);

    [RelayCommand]
    private async Task GoHome()
    {
        if (_main.DefaultGalleryFolder() is { } home)
        {
            await NavigateAsync(home);
        }
    }

    public event Action<int>? ScrollRequested;

    partial void OnSelectedSortChanged(LocChoice<string> value)
    {
        if (value is null || AppServices.Settings.SortMode == value.Value)
        {
            return;
        }

        AppServices.Settings.SortMode = value.Value;
        AppServices.SaveSettings();
        _main.ResortAsync().Forget("_main.ResortAsync");
    }

    partial void OnSortDescendingChanged(bool value)
    {
        AppServices.Settings.SortDescending = value;
        AppServices.SaveSettings();
        _main.ResortAsync().Forget("_main.ResortAsync");
    }

    partial void OnTileSizeChanged(int value)
    {
        AppServices.Settings.GalleryTileSize = value;
        AppServices.SaveSettings();
        SetWidth(_width, force: true);
    }

    partial void OnSearchChanged(string value) => ApplyFilter();

    /// <summary>Available width changed: recompute columns and the exact tile width.</summary>
    public void SetWidth(double width, bool force = false)
    {
        if (width <= 0)
        {
            return;
        }

        _width = width;
        var usable = width - 2 * Padding - 2; // overlay scrollbar
        var columns = Math.Max(1, (int)((usable + Spacing) / (TileSize + Spacing)));
        TileWidth = Math.Floor((usable - Spacing * (columns - 1)) / columns);
        if (columns != _columns || force)
        {
            _columns = columns;
            LayoutRows();
        }
    }

    public void Rebuild()
    {
        var selected = new HashSet<string>(_all.Where(i => i.IsSelected).Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        var folder = _main.Folder;
        var folders = folder is null ? [] : PicturesLibrary.IsToken(folder) ? PicturesLibrary.Locations() : FolderScanner.Subfolders(folder);
        _all = folders.Select(f => new GalleryItem { FolderPath = f, Index = -1 })
            .Concat(_main.Files.Select((f, i) => new GalleryItem
            {
                File = f,
                Index = i,
                IsSelected = selected.Contains(f.Path),
                IsCurrent = i == _main.CurrentIndex
            })).ToList();

        // Type filter pills: one per file type present.
        var active = Types.Where(t => t.IsActive).Select(t => t.Name).ToHashSet();
        Types.Clear();
        foreach (var name in _main.Files.Select(f => SupportedFormats.TypeName(f.Path)).Distinct().OrderBy(n => n))
        {
            var filter = new TypeFilter { Name = name, IsActive = active.Contains(name) };
            filter.PropertyChanged += (_, _) => ApplyFilter();
            Types.Add(filter);
        }

        OnPropertyChanged(nameof(HasTypes));
        BuildCrumbs();
        OnPropertyChanged(nameof(FolderName));
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(HasHome));
        OnPropertyChanged(nameof(HomeTip));
        ApplyFilter();
    }

    private void BuildCrumbs()
    {
        Crumbs.Clear();
        if (_main.Folder is not { } folder)
        {
            return;
        }

        var library = new Crumb(Loc.T("GalLibrary"), PicturesLibrary.Token);
        if (PicturesLibrary.IsToken(folder))
        {
            Crumbs.Add(library);
            return;
        }

        // Inside a library folder (library chosen as default): "Pictures › folder › …" instead of the full path.
        var root = AppServices.Settings.GalleryFolder == GalleryFolders.Library ? PicturesLibrary.RootOf(folder, Locations) : null;
        var parts = new List<Crumb>();
        var dir = new DirectoryInfo(folder);
        while (dir is not null)
        {
            parts.Add(new Crumb(dir.Parent is null ? dir.FullName.TrimEnd(Path.DirectorySeparatorChar) : dir.Name, dir.FullName));
            if (root is not null && string.Equals(dir.FullName.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(library);
                break;
            }

            dir = dir.Parent;
        }

        parts.Reverse();
        // Long paths: first part, "…", last three.
        if (parts.Count > 5)
        {
            parts = [parts[0], new Crumb("…", parts[^4].Path), .. parts.TakeLast(3)];
        }

        foreach (var crumb in parts)
        {
            Crumbs.Add(crumb);
        }
    }

    private void ApplyFilter()
    {
        var types = Types.Where(t => t.IsActive).Select(t => t.Name).ToHashSet();
        _items = _all.Where(i =>
                (Search.Length == 0 || i.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase)) &&
                (i.IsFolder ? types.Count == 0 : types.Count == 0 || types.Contains(SupportedFormats.TypeName(i.Path))))
            .ToList();
        SelectedCount = _all.Count(i => i.IsSelected);
        OnPropertyChanged(nameof(SummaryText));
        LayoutRows();
    }

    private void LayoutRows()
    {
        Rows.Clear();
        for (var i = 0; i < _items.Count; i += _columns)
        {
            Rows.Add(new GalleryRow { Items = _items.Skip(i).Take(_columns).ToList() });
        }
    }

    public void ScrollToCurrent()
    {
        foreach (var item in _all)
        {
            item.IsCurrent = item.IsImage && item.Index == _main.CurrentIndex;
        }

        var position = _items.FindIndex(i => i.IsCurrent);
        if (position >= 0)
        {
            ScrollRequested?.Invoke(position / Math.Max(1, _columns));
        }
    }

    /// <summary>Keyboard: moves the frame of the current tile (arrows / WASD); Shift extends the selection.</summary>
    public void MoveCursor(int delta, bool shift)
    {
        if (_items.Count == 0)
        {
            return;
        }

        var position = _items.FindIndex(i => i.IsCurrent);
        var target = position < 0 ? 0 : Math.Clamp(position + delta, 0, _items.Count - 1);
        foreach (var i in _all)
        {
            i.IsCurrent = false;
        }

        var item = _items[target];
        item.IsCurrent = true;
        if (shift && item.IsImage)
        {
            if (_anchor < 0)
            {
                _anchor = Math.Max(0, position);
            }

            Click(item, false, true);
        }
        else if (!shift)
        {
            _anchor = target;
        }

        ScrollRequested?.Invoke(target / Math.Max(1, _columns));
    }

    /// <summary>Tiles per row – arrow up/down jump by one row.</summary>
    public int Columns => Math.Max(1, _columns);

    /// <summary>The tile with the keyboard frame (or null).</summary>
    public GalleryItem? CursorItem => _items.FirstOrDefault(i => i.IsCurrent);

    /// <summary>Space: selects or deselects the tile with the frame.</summary>
    public void ToggleCursorSelection()
    {
        if (CursorItem is { IsImage: true } item)
        {
            Click(item, true, false);
        }
    }

    /// <summary>All pictures shown (after search and type filter), in gallery order.</summary>
    public IReadOnlyList<string> AllImagePaths() => _items.Where(i => i.IsImage).Select(i => i.Path).ToList();

    public IReadOnlyList<string> SelectedPaths()
    {
        var selected = _all.Where(i => i.IsSelected && i.IsImage).Select(i => i.Path).ToList();
        if (selected.Count == 0 && _main.CurrentIndex >= 0 && _main.CurrentIndex < _main.Files.Count)
        {
            selected.Add(_main.Files[_main.CurrentIndex].Path);
        }

        return selected;
    }

    /// <summary>Click on a tile: plain = select one, Ctrl = toggle, Shift = range.</summary>
    public void Click(GalleryItem item, bool ctrl, bool shift)
    {
        if (item.IsFolder)
        {
            return;
        }

        var position = _items.IndexOf(item);
        if (shift && _anchor >= 0)
        {
            var (from, to) = (Math.Min(_anchor, position), Math.Max(_anchor, position));
            for (var i = 0; i < _items.Count; i++)
            {
                if (_items[i].IsImage)
                {
                    _items[i].IsSelected = (ctrl && _items[i].IsSelected) || (i >= from && i <= to);
                }
            }
        }
        else if (ctrl)
        {
            item.IsSelected = !item.IsSelected;
            _anchor = position;
        }
        else
        {
            foreach (var i in _all)
            {
                i.IsSelected = ReferenceEquals(i, item);
            }

            _anchor = position;
        }

        SelectedCount = _all.Count(i => i.IsSelected);
    }

    public async Task OpenAsync(GalleryItem item)
    {
        if (item.IsFolder)
        {
            await NavigateAsync(item.Path);
            return;
        }

        foreach (var i in _all)
        {
            i.IsCurrent = ReferenceEquals(i, item);
        }

        await _main.GoToAsync(item.Index);
    }

    [RelayCommand]
    private async Task OpenCrumb(Crumb? crumb)
    {
        if (crumb is not null && Exists(crumb.Path))
        {
            await NavigateAsync(crumb.Path);
        }
    }

    [RelayCommand]
    private async Task GoUp()
    {
        if (_main.Folder is { } folder && !PicturesLibrary.IsToken(folder) && UpOf(folder) is { } up)
        {
            await NavigateAsync(up);
        }
    }

    // ------------------------------------------------------------------------------------------------ folder history

    private readonly Stack<string> _back = new();
    private readonly Stack<string> _forward = new();

    /// <summary>Opens a folder of the gallery and remembers the current one for back / forward.</summary>
    private async Task NavigateAsync(string path)
    {
        if (_main.Folder is { } current && !string.Equals(current, path, StringComparison.OrdinalIgnoreCase))
        {
            _back.Push(current);
            _forward.Clear();
        }

        await _main.OpenPathAsync(path);
    }

    /// <summary>Previous folder (mouse back button, Alt+←, two fingers to the right); without history one folder up.</summary>
    [RelayCommand]
    private async Task Back()
    {
        while (_back.Count > 0)
        {
            var folder = _back.Pop();
            if (Exists(folder))
            {
                if (_main.Folder is { } current)
                {
                    _forward.Push(current);
                }

                await _main.OpenPathAsync(folder);
                return;
            }
        }

        if (_main.Folder is { } f && !PicturesLibrary.IsToken(f) && UpOf(f) is { } parent)
        {
            _forward.Push(f);
            await _main.OpenPathAsync(parent);
        }
    }

    [RelayCommand]
    private async Task Forward()
    {
        while (_forward.Count > 0)
        {
            var folder = _forward.Pop();
            if (Exists(folder))
            {
                if (_main.Folder is { } current)
                {
                    _back.Push(current);
                }

                await _main.OpenPathAsync(folder);
                return;
            }
        }
    }

    /// <summary>Every visible image is selected (the "select all" button shows it in the accent colour).</summary>
    public bool AllSelected => SelectedCount > 0 && _items.Where(i => i.IsImage).All(i => i.IsSelected);

    /// <summary>"Select all" button and Ctrl+A: selects everything, a second time clears the selection.</summary>
    [RelayCommand]
    private void ToggleSelectAll()
    {
        if (AllSelected)
        {
            SelectNone();
        }
        else
        {
            SelectAll();
        }

        OnPropertyChanged(nameof(AllSelected));
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var i in _items.Where(i => i.IsImage))
        {
            i.IsSelected = true;
        }

        SelectedCount = _all.Count(i => i.IsSelected);
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var i in _all)
        {
            i.IsSelected = false;
        }

        SelectedCount = 0;
    }

    [RelayCommand]
    private void ClearTypes()
    {
        foreach (var t in Types)
        {
            t.IsActive = false;
        }
    }

    [RelayCommand]
    private void ToggleSortDirection() => SortDescending = !SortDescending;

    /// <summary>F2 / selection bar: rename the selected (or current) image.</summary>
    [RelayCommand]
    private async Task Rename()
    {
        var paths = SelectedPaths();
        if (paths.Count != 1)
        {
            return;
        }

        var path = paths[0];
        var name = await Dialogs.InputAsync(_main.Host.Window, Loc.T("DlgRenameTitle"), Loc.T("DlgRenameLabel"), Path.GetFileName(path),
            Loc.T("BtnRename"), "IconRenameOutline");
        if (string.IsNullOrWhiteSpace(name) || name == Path.GetFileName(path))
        {
            return;
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            _main.ShowToast(Loc.T("SuffixInvalid"), true);
            return;
        }

        var target = Path.Combine(Path.GetDirectoryName(path)!, name);
        try
        {
            File.Move(path, target);
            await _main.RefreshFolderAsync(target);
        }
        catch (Exception e)
        {
            _main.ShowToast(Loc.F("ErrRename", e.Message), true);
        }
    }
}
