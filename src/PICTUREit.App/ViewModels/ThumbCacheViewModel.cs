using System.Collections.ObjectModel;
using PICTUREit.Core.Diagnostics;
using System.Text;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.ThumbCache;
using SkiaSharp;

namespace PICTUREit.App.ViewModels;

public sealed partial class ThumbItem : ObservableObject
{
    private bool _requested;

    public required ThumbEntry Entry { get; init; }

    public string Title => Entry.FileName ?? Entry.Id;

    public string Format => Entry.DataFormat;

    public string SizeText => Entry.Data.Length > 0 ? Loc.Size(Entry.Data.Length) : "–";

    public string Dimensions => Entry.Width > 0 ? $"{Entry.Width} × {Entry.Height}" : Decoded is { } d ? $"{d.PixelSize.Width} × {d.PixelSize.Height}" : "";

    public string Details => string.Join("  ·  ", new[]
    {
        Entry.Modified?.ToString("g", Loc.Culture),
        Entry.Offset > 0 ? $"0x{Entry.Offset:X}" : null,
        Entry.ChecksumOk == true ? Loc.T("TcChecksumOk") : null
    }.Where(s => !string.IsNullOrEmpty(s)));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Dimensions))]
    private Bitmap? _decoded;

    /// <summary>Thumbnail, decoded on first use (the list is virtualized).</summary>
    public Bitmap? Thumbnail
    {
        get
        {
            if (!_requested && Entry.Data.Length > 0)
            {
                _requested = true;
                Task.Run(() =>
                {
                    try
                    {
                        using var sk = SKBitmap.Decode(Entry.Data);
                        if (sk is null)
                        {
                            return;
                        }

                        using var converted = sk.Copy(SKColorType.Bgra8888) ?? sk;
                        var bitmap = BitmapConvert.ToAvalonia(converted);
                        Dispatcher.UIThread.Post(() =>
                        {
                            Decoded = bitmap;
                            OnPropertyChanged(nameof(Thumbnail));
                        });
                    }
                    catch (Exception caught)
                    {
                        PICTUREit.Core.Diagnostics.Log.Debug("ThumbCacheViewModel:68", caught);
                    }
                }).Forget("ThumbCacheViewModel background job");
            }

            return Decoded;
        }
    }
}

