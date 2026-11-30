using System.Collections.ObjectModel;
using PICTUREit.Core.Diagnostics;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Files;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Settings;
using PICTUREit.Platform.Windows.Shell;

namespace PICTUREit.App.ViewModels;

public enum AppMode
{
    Empty,
    Viewer,
    Gallery,
    Edit,
    Settings,
    ThumbCache
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ImageLoader _loader = new();
    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _scanCts;
    private DispatcherTimer? _toastTimer;
    private DispatcherTimer? _rescanTimer;
    private int _loadVersion;
    private AppMode _modeBeforeSettings = AppMode.Empty;

    public IViewHost Host { get; set; } = null!;

    public AppSettings Settings => AppServices.Settings;

    public GalleryViewModel Gallery { get; }

    public SettingsViewModel SettingsPage { get; }

    public ObservableCollection<ImageFileInfo> Files { get; } = [];

    public ObservableCollection<InfoRow> InfoRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewer), nameof(IsGallery), nameof(IsEdit), nameof(IsSettings), nameof(IsEmpty), nameof(ShowViewerChrome),
        nameof(ShowTopBarActions), nameof(IsThumbCache), nameof(ShowBack), nameof(PageTitle), nameof(HasPageTitle), nameof(ShowAnalysisButton))]
    private AppMode _mode = AppMode.Empty;

    public bool IsThumbCache => Mode == AppMode.ThumbCache;

    /// <summary>Settings and the cache viewer have a "Back" button.</summary>
    public bool ShowBack => Mode is AppMode.Settings or AppMode.ThumbCache;

    public string? PageTitle => Mode switch
    {
        AppMode.Settings => Loc.T("TitleSettings"),
        AppMode.ThumbCache => ThumbCache.Title,
        _ => null
    };

    public bool HasPageTitle => PageTitle is not null;

    /// <summary>Extended image analysis (setting, default off).</summary>
    public bool AdvancedTools => Settings.AdvancedTools;

    public bool ShowAnalysisButton => Mode == AppMode.Viewer && AdvancedTools;

    [ObservableProperty]
    private bool _showAnalysis;

    partial void OnShowAnalysisChanged(bool value)
    {
        Analysis.IsActive = value;
        OnPropertyChanged(nameof(DisplayImage));
        Dispatcher.UIThread.Post(() => Host?.Fit(), DispatcherPriority.Background);
    }

    public AnalysisViewModel Analysis { get; }

    public ThumbCacheViewModel ThumbCache { get; }

    /// <summary>What the canvas shows: the analysis rendering when active, otherwise the image.</summary>
    public Bitmap? DisplayImage => ShowAnalysis && Analysis.Override is { } o ? o : Image;

    public ObservableCollection<SendTarget> SendTargets { get; } = [];

    public bool HasSendTargets => SendTargets.Count > 0;

    public bool LockScreenSupported { get; } = PICTUREit.Platform.Windows.Shell.LockScreen.IsSupported;

    public bool IsViewer => Mode == AppMode.Viewer;
    public bool IsGallery => Mode == AppMode.Gallery;
    public bool IsEdit => Mode == AppMode.Edit;
    public bool IsSettings => Mode == AppMode.Settings;
    public bool IsEmpty => Mode == AppMode.Empty;
    public bool ShowViewerChrome => Mode == AppMode.Viewer;

    // Interface elements (settings card "Interface elements"): hidden buttons stay reachable by menu and keys.
    public bool ShowEditButton => Settings.ShowEditButton;
    public bool ShowConvertButton => Settings.ShowConvertButton;
    public bool ShowRotateButtons => Settings.ShowRotateButtons;
    public bool ShowDeleteButton => Settings.ShowDeleteButton;
    public bool ShowCopyButton => Settings.ShowCopyButton;
    public bool ShowGalleryButton => Settings.ShowGalleryButton;
    public bool ShowInfoButton => Settings.ShowInfoButton;
    public bool ShowFilmstripButton => Settings.ShowFilmstripButton;
    public bool ShowCheckerButton => Settings.ShowCheckerButton;
    public bool ShowZoomControls => Settings.ShowZoomControls;

    /// <summary>The interface element switches changed.</summary>
    public void RefreshUiElements()
    {
        foreach (var name in AppSettings.UiElements)
        {
            OnPropertyChanged(name);
        }
    }
    public bool ShowTopBarActions => Mode is AppMode.Viewer or AppMode.Gallery or AppMode.Empty;

    [ObservableProperty]
    private EditViewModel? _edit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage))]
    private Bitmap? _image;

    public bool HasImage => Image is not null;

    /// <summary>The details belong to the current file (not to the previous one while the next is loading).</summary>
    public bool DetailsReady => Details is not null && !IsLoading && CurrentPath is not null && PathEquals(Details.Path, CurrentPath);

    [ObservableProperty]
    private ImageDetails? _details;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText), nameof(HasFiles), nameof(HasMultiple))]
    private int _currentIndex = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private string? _currentPath;

    [ObservableProperty]
    private string? _folder;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _errorText;

    /// <summary>Rotation shown but not yet saved (formats that cannot be rotated losslessly, or immediate saving off).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingRotation))]
    private Orientation _viewOrientation = Orientation.Identity;

    public bool HasPendingRotation => !ViewOrientation.IsIdentity;

    [ObservableProperty]
    private string _zoomText = "100 %";

    [ObservableProperty]
    private double _zoomSlider = 100;

    [ObservableProperty]
    private string? _toast;

    [ObservableProperty]
    private bool _toastIsError;

    [ObservableProperty]
    private bool _showInfo;

    [ObservableProperty]
    private bool _showFilmstrip;

    [ObservableProperty]
    private bool _showCheckerboard;

    [ObservableProperty]
    private bool _isFullScreen;

    public string WindowTitle => CurrentPath is null ? "PICTUREit" : $"{Path.GetFileName(CurrentPath)} – PICTUREit";

    public string FileName => CurrentPath is null ? "" : Path.GetFileName(CurrentPath);

    public bool HasFiles => Files.Count > 0;

    public bool HasMultiple => Files.Count > 1;

    public string PositionText => CurrentIndex >= 0 && Files.Count > 0 ? $"{CurrentIndex + 1} / {Files.Count}" : "";

    public string StatusFormat => Details?.FormatName ?? "";

    public string StatusDimensions => Details is null ? "" : $"{Details.Width} × {Details.Height}";

    public string StatusSize => Details is null ? "" : Loc.Size(Details.FileSize);

    public bool RemoteSessionHint => AppServices.IsRemoteSession;

    public MainViewModel()
    {
        Gallery = new GalleryViewModel(this);
        SettingsPage = new SettingsViewModel(this);
        Analysis = new AnalysisViewModel(this);
        ThumbCache = new ThumbCacheViewModel(this);
        Analysis.OverrideChanged += () => OnPropertyChanged(nameof(DisplayImage));
        AppServices.SettingsChanged += () =>
        {
            OnPropertyChanged(nameof(AdvancedTools));
            OnPropertyChanged(nameof(ShowAnalysisButton));
            if (!AdvancedTools)
            {
                ShowAnalysis = false;
            }
        };
        LoadSendTargetsAsync().Forget("LoadSendTargetsAsync");
        _showInfo = Settings.ShowInfoPanel;
        _showFilmstrip = Settings.ShowFilmstrip;
        _showCheckerboard = Settings.ShowCheckerboard;
        Files.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasFiles));
            OnPropertyChanged(nameof(HasMultiple));
            OnPropertyChanged(nameof(PositionText));
        };
        Loc.LanguageChanged += () =>
        {
            BuildInfo();
            OnPropertyChanged(nameof(StatusSize));
            OnPropertyChanged(nameof(PageTitle));
        };
    }

    partial void OnImageChanged(Bitmap? value)
    {
        Analysis.SetSource(Details?.Path == CurrentPath ? Details?.Texture : null, value);
        OnPropertyChanged(nameof(DisplayImage));
    }

    private async Task LoadSendTargetsAsync()
    {
        var targets = await Task.Run(() => PICTUREit.Platform.Windows.Shell.SendTo.List());
        SendTargets.Clear();
        foreach (var t in targets)
        {
            SendTargets.Add(new SendTarget(t.Name, t.Path, t.IsBluetooth));
        }

        OnPropertyChanged(nameof(HasSendTargets));
    }

    partial void OnDetailsChanged(ImageDetails? value)
    {
        Analysis.SetSource(value?.Texture, Image);
        OnPropertyChanged(nameof(StatusFormat));
        OnPropertyChanged(nameof(StatusDimensions));
        OnPropertyChanged(nameof(StatusSize));
        OnPropertyChanged(nameof(FileName));
        BuildInfo();
    }

    partial void OnCurrentPathChanged(string? value) => OnPropertyChanged(nameof(FileName));

    partial void OnShowInfoChanged(bool value)
    {
        Settings.ShowInfoPanel = value;
        AppServices.SaveSettings();
        Dispatcher.UIThread.Post(() => Host?.Fit(), DispatcherPriority.Background);
    }

    partial void OnShowFilmstripChanged(bool value)
    {
        Settings.ShowFilmstrip = value;
        AppServices.SaveSettings();
    }

    partial void OnShowCheckerboardChanged(bool value)
    {
        Settings.ShowCheckerboard = value;
        AppServices.SaveSettings();
    }

    // ------------------------------------------------------------------------------------------------ opening

    /// <summary>Opens a file (shows it with all images of its folder) or a folder (gallery).</summary>
    public async Task OpenPathAsync(string path)
    {
        if (PicturesLibrary.IsToken(path))
        {
            await LoadFolderAsync(PicturesLibrary.Token, null);
            Mode = AppMode.Gallery;
            return;
        }

        try
        {
            path = Path.GetFullPath(path);
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("MainViewModel:279", caught);
            ShowToast(Loc.T("ErrNotFound"), true);
            return;
        }

        if (Directory.Exists(path))
        {
            await LoadFolderAsync(path, null);
            Mode = AppMode.Gallery;
            return;
        }

        if (!File.Exists(path))
        {
            ShowToast(Loc.F("ErrNotFoundFile", Path.GetFileName(path)), true);
            return;
        }

        if (PICTUREit.Core.ThumbCache.ThumbCacheReader.CanRead(path, ReadHead(path)) && !SupportedFormats.IsImage(path))
        {
            await ThumbCache.LoadAsync(path);
            return;
        }

        var folder = Path.GetDirectoryName(path)!;
        Settings.LastFolder = folder;
        CurrentPath = path;
        Mode = AppMode.Viewer;
        await ShowCurrentAsync(path);
        await LoadFolderAsync(folder, path);
    }

    private static byte[] ReadHead(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var buffer = new byte[512];
            var read = stream.Read(buffer, 0, buffer.Length);
            return buffer[..read];
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("MainViewModel:321", caught);
            return [];
        }
    }

    /// <summary>Shows the thumbnail cache viewer (called by its view model after loading).</summary>
    public void ShowThumbCache()
    {
        if (Mode is not (AppMode.ThumbCache or AppMode.Settings))
        {
            _modeBeforeSettings = Mode;
        }

        Mode = AppMode.ThumbCache;
        OnPropertyChanged(nameof(PageTitle));
    }

    [RelayCommand]
    private async Task OpenThumbCache()
    {
        var start = Environment.ExpandEnvironmentVariables(@"%LocalAppData%\Microsoft\Windows\Explorer");
        var path = await Dialogs.OpenFileAsync(Host.Window, Loc.T("DlgOpenCacheTitle"),
            [new FilePickerFileType(Loc.T("FileTypeCache")) { Patterns = ["*.db"] }, FilePickerFileTypes.All],
            Directory.Exists(start) ? Path.Combine(start, "thumbcache_256.db") : CurrentPath);
        if (path is not null)
        {
            await ThumbCache.LoadAsync(path);
        }
    }

    [RelayCommand]
    private void Back()
    {
        if (Mode == AppMode.Settings)
        {
            CloseSettings();
            return;
        }

        Mode = _modeBeforeSettings is AppMode.Settings or AppMode.ThumbCache ? AppMode.Empty : _modeBeforeSettings;
        if (Mode == AppMode.Empty && CurrentPath is not null)
        {
            Mode = AppMode.Viewer;
        }
    }

    [RelayCommand]
    private async Task SetLockScreen() => await SetBackgroundAsync(desktop: false, lockScreen: true);

    [RelayCommand]
    private async Task SetDesktopAndLockScreen() => await SetBackgroundAsync(desktop: true, lockScreen: true);

    private async Task SetBackgroundAsync(bool desktop, bool lockScreen)
    {
        if (CurrentPath is not { } path)
        {
            return;
        }

        var target = await Task.Run(() => PrepareBackgroundFile(path));
        if (target is null)
        {
            ShowToast(Loc.T("ErrWallpaper"), true);
            return;
        }

        var ok = true;
        if (desktop)
        {
            ok &= await Task.Run(() => ShellActions.SetWallpaper(target));
        }

        if (lockScreen)
        {
            ok &= await PICTUREit.Platform.Windows.Shell.LockScreen.SetAsync(target);
        }

        ShowToast(ok ? Loc.T(desktop ? "ToastBothBackgrounds" : "ToastLockScreen") : Loc.T("ErrLockScreen"), !ok);
    }

    /// <summary>JPEG/PNG/BMP as they are; everything else (and pending rotations) converted to a JPEG in the temp folder.</summary>
    private string? PrepareBackgroundFile(string path)
    {
        try
        {
            var supported = SupportedFormats.Writable(path) is OutputFormat.Jpeg or OutputFormat.Png or OutputFormat.Bmp;
            if (supported && !HasPendingRotation)
            {
                return path;
            }

            Directory.CreateDirectory(AppServices.Paths.TempFolder);
            var target = Path.Combine(AppServices.Paths.TempFolder, $"background_{DateTime.Now:yyyyMMdd_HHmmss}.jpg");
            ImageSaver.Save(path, target, EditState.Initial with { Orientation = ViewOrientation }, null, overwrite: true);
            return target;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("MainViewModel:418", caught);
            return null;
        }
    }

    [RelayCommand]
    private void SendTo(SendTarget? target)
    {
        var files = ActionTargets();
        if (target is null || files.Count == 0)
        {
            return;
        }

        if (!PICTUREit.Platform.Windows.Shell.SendTo.Send(target.Path, files, Host.Handle))
        {
            ShowToast(Loc.F("ErrSendTo", target.Name), true);
        }
    }

    private async Task LoadFolderAsync(string folder, string? select)
    {
        _scanCts?.Cancel();
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        Folder = folder;
        if (PicturesLibrary.IsToken(folder))
        {
            // Library "Pictures": no files of its own, its folders appear as tiles.
            Files.Clear();
            CurrentIndex = -1;
            Gallery.Rebuild();
            return;
        }

        var sort = Settings.SortMode;
        var descending = Settings.SortDescending;
        List<ImageFileInfo> list;
        try
        {
            list = await Task.Run(() =>
            {
                try
                {
                    return FolderScanner.Scan(folder, sort, descending, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return null!;
                }
            });
            if (cts.IsCancellationRequested || list is null)
            {
                return;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cts.IsCancellationRequested)
        {
            return;
        }

        // A file opened via "Open with" may have an extension the scanner skips (hidden file): keep it in the list.
        if (select is not null && !list.Any(f => PathEquals(f.Path, select)) && File.Exists(select))
        {
            var info = new FileInfo(select);
            list.Add(new ImageFileInfo(info.FullName, info.Name, info.Length, info.LastWriteTime));
        }

        Files.Clear();
        foreach (var file in list)
        {
            Files.Add(file);
        }

        var target = select ?? CurrentPath;
        CurrentIndex = target is null ? (Files.Count > 0 ? 0 : -1) : Files.ToList().FindIndex(f => PathEquals(f.Path, target));
        Gallery.Rebuild();
        Watch(folder);
        Preload();
    }

    private static bool PathEquals(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private async Task ShowCurrentAsync(string path)
    {
        var version = ++_loadVersion;
        ErrorText = null;
        ViewOrientation = Orientation.Identity;
        IsLoading = true;
        _loader.Focus(path);
        var loaded = await _loader.LoadAsync(path);
        if (loaded is null && version == _loadVersion && _loader.ErrorFor(path) is null)
        {
            // A queued preload of this picture was skipped a moment before it became the current one: load it now.
            loaded = await _loader.LoadAsync(path);
        }

        if (version != _loadVersion)
        {
            return;
        }

        IsLoading = false;
        if (loaded is null)
        {
            Image = null;
            Details = null;
            var reason = _loader.ErrorFor(path);
            ErrorText = reason switch
            {
                "codec-missing" => Loc.F("ErrCodecMissing", SupportedFormats.TypeName(path)),
                "unsupported" => Loc.T("ErrUnsupported"),
                _ => Loc.F("ErrOpen", reason ?? "")
            };
            return;
        }

        Image = loaded.Bitmap;
        Details = loaded.Details;
        Preload();
    }

    /// <summary>Decodes the neighbors in the background (not in remote sessions with reduced effects).</summary>
    private void Preload()
    {
        var keep = new List<string>();
        if (CurrentPath is not null)
        {
            keep.Add(CurrentPath);
        }

        if (Settings.PreloadNeighbors && !AppServices.ReduceEffects && CurrentIndex >= 0 && Files.Count > 1)
        {
            foreach (var offset in new[] { 1, -1 })
            {
                var i = Wrap(CurrentIndex + offset);
                if (i >= 0 && Files[i].Size <= ImageLoader.PreloadMaxFileSize)
                {
                    keep.Add(Files[i].Path);
                    _loader.LoadAsync(Files[i].Path).Forget("_loader.LoadAsync");
                }
            }
        }

        _loader.Retain(keep, Image);
    }

    private int Wrap(int index)
    {
        if (Files.Count == 0)
        {
            return -1;
        }

        if (Settings.LoopNavigation)
        {
            return ((index % Files.Count) + Files.Count) % Files.Count;
        }

        return index < 0 || index >= Files.Count ? -1 : index;
    }

    // ------------------------------------------------------------------------------------------------ navigation

    public async Task GoToAsync(int index)
    {
        if (index < 0 || index >= Files.Count)
        {
            return;
        }

        if (!await ResolvePendingRotationAsync())
        {
            return;
        }

        CurrentIndex = index;
        CurrentPath = Files[index].Path;
        if (Mode is AppMode.Gallery or AppMode.Empty)
        {
            Mode = AppMode.Viewer;
        }

        await ShowCurrentAsync(CurrentPath);
    }

    public async Task NavigateAsync(int delta)
    {
        if (Mode != AppMode.Viewer || Files.Count == 0)
        {
            return;
        }

        var next = Wrap(CurrentIndex + delta);
        if (next >= 0 && next != CurrentIndex)
        {
            await GoToAsync(next);
        }
    }

    [RelayCommand]
    private Task Next() => NavigateAsync(1);

    [RelayCommand]
    private Task Previous() => NavigateAsync(-1);

    [RelayCommand]
    private Task First() => GoToAsync(0);

    [RelayCommand]
    private Task Last() => GoToAsync(Files.Count - 1);

    [RelayCommand]
    private async Task Open()
    {
        var path = await Dialogs.OpenFileAsync(Host.Window, Loc.T("DlgOpenTitle"), [Dialogs.ImageTypes(), FilePickerFileTypes.All], CurrentPath);
        if (path is not null)
        {
            await OpenPathAsync(path);
        }
    }

    /// <summary>Default picture folder (settings): library token, an existing folder, or null.</summary>
    public string? DefaultGalleryFolder() => Settings.GalleryFolder switch
    {
        "" => null,
        GalleryFolders.Library => PicturesLibrary.Token,
        var path when Directory.Exists(path) => path,
        _ => null
    };

    [RelayCommand]
    private async Task OpenFolder()
    {
        var path = await Dialogs.OpenFolderAsync(Host.Window, Loc.T("DlgOpenFolderTitle"), Folder);
        if (path is not null)
        {
            await OpenPathAsync(path);
        }
    }

    [RelayCommand]
    private async Task ToggleGallery()
    {
        if (Mode == AppMode.Gallery)
        {
            if (CurrentPath is not null)
            {
                Mode = AppMode.Viewer;
            }

            return;
        }

        if (!await ResolvePendingRotationAsync())
        {
            return;
        }

        if (Folder is null)
        {
            // Without a picture: the default picture folder of the settings, otherwise ask.
            if (DefaultGalleryFolder() is { } home)
            {
                await OpenPathAsync(home);
            }
            else
            {
                await OpenFolder();
            }

            return;
        }

        Mode = AppMode.Gallery;
        Gallery.ScrollToCurrent();
    }

    [RelayCommand]
    private void ToggleFullScreen()
    {
        Host.ToggleFullScreen();
        IsFullScreen = Host.IsFullScreen;
    }

    [RelayCommand]
    private void Fit() => Host.Fit();

    [RelayCommand]
    private void ZoomIn() => Host.ZoomIn();

    [RelayCommand]
    private void ZoomOut() => Host.ZoomOut();

    [RelayCommand]
    private void ActualSize() => Host.ActualSize();

    public void OnZoomChanged(double zoom)
    {
        ZoomText = (zoom * 100).ToString(zoom < 0.1 ? "0.#" : "0", Loc.Culture) + " %";
        ZoomSlider = Math.Round(zoom * 100);
    }

    [RelayCommand]
    private void ToggleInfo() => ShowInfo = !ShowInfo;

    [RelayCommand]
    private void ToggleAnalysis() => ShowAnalysis = !ShowAnalysis;

    [RelayCommand]
    private void ToggleFilmstrip() => ShowFilmstrip = !ShowFilmstrip;

    [RelayCommand]
    private void ToggleCheckerboard() => ShowCheckerboard = !ShowCheckerboard;

    [RelayCommand]
    private async Task OpenSettings()
    {
        if (Mode == AppMode.Settings)
        {
            CloseSettings();
            return;
        }

        if (Mode == AppMode.Edit)
        {
            return;
        }

        if (!await ResolvePendingRotationAsync())
        {
            return;
        }

        _modeBeforeSettings = Mode;
        SettingsPage.Refresh();
        Mode = AppMode.Settings;
    }

    [RelayCommand]
    private void CloseSettings()
    {
        Mode = _modeBeforeSettings == AppMode.Settings ? AppMode.Empty : _modeBeforeSettings;
        if (Mode == AppMode.Empty && CurrentPath is not null)
        {
            Mode = AppMode.Viewer;
        }
    }

    /// <summary>Esc: leave full screen, settings, gallery.</summary>
    /// <summary>F1: keyboard overview over the window.</summary>
    [ObservableProperty]
    private bool _showShortcuts;

    public IReadOnlyList<ShortcutGroup> ShortcutGroups => Shortcuts.Build();

    [RelayCommand]
    private void ToggleShortcuts()
    {
        OnPropertyChanged(nameof(ShortcutGroups));
        ShowShortcuts = !ShowShortcuts;
    }

    public async Task EscapeAsync()
    {
        if (ShowShortcuts)
        {
            ShowShortcuts = false;
        }
        else if (IsFullScreen)
        {
            ToggleFullScreen();
        }
        else if (Mode is AppMode.Settings or AppMode.ThumbCache)
        {
            Back();
        }
        else if (Mode == AppMode.Edit && Edit is not null)
        {
            await Edit.CancelCommand.ExecuteAsync(null);
        }
        else if (Mode == AppMode.Gallery && CurrentPath is not null)
        {
            Mode = AppMode.Viewer;
        }
    }

    // ------------------------------------------------------------------------------------------------ rotation in the viewer

    [RelayCommand]
    private Task RotateLeft() => RotateAsync(Orientation.Identity.RotateCounterClockwise());

    [RelayCommand]
    private Task RotateRight() => RotateAsync(Orientation.Identity.RotateClockwise());

    private async Task RotateAsync(Orientation step)
    {
        if (CurrentPath is not { } path || !DetailsReady)
        {
            return;
        }

        ViewOrientation = ViewOrientation.Then(step);
        if (ViewOrientation.IsIdentity)
        {
            return;
        }

        // JPEG: lossless at once (EXIF). PNG/BMP: lossless re-encode at once. Others: keep it as a pending change.
        var lossless = (SupportedFormats.IsJpeg(path) && Settings.LosslessJpegRotation) ||
                       SupportedFormats.Writable(path) is OutputFormat.Png or OutputFormat.Bmp;
        if (Settings.SaveRotationImmediately && lossless)
        {
            await SaveRotationAsync();
        }
    }

    [RelayCommand]
    private async Task SaveRotation()
    {
        if (CurrentPath is { } path && SupportedFormats.Writable(path) is null)
        {
            // TIFF, HEIF … cannot be written: save a copy instead.
            await SaveViewerCopyAsync();
            return;
        }

        if (Settings.ConfirmOverwrite && !(SupportedFormats.IsJpeg(CurrentPath!) && Settings.LosslessJpegRotation))
        {
            var (ok, dontAsk) = await Dialogs.ConfirmAsync(Host.Window, Loc.T("DlgOverwriteTitle"), Loc.F("DlgOverwriteText", FileName),
                Loc.T("BtnOverwrite"), "IconContentSaveOutline", dontAsk: !Settings.IsLocked(nameof(AppSettings.ConfirmOverwrite)));
            if (!ok)
            {
                return;
            }

            if (dontAsk)
            {
                Settings.ConfirmOverwrite = false;
                AppServices.SaveSettings();
            }
        }

        await SaveRotationAsync();
    }

    private async Task SaveRotationAsync()
    {
        if (CurrentPath is not { } path)
        {
            return;
        }

        var state = EditState.Initial with { Orientation = ViewOrientation };
        try
        {
            IsLoading = true;
            await Task.Run(() => ImageSaver.Save(path, path, state, null, overwrite: true));
            await ReloadAsync(path);
            ShowToast(Loc.T("ToastRotationSaved"));
        }
        catch (Exception e)
        {
            ShowToast(Loc.F("ErrSave", e.Message), true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void DiscardRotation() => ViewOrientation = Orientation.Identity;

    /// <summary>Before leaving an image with an unsaved rotation: save, discard or stay.</summary>
    private async Task<bool> ResolvePendingRotationAsync()
    {
        if (!HasPendingRotation)
        {
            return true;
        }

        var choice = await Dialogs.ShowAsync(Host.Window, Loc.T("DlgPendingRotationTitle"), Dialogs.Text(Loc.T("DlgPendingRotationText")),
        [
            new DialogButton("cancel", Loc.T("BtnCancel"), IsCancel: true),
            new DialogButton("discard", Loc.T("BtnDiscard"), "IconClose"),
            new DialogButton("save", Loc.T("BtnSave"), "IconContentSaveOutline", Primary: true)
        ]);
        switch (choice)
        {
            case "save":
                await SaveRotation();
                return !HasPendingRotation;
            case "discard":
                ViewOrientation = Orientation.Identity;
                return true;
            default:
                return false;
        }
    }

    private async Task SaveViewerCopyAsync()
    {
        if (CurrentPath is not { } path || !DetailsReady)
        {
            return;
        }

        try
        {
            var target = CopyNaming.CopyPath(path, Settings.CopySuffix, DateTime.Now,
                SupportedFormats.Writable(path) is null ? SupportedFormats.Extension(ImageSaver.FormatFor(path, Details.HasAlpha)) : null);
            var state = EditState.Initial with { Orientation = ViewOrientation };
            IsLoading = true;
            await Task.Run(() => ImageSaver.Save(path, target, state, null, overwrite: false));
            ViewOrientation = Orientation.Identity;
            ShowToast(Loc.F("ToastSavedAs", Path.GetFileName(target)));
            await RefreshFolderAsync(target);
        }
        catch (Exception e)
        {
            ShowToast(Loc.F("ErrSave", e.Message), true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Shows a file again after it was written (new pixels, new thumbnail).</summary>
    public async Task ReloadAsync(string path)
    {
        ThumbImageInvalidate(path);
        var old = Image;
        // The shown bitmap stays alive until the new one is on screen.
        _loader.Forget(path, old);
        ViewOrientation = Orientation.Identity;
        if (PathEquals(path, CurrentPath ?? ""))
        {
            await ShowCurrentAsync(path);
        }

        if (old is not null && !ReferenceEquals(old, Image))
        {
            old.Dispose();
        }

        var index = Files.ToList().FindIndex(f => PathEquals(f.Path, path));
        if (index >= 0)
        {
            var info = new FileInfo(path);
            Files[index] = new ImageFileInfo(info.FullName, info.Name, info.Length, info.LastWriteTime);
            Gallery.Rebuild();
        }
    }

    private static void ThumbImageInvalidate(string path) => Controls.ThumbImage.Invalidate(path);

    /// <summary>Re-reads the folder and selects <paramref name="select"/> (after "Save as copy").</summary>
    public async Task RefreshFolderAsync(string? select = null)
    {
        if (Folder is null)
        {
            return;
        }

        var keep = CurrentPath;
        await LoadFolderAsync(Folder, keep);
        if (select is not null && Path.GetDirectoryName(select) is { } dir && PathEquals(dir, Folder))
        {
            ThumbImageInvalidate(select);
        }
    }

    // ------------------------------------------------------------------------------------------------ file operations

    public IReadOnlyList<string> ActionTargets() =>
        Mode == AppMode.Gallery ? Gallery.SelectedPaths() : CurrentPath is null ? [] : [CurrentPath];

    [RelayCommand]
    private async Task Delete()
    {
        var targets = ActionTargets();
        if (targets.Count == 0)
        {
            return;
        }

        if (Settings.ConfirmDelete)
        {
            var text = targets.Count == 1 ? Loc.F("DlgDeleteText", Path.GetFileName(targets[0])) : Loc.F("DlgDeleteTextMany", targets.Count);
            var (ok, dontAsk) = await Dialogs.ConfirmAsync(Host.Window, Loc.T("DlgDeleteTitle"), text, Loc.T("BtnDelete"), "IconDeleteOutline",
                danger: true, dontAsk: !Settings.IsLocked(nameof(AppSettings.ConfirmDelete)));
            if (!ok)
            {
                return;
            }

            if (dontAsk)
            {
                Settings.ConfirmDelete = false;
                AppServices.SaveSettings();
            }
        }

        var nextIndex = CurrentIndex;
        var shown = Image;
        if (!ShellActions.MoveToRecycleBin(Host.Handle, targets))
        {
            ShowToast(Loc.T("ErrDelete"), true);
        }

        foreach (var path in targets)
        {
            _loader.Forget(path, shown);
            ThumbImageInvalidate(path);
            var i = Files.ToList().FindIndex(f => PathEquals(f.Path, path));
            if (i >= 0 && !File.Exists(path))
            {
                Files.RemoveAt(i);
            }
        }

        Gallery.Rebuild();
        if (Files.Count == 0)
        {
            Image = null;
            Details = null;
            CurrentPath = null;
            CurrentIndex = -1;
            Mode = Folder is null ? AppMode.Empty : AppMode.Gallery;
            return;
        }

        if (CurrentPath is not null && !File.Exists(CurrentPath))
        {
            ViewOrientation = Orientation.Identity;
            var index = Math.Clamp(nextIndex, 0, Files.Count - 1);
            CurrentIndex = index;
            CurrentPath = Files[index].Path;
            if (Mode == AppMode.Viewer)
            {
                await ShowCurrentAsync(CurrentPath);
            }
        }
        else
        {
            CurrentIndex = Files.ToList().FindIndex(f => PathEquals(f.Path, CurrentPath ?? ""));
        }
    }

    [RelayCommand]
    private Task CopyTo() => TransferAsync(move: false);

    [RelayCommand]
    private Task MoveTo() => TransferAsync(move: true);

    private async Task TransferAsync(bool move)
    {
        var targets = ActionTargets();
        if (targets.Count == 0)
        {
            return;
        }

        var folder = await Dialogs.OpenFolderAsync(Host.Window, Loc.T(move ? "DlgMoveTitle" : "DlgCopyTitle"), Folder);
        if (folder is null || (Folder is not null && PathEquals(folder, Folder) && move))
        {
            return;
        }

        var done = 0;
        string? error = null;
        await Task.Run(() =>
        {
            foreach (var path in targets)
            {
                try
                {
                    var target = CopyNaming.TargetIn(folder, path);
                    if (move)
                    {
                        File.Move(path, target);
                    }
                    else
                    {
                        File.Copy(path, target);
                    }

                    done++;
                }
                catch (Exception e)
                {
                    error = e.Message;
                }
            }
        });

        ShowToast(error is null
            ? Loc.F(move ? "ToastMoved" : "ToastCopied", done, folder)
            : Loc.F("ErrTransfer", error), error is not null);
        if (move)
        {
            foreach (var path in targets)
            {
                _loader.Forget(path, Image);
            }

            if (CurrentPath is not null && !File.Exists(CurrentPath))
            {
                var index = CurrentIndex;
                await LoadFolderAsync(Folder!, null);
                if (Files.Count > 0)
                {
                    await GoToAsync(Math.Clamp(index, 0, Files.Count - 1));
                }
                else
                {
                    Image = null;
                    Details = null;
                    CurrentPath = null;
                    Mode = AppMode.Gallery;
                }
            }
            else
            {
                await RefreshFolderAsync();
            }
        }
        else if (Folder is not null && PathEquals(folder, Folder))
        {
            await RefreshFolderAsync();
        }
    }

    [RelayCommand]
    private async Task CopyImage()
    {
        if (CurrentPath is not { } path)
        {
            return;
        }

        var ok = await Task.Run(() =>
        {
            try
            {
                using var decoded = ImageDecoder.Decode(path, new DecodeOptions { ReadMetadata = false });
                return ClipboardImage.Set(Host.Handle, decoded.Bitmap, path);
            }
            catch (Exception caught)
            {
                PICTUREit.Core.Diagnostics.Log.Debug("MainViewModel:1123", caught);
                return false;
            }
        });
        ShowToast(ok ? Loc.T("ToastCopiedImage") : Loc.T("ErrClipboard"), !ok);
    }

    [RelayCommand]
    private async Task CopyPath()
    {
        if (CurrentPath is not null && Host.Window.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(CurrentPath);
            ShowToast(Loc.T("ToastCopiedPath"));
        }
    }

    [RelayCommand]
    private void ShowInExplorer()
    {
        if (CurrentPath is not null)
        {
            ShellActions.ShowInExplorer(CurrentPath);
        }
        else if (Folder is not null)
        {
            ShellActions.OpenFolder(Folder);
        }
    }

    [RelayCommand]
    private void OpenWith()
    {
        if (CurrentPath is not null)
        {
            ShellActions.OpenWith(Host.Handle, CurrentPath);
        }
    }

    [RelayCommand]
    private void Print()
    {
        if (CurrentPath is not null && !ShellActions.Print(CurrentPath))
        {
            ShowToast(Loc.T("ErrPrint"), true);
        }
    }

    [RelayCommand]
    private async Task SetWallpaper()
    {
        if (CurrentPath is not { } path)
        {
            return;
        }

        var ok = await Task.Run(() =>
        {
            try
            {
                // Windows shows JPEG/PNG/BMP directly; everything else (and rotated views) is converted first.
                var target = path;
                var supported = SupportedFormats.Writable(path) is OutputFormat.Jpeg or OutputFormat.Png or OutputFormat.Bmp;
                if (!supported || HasPendingRotation)
                {
                    Directory.CreateDirectory(AppServices.Paths.TempFolder);
                    target = Path.Combine(AppServices.Paths.TempFolder, "wallpaper.jpg");
                    ImageSaver.Save(path, target, EditState.Initial with { Orientation = ViewOrientation }, null, overwrite: true);
                }

                return ShellActions.SetWallpaper(target);
            }
            catch (Exception caught)
            {
                PICTUREit.Core.Diagnostics.Log.Debug("MainViewModel:1196", caught);
                return false;
            }
        });
        ShowToast(ok ? Loc.T("ToastWallpaper") : Loc.T("ErrWallpaper"), !ok);
    }

    [RelayCommand]
    private Task SaveAs() => SaveImageAsAsync(copyName: false);

    /// <summary>"Save copy as…": like "Save as…", the suggested name carries the copy suffix – also without any change.</summary>
    [RelayCommand]
    private Task SaveCopyAs() => SaveImageAsAsync(copyName: true);

    private async Task SaveImageAsAsync(bool copyName)
    {
        if (CurrentPath is not { } path || !DetailsReady)
        {
            return;
        }

        var ext = Path.GetExtension(path);
        var name = copyName
            ? Path.GetFileNameWithoutExtension(CopyNaming.CopyPath(path, Settings.CopySuffix, DateTime.Now, ext))
            : Path.GetFileNameWithoutExtension(path);
        var target = await Dialogs.SaveFileAsync(Host.Window, Loc.T(copyName ? "DlgSaveCopyAsTitle" : "DlgSaveAsTitle"), name,
            Dialogs.SaveImageTypes(SupportedFormats.Writable(path) is null ? ".png" : ext), path, ext.TrimStart('.'));
        if (target is null)
        {
            return;
        }

        try
        {
            IsLoading = true;
            if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) && ViewOrientation.IsIdentity)
            {
                return; // the open file itself, nothing changed
            }

            var state = EditState.Initial with { Orientation = ViewOrientation };
            if (ViewOrientation.IsIdentity && string.Equals(Path.GetExtension(target), ext, StringComparison.OrdinalIgnoreCase))
            {
                // Nothing changed and the same format: an exact copy (no re-encoding, same quality, metadata kept).
                await Task.Run(() => File.Copy(path, target, overwrite: true));
            }
            else
            {
                await Task.Run(() => ImageSaver.Save(path, target, state, null, overwrite: true));
            }

            ShowToast(Loc.F("ToastSavedAs", Path.GetFileName(target)));
            await RefreshFolderAsync(target);
        }
        catch (Exception e)
        {
            ShowToast(Loc.F("ErrSave", e.Message), true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Convert dialog for the gallery selection, else for the current image.</summary>
    [RelayCommand]
    private void Convert()
    {
        var files = Mode == AppMode.Gallery && Gallery.HasSelection
            ? Gallery.SelectedPaths().Where(File.Exists).ToArray()
            : CurrentPath is { } path ? [path] : [];
        if (files.Length > 0)
        {
            Views.ConvertWindow.Show(new PICTUREit.Core.Cli.CommandLine(PICTUREit.Core.Cli.CliAction.ConvertDialog, files), Host.Window);
        }
    }

    /// <summary>Batch editing: the batch dialog for the gallery selection (or the current picture) with the copied settings or a recipe.</summary>
    [RelayCommand]
    private void Batch()
    {
        var files = Mode == AppMode.Gallery && Gallery.HasSelection
            ? Gallery.SelectedPaths().Where(File.Exists).ToArray()
            : CurrentPath is { } path ? [path] : [];
        if (files.Length > 0)
        {
            Views.ConvertWindow.Show(new PICTUREit.Core.Cli.CommandLine(PICTUREit.Core.Cli.CliAction.Batch, files), Host.Window);
        }
    }

    /// <summary>Collage maker with the gallery selection (or the current picture, or empty).</summary>
    [RelayCommand]
    private void Collage()
    {
        var files = Mode == AppMode.Gallery && Gallery.HasSelection
            ? Gallery.SelectedPaths().Where(File.Exists).ToArray()
            : CurrentPath is { } path ? [path] : [];
        Views.CollageWindow.Open(files, Host.Window);
    }

    [RelayCommand]
    private async Task Resize()
    {
        if (CurrentPath is not { } path || !DetailsReady)
        {
            return;
        }

        var size = ViewOrientation.Apply(Details.Width, Details.Height);
        var vm = new ResizeViewModel(path, size.Width, size.Height, Details.HasAlpha);
        var result = await Views.ResizeDialog.ShowAsync(Host.Window, vm);
        if (result is null)
        {
            return;
        }

        string? target;
        var format = vm.SelectedFormat;
        var extension = SupportedFormats.Extension(format);
        if (result == "copy")
        {
            target = CopyNaming.CopyPath(path, Settings.CopySuffix, DateTime.Now, extension);
        }
        else
        {
            target = await Dialogs.SaveFileAsync(Host.Window, Loc.T("DlgSaveAsTitle"),
                $"{Path.GetFileNameWithoutExtension(path)}_{vm.TargetWidth}x{vm.TargetHeight}", Dialogs.SaveImageTypes(extension), path, extension.TrimStart('.'));
            if (target is null)
            {
                return;
            }

            format = SupportedFormats.Writable(target) ?? format;
        }

        try
        {
            IsLoading = true;
            var orientation = ViewOrientation;
            await Task.Run(() =>
            {
                using var decoded = ImageDecoder.Decode(path);
                using var oriented = orientation.ApplyTo(decoded.Bitmap);
                using var resized = BitmapOps.Resize(oriented, vm.TargetWidth, vm.TargetHeight, vm.SelectedQuality);
                ImageSaver.SaveBitmap(resized, target, format, vm.Quality, decoded.Metadata);
            });
            ShowToast(Loc.F("ToastSavedAs", Path.GetFileName(target)));
            await RefreshFolderAsync(target);
        }
        catch (Exception e)
        {
            ShowToast(Loc.F("ErrSave", e.Message), true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    // ------------------------------------------------------------------------------------------------ slideshow

    /// <summary>
    /// F5 / main menu / gallery: slideshow of the gallery selection (or the whole folder from the current picture);
    /// in the viewer from the current picture.
    /// </summary>
    [RelayCommand]
    private void StartSlideshow()
    {
        if (Mode == AppMode.Gallery && Gallery.HasSelection)
        {
            Views.SlideshowWindow.Start(Gallery.SelectedPaths(), 0, Host.Window, e => ShowToast(e, true));
            return;
        }

        var files = Files.Select(f => f.Path).ToList();
        if (files.Count == 0 && Folder is { } folder && Directory.Exists(folder))
        {
            Views.SlideshowWindow.Start([folder], 0, Host.Window, e => ShowToast(e, true));
            return;
        }

        Views.SlideshowWindow.Start(files, Math.Max(0, CurrentIndex), Host.Window, e => ShowToast(e, true));
    }

    /// <summary>Gallery context menu: slideshow of these pictures or folders.</summary>
    public void StartSlideshow(IReadOnlyList<string> paths, int start = 0) =>
        Views.SlideshowWindow.Start(paths, start, Host.Window, e => ShowToast(e, true));

    /// <summary>Gallery: video of the slideshow (convert dialog, "Slideshow" part).</summary>
    public void CreateSlideshowVideo(IReadOnlyList<string> paths)
    {
        var files = new List<string>();
        foreach (var p in paths)
        {
            files.AddRange(Directory.Exists(p) ? PICTUREit.Core.Slideshow.SlideshowSources.FromFolder(p, Settings.SlideSubfolders) : [p]);
        }

        if (files.Count == 0)
        {
            ShowToast(Loc.T("SlideNoPictures"), true);
            return;
        }

        Views.ConvertWindow.Show(new PICTUREit.Core.Cli.CommandLine(PICTUREit.Core.Cli.CliAction.ConvertDialog, files), Host.Window, slideshow: true);
    }

    // ------------------------------------------------------------------------------------------------ edit mode

    /// <summary>Gallery: opens the one selected picture in the editor.</summary>
    [RelayCommand]
    private async Task EditSelected()
    {
        if (Mode == AppMode.Gallery && Gallery.SelectedPaths() is [var path])
        {
            var index = Files.ToList().FindIndex(f => PathEquals(f.Path, path));
            if (index < 0)
            {
                return;
            }

            await GoToAsync(index);
            for (var i = 0; i < 100 && (IsLoading || Details is null || !PathEquals(Details.Path, path)); i++)
            {
                await Task.Delay(50);
            }
        }

        await StartEdit();
    }

    [RelayCommand]
    private async Task StartEdit()
    {
        // Not while the next image is still loading (the details would belong to the previous one).
        if (CurrentPath is not { } path || Details is null || Mode != AppMode.Viewer || IsLoading ||
            !PathEquals(Details.Path, path))
        {
            return;
        }

        var edit = new EditViewModel(this, path, Details, ViewOrientation);
        Edit = edit;
        Mode = AppMode.Edit;
        await edit.InitializeAsync();
    }

    /// <summary>Called by the editor when it closes (saved or cancelled).</summary>
    public async Task EndEditAsync(string? savedPath)
    {
        var edit = Edit;
        Mode = AppMode.Viewer;
        Edit = null;
        edit?.Dispose();
        ViewOrientation = Orientation.Identity;
        if (savedPath is null)
        {
            return;
        }

        if (CurrentPath is not null && PathEquals(savedPath, CurrentPath))
        {
            await ReloadAsync(savedPath);
        }
        else
        {
            await RefreshFolderAsync(savedPath);
        }
    }

    // ------------------------------------------------------------------------------------------------ info panel

    private void BuildInfo()
    {
        InfoRows.Clear();
        if (Details is not { } d)
        {
            return;
        }

        var culture = Loc.Culture;
        void Header(string key) => InfoRows.Add(new InfoRow(Loc.T(key), "", IsHeader: true));
        void Row(string key, string? value, string? link = null)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                InfoRows.Add(new InfoRow(Loc.T(key), value, Link: link));
            }
        }

        Header("InfoFile");
        Row("InfoName", Path.GetFileName(d.Path));
        Row("InfoFolder", Path.GetDirectoryName(d.Path));
        Row("InfoSize", $"{Loc.Size(d.FileSize)} ({d.FileSize.ToString("N0", culture)} B)");
        Row("InfoModified", d.Modified.ToString("g", culture));
        Row("InfoCreated", d.Created.ToString("g", culture));

        Header("InfoImage");
        Row("InfoFormat", d.FormatName + (d.FrameCount > 1 ? " · " + Loc.F("InfoFrames", d.FrameCount) : ""));
        var mp = d.Width * (double)d.Height / 1_000_000;
        Row("InfoDimensions", $"{d.Width} × {d.Height} px ({mp.ToString(mp < 10 ? "0.0" : "0", culture)} MP)");
        Row("InfoAlpha", d.HasAlpha ? Loc.T("InfoYes") : Loc.T("InfoNo"));
        Row("InfoColorProfile", d.Metadata.IccDescription ?? (d.Metadata.Icc is null ? Loc.T("InfoNoProfile") : "ICC"));
        if (d.SourceOrientation is { IsIdentity: false } o)
        {
            Row("InfoOrientation", "EXIF " + o.ToExif());
        }

        if (d.IsReduced)
        {
            Row("InfoDisplay", Loc.T("InfoReduced"));
        }

        if (d.Metadata.ExifData is { } exif && (exif.HasCameraData || exif.DateTaken is not null || exif.Latitude is not null))
        {
            Header("InfoCamera");
            Row("InfoTaken", exif.DateTaken?.ToString("g", culture));
            Row("InfoCameraModel", exif.Camera);
            Row("InfoLens", exif.LensModel);
            Row("InfoAperture", exif.ApertureText);
            Row("InfoExposure", exif.ExposureText);
            Row("InfoIso", exif.Iso?.ToString(culture));
            Row("InfoFocal", exif.FocalText);
            if (exif.ExposureBias is { } bias && Math.Abs(bias) > 0.001)
            {
                Row("InfoBias", bias.ToString("+0.0;-0.0", culture) + " EV");
            }

            if (exif.Flash is { } flash)
            {
                Row("InfoFlash", flash ? Loc.T("InfoFlashFired") : Loc.T("InfoFlashNone"));
            }

            Row("InfoSoftware", exif.Software);
            if (exif.Latitude is { } lat && exif.Longitude is { } lon)
            {
                var coords = $"{lat.ToString("0.00000", CultureInfo.InvariantCulture)}, {lon.ToString("0.00000", CultureInfo.InvariantCulture)}";
                Row("InfoGps", coords, $"https://www.openstreetmap.org/?mlat={lat.ToString(CultureInfo.InvariantCulture)}&mlon={lon.ToString(CultureInfo.InvariantCulture)}#map=16/{lat.ToString(CultureInfo.InvariantCulture)}/{lon.ToString(CultureInfo.InvariantCulture)}");
            }
        }
    }

    [RelayCommand]
    private async Task CopyInfoValue(InfoRow? row)
    {
        if (row is not null && Host.Window.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(row.Value);
            ShowToast(Loc.T("ToastCopiedValue"));
        }
    }

    [RelayCommand]
    private void OpenLink(InfoRow? row)
    {
        if (row?.Link is { } link)
        {
            ShellActions.OpenUri(link);
        }
    }

    // ------------------------------------------------------------------------------------------------ misc

    public void ShowToast(string text, bool error = false)
    {
        if (error)
        {
            PICTUREit.Core.Diagnostics.Log.Warn(text); // error toasts also go to the log (support)
        }

        Toast = text;
        ToastIsError = error;
        _toastTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(3.5), DispatcherPriority.Background, (_, _) =>
        {
            Toast = null;
            _toastTimer?.Stop();
        });
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(error ? 6 : 3.5);
        _toastTimer.Start();
    }

    /// <summary>Folder changes (other programs, Explorer) refresh the list after a short pause.</summary>
    private void Watch(string folder)
    {
        _watcher?.Dispose();
        _watcher = null;
        try
        {
            var watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            FileSystemEventHandler changed = (_, _) => Dispatcher.UIThread.Post(ScheduleRescan);
            watcher.Created += changed;
            watcher.Deleted += changed;
            watcher.Renamed += (_, _) => Dispatcher.UIThread.Post(ScheduleRescan);
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
        }
        catch (Exception caught)
        {
            // Network drives without change notifications: no live refresh.
            PICTUREit.Core.Diagnostics.Log.Debug("MainViewModel:1505", caught);
        }
    }

    private void ScheduleRescan()
    {
        _rescanTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, async (_, _) =>
        {
            _rescanTimer!.Stop();
            if (Folder is not null && Mode is AppMode.Viewer or AppMode.Gallery)
            {
                await LoadFolderAsync(Folder, CurrentPath);
            }
        });
        _rescanTimer.Stop();
        _rescanTimer.Start();
    }

    public async Task ResortAsync()
    {
        if (Folder is not null)
        {
            await LoadFolderAsync(Folder, CurrentPath);
        }
    }
}