/// <summary>Viewer for thumbcache_*.db / iconcache_*.db and Thumbs.db: list, preview, export (images, CSV).</summary>
public sealed partial class ThumbCacheViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private List<ThumbItem> _all = [];

    public ThumbCacheViewModel(MainViewModel main)
    {
        _main = main;
    }

    public ObservableCollection<ThumbItem> Items { get; } = [];

    [ObservableProperty]
    private string? _path;

    [ObservableProperty]
    private string _kind = "";

    [ObservableProperty]
    private string _version = "";

    [ObservableProperty]
    private ThumbItem? _selected;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private bool _showEmpty;

    [ObservableProperty]
    private bool _isBusy;

    public string Title => Path is null ? Loc.T("TcTitle") : System.IO.Path.GetFileName(Path);

    public string CountText => Loc.F("TcCount", Items.Count, _all.Count(i => !i.Entry.IsEmpty));

    partial void OnSearchChanged(string value) => ApplyFilter();

    partial void OnShowEmptyChanged(bool value) => ApplyFilter();

    public async Task LoadAsync(string path)
    {
        IsBusy = true;
        try
        {
            var file = await Task.Run(() => ThumbCacheReader.Read(path));
            Path = path;
            Kind = file.Kind;
            Version = file.Version;
            _all = file.Entries.Select(e => new ThumbItem { Entry = e }).ToList();
            ApplyFilter();
            Selected = Items.FirstOrDefault();
            OnPropertyChanged(nameof(Title));
            _main.ShowThumbCache();
        }
        catch (Exception e)
        {
            _main.ShowToast(Loc.F("ErrCache", e.Message), true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyFilter()
    {
        Items.Clear();
        foreach (var item in _all.Where(i => (ShowEmpty || !i.Entry.IsEmpty) &&
                                             (Search.Length == 0 || i.Title.Contains(Search, StringComparison.OrdinalIgnoreCase))))
        {
            Items.Add(item);
        }

        OnPropertyChanged(nameof(CountText));
    }

    [RelayCommand]
    private async Task OpenOther()
    {
        var start = Environment.ExpandEnvironmentVariables(@"%LocalAppData%\Microsoft\Windows\Explorer");
        var file = await Dialogs.OpenFileAsync(_main.Host.Window, Loc.T("DlgOpenCacheTitle"),
            [new FilePickerFileType(Loc.T("FileTypeCache")) { Patterns = ["*.db"] }, FilePickerFileTypes.All],
            Path ?? (Directory.Exists(start) ? System.IO.Path.Combine(start, "thumbcache_256.db") : null));
        if (file is not null)
        {
            await LoadAsync(file);
        }
    }

    [RelayCommand]
    private Task ExportSelected() => ExportAsync(Selected is null ? [] : [Selected]);

    [RelayCommand]
    private Task ExportAll() => ExportAsync(Items.Where(i => !i.Entry.IsEmpty).ToList());

    private async Task ExportAsync(IReadOnlyList<ThumbItem> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var folder = await Dialogs.OpenFolderAsync(_main.Host.Window, Loc.T("DlgExportCacheTitle"), Path is null ? null : System.IO.Path.GetDirectoryName(Path));
        if (folder is null)
        {
            return;
        }

        var count = await Task.Run(() =>
        {
            var done = 0;
            foreach (var item in items)
            {
                var ext = item.Format switch { "JPEG" => ".jpg", "PNG" => ".png", "BMP" => ".bmp", _ => ".bin" };
                var name = CopyNamingSafe($"{item.Entry.Number:D5}_{item.Title}");
                try
                {
                    File.WriteAllBytes(System.IO.Path.Combine(folder, name + ext), item.Entry.Data);
                    done++;
                }
                catch (Exception caught)
                {
                    PICTUREit.Core.Diagnostics.Log.Debug("ThumbCacheViewModel:202", caught);
                }
            }

            return done;
        });
        _main.ShowToast(Loc.F("ToastCacheExported", count, folder));
    }

    private static string CopyNamingSafe(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return clean.Length > 120 ? clean[..120] : clean;
    }

    [RelayCommand]
    private async Task ExportCsv()
    {
        if (Path is null)
        {
            return;
        }

        var target = await Dialogs.SaveFileAsync(_main.Host.Window, Loc.T("DlgExportCsvTitle"),
            System.IO.Path.GetFileNameWithoutExtension(Path) + ".csv", [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }], Path, "csv");
        if (target is null)
        {
            return;
        }

        var csv = new StringBuilder();
        csv.AppendLine("Number;Id;FileName;Modified;Offset;EntrySize;Width;Height;Format;DataSize;DataChecksum");
        foreach (var e in _all.Select(i => i.Entry))
        {
            csv.AppendLine(string.Join(';', e.Number, Quote(e.Id), Quote(e.FileName), e.Modified?.ToString("s"), e.Offset, e.EntrySize, e.Width, e.Height,
                e.DataFormat, e.Data.Length, e.DataChecksum is { } c ? c.ToString("x16") : ""));
        }

        await File.WriteAllTextAsync(target, csv.ToString(), new UTF8Encoding(true));
        _main.ShowToast(Loc.F("ToastExported", System.IO.Path.GetFileName(target)));
    }

    private static string Quote(string? s) => s is null ? "" : "\"" + s.Replace("\"", "\"\"") + "\"";

    [RelayCommand]
    private void ShowInExplorer()
    {
        if (Path is not null)
        {
            PICTUREit.Platform.Windows.Shell.ShellActions.ShowInExplorer(Path);
        }
    }
}
