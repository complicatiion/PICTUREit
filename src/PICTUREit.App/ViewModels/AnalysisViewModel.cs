#pragma warning disable MVVMTK0034 // fields are reset together without raising three render passes
using System.Collections.ObjectModel;
using PICTUREit.Core.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Imaging.Analysis;
using PICTUREit.Core.Imaging.Textures;
using SkiaSharp;

namespace PICTUREit.App.ViewModels;

public sealed record SendTarget(string Name, string Path, bool IsBluetooth);

/// <summary>
/// Extended image analysis: channels, mip levels, array layers / cube faces / volume slices, HDR exposure, linear view,
/// normal-map Z, 3×3 tiling and the pixel inspector. Works on textures (DDS, KTX …) and on ordinary images.
/// </summary>
public sealed partial class AnalysisViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private TextureImage? _texture;
    private Bitmap? _image;
    private TextureSurface? _surface;
    private TextureSurface? _imageSurface;
    private int _renderVersion;
    private bool _active;

    public AnalysisViewModel(MainViewModel main)
    {
        _main = main;
        Loc.LanguageChanged += () => BuildInfo();
    }

    public event Action? OverrideChanged;

    /// <summary>Rendered view (null = show the image unchanged).</summary>
    public Bitmap? Override { get; private set; }

    public ObservableCollection<InfoRow> InfoRows { get; } = [];

    public bool IsActive
    {
        get => _active;
        set
        {
            _active = value;
            if (value)
            {
                Rebuild();
            }
            else
            {
                HasPixel = false;
            }
        }
    }

    public void SetSource(TextureImage? texture, Bitmap? image)
    {
        if (ReferenceEquals(texture, _texture) && ReferenceEquals(image, _image))
        {
            return;
        }

        _texture = texture;
        _image = image;
        _imageSurface = null;
        _mip = 0;
        _layer = 0;
        _face = 0;
        OnPropertyChanged(string.Empty);
        BuildInfo();
        if (_active)
        {
            Rebuild();
        }
    }

    public bool IsTexture => _texture is not null;

    public bool IsHdr => _texture?.IsHdr == true;

    public int MipCount => _texture?.MipCount ?? 1;

    public bool HasMips => MipCount > 1;

    public int MipMax => MipCount - 1;

    public int LayerCount => _texture?.Layers ?? 1;

    public bool HasLayers => LayerCount > 1;

    public int LayerMax => LayerCount - 1;

    public bool IsCube => _texture?.Faces == 6;

    public string LayerLabel => _texture?.Shape == TextureShape.Volume ? Loc.T("AnaSlice") : Loc.T("AnaLayer");

    public IReadOnlyList<string> FaceNames { get; } = ["+X", "−X", "+Y", "−Y", "+Z", "−Z"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MipText))]
    private int _mip;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LayerText))]
    private int _layer;

    [ObservableProperty]
    private int _face;

    public string MipText => _texture is null ? "" : Loc.F("AnaMipText", Mip, TextureImage.MipSize(_texture.Width, Mip), TextureImage.MipSize(_texture.Height, Mip));

    public string LayerText => $"{Layer + 1} / {LayerCount}";

    [ObservableProperty]
    private ChannelMode _channel = ChannelMode.Rgba;

    public bool IsRgba { get => Channel == ChannelMode.Rgba; set { if (value) Channel = ChannelMode.Rgba; } }
    public bool IsRgb { get => Channel == ChannelMode.Rgb; set { if (value) Channel = ChannelMode.Rgb; } }
    public bool IsRed { get => Channel == ChannelMode.Red; set { if (value) Channel = ChannelMode.Red; } }
    public bool IsGreen { get => Channel == ChannelMode.Green; set { if (value) Channel = ChannelMode.Green; } }
    public bool IsBlue { get => Channel == ChannelMode.Blue; set { if (value) Channel = ChannelMode.Blue; } }
    public bool IsAlpha { get => Channel == ChannelMode.Alpha; set { if (value) Channel = ChannelMode.Alpha; } }
    public bool IsLuminance { get => Channel == ChannelMode.Luminance; set { if (value) Channel = ChannelMode.Luminance; } }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExposureText))]
    private double _exposure = AppServices.Settings.HdrExposure;

    public string ExposureText => (Exposure >= 0 ? "+" : "") + Exposure.ToString("0.0", Loc.Culture) + " EV";

    [ObservableProperty]
    private bool _showLinear;

    [ObservableProperty]
    private bool _normalZ;

    [ObservableProperty]
    private bool _tiling;

    partial void OnMipChanged(int value) => Rebuild();

    partial void OnLayerChanged(int value) => Rebuild();

    partial void OnFaceChanged(int value) => Rebuild();

    partial void OnChannelChanged(ChannelMode value)
    {
        OnPropertyChanged(nameof(IsRgba));
        OnPropertyChanged(nameof(IsRgb));
        OnPropertyChanged(nameof(IsRed));
        OnPropertyChanged(nameof(IsGreen));
        OnPropertyChanged(nameof(IsBlue));
        OnPropertyChanged(nameof(IsAlpha));
        OnPropertyChanged(nameof(IsLuminance));
        Rebuild();
    }

    partial void OnExposureChanged(double value)
    {
        AppServices.Settings.HdrExposure = value;
        Rebuild();
    }

    partial void OnShowLinearChanged(bool value) => Rebuild();

    partial void OnNormalZChanged(bool value) => Rebuild();

    partial void OnTilingChanged(bool value) => Rebuild();

    [RelayCommand]
    private void ResetView()
    {
        Channel = ChannelMode.Rgba;
        Exposure = 0;
        ShowLinear = false;
        NormalZ = false;
        Tiling = false;
        Mip = 0;
    }

    private AnalysisOptions Options => new()
    {
        Channel = Channel,
        Exposure = (float)Exposure,
        ShowLinearAsSrgb = ShowLinear,
        ReconstructNormalZ = NormalZ,
        Tiling = Tiling ? 3 : 1
    };

    /// <summary>Renders the current selection in the background.</summary>
    private void Rebuild()
    {
        if (!_active)
        {
            return;
        }

        var version = ++_renderVersion;
        var texture = _texture;
        var image = _image;
        var options = Options;
        var (mip, layer, face) = (Mip, Layer, Face);
        if (texture is null && image is null)
        {
            SetOverride(null);
            return;
        }

        var plain = options.IsDefault && (texture is null || (mip == 0 && layer == 0 && face == 0 && !texture.IsHdr));
        Task.Run(() =>
        {
            try
            {
                TextureSurface surface;
                if (texture is not null)
                {
                    surface = texture.Surface(mip, layer, face);
                }
                else
                {
                    surface = _imageSurface ??= SurfaceFromBitmap(image!);
                }

                SKBitmap? rendered = plain ? null : AnalysisRenderer.Render(surface, options);
                var avalonia = rendered is null ? null : BitmapConvert.ToAvalonia(rendered);
                rendered?.Dispose();
                Dispatcher.UIThread.Post(() =>
                {
                    if (version != _renderVersion)
                    {
                        avalonia?.Dispose();
                        return;
                    }

                    _surface = surface;
                    SetOverride(avalonia);
                });
            }
            catch (Exception e)
            {
                Dispatcher.UIThread.Post(() => _main.ShowToast(Loc.F("ErrOpen", e.Message), true));
            }
        }).Forget("AnalysisViewModel background job");
    }

    private void SetOverride(Bitmap? bitmap)
    {
        var old = Override;
        Override = bitmap;
        OverrideChanged?.Invoke();
        if (old is not null && !ReferenceEquals(old, bitmap))
        {
            Dispatcher.UIThread.Post(old.Dispose, DispatcherPriority.Background);
        }
    }

    private static unsafe TextureSurface SurfaceFromBitmap(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        using var sk = BitmapOps.Create(size.Width, size.Height);
        bitmap.CopyPixels(new PixelRect(size), sk.GetPixels(), sk.RowBytes * size.Height, sk.RowBytes);
        return AnalysisRenderer.FromBitmap(sk);
    }

    // ------------------------------------------------------------------------------------------------ pixel inspector

    [ObservableProperty]
    private bool _hasPixel;

    [ObservableProperty]
    private string _pixelPosition = "";

    [ObservableProperty]
    private string _pixelText = "";

    [ObservableProperty]
    private IBrush? _pixelBrush;

    /// <summary>Pointer position as fraction of the shown image (−1 = outside).</summary>
    public void Inspect(double fx, double fy)
    {
        var surface = _surface;
        if (!_active || surface is null || fx < 0 || fy < 0 || fx >= 1 || fy >= 1)
        {
            HasPixel = false;
            return;
        }

        var tiles = Tiling ? 3 : 1;
        var x = (int)(fx * tiles * surface.Width) % surface.Width;
        var y = (int)(fy * tiles * surface.Height) % surface.Height;
        var (rgba8, f, hex) = AnalysisRenderer.Describe(surface, x, y);
        PixelPosition = $"{x}, {y}";
        PixelText = surface.IsHdr ? f : $"{rgba8}   {hex}";
        var (r, g, b, a) = surface.Pixel(x, y);
        PixelBrush = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(a, 0, 1) * 255), ToByte(r, surface.IsHdr), ToByte(g, surface.IsHdr), ToByte(b, surface.IsHdr)));
        HasPixel = true;
    }

    private static byte ToByte(float v, bool linear) =>
        (byte)(Math.Clamp(linear ? TextureImage.LinearToSrgb(Math.Clamp(v, 0, 1)) : v, 0, 1) * 255 + 0.5f);

    // ------------------------------------------------------------------------------------------------ info and export

    private void BuildInfo()
    {
        InfoRows.Clear();
        if (_texture is not { } t)
        {
            return;
        }

        void Add(string label, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                InfoRows.Add(new InfoRow(label, value));
            }
        }

        Add(Loc.T("AnaContainer"), t.Container + (t.Supercompression is { } sc ? $" ({sc})" : ""));
        Add(Loc.T("AnaFormat"), t.Format.Name);
        Add(Loc.T("AnaCompression"), t.Format.Compressed ? t.Format.Family : Loc.T("AnaUncompressed"));
        if (t.Format.Compressed && t.Format.BlockWidth > 1)
        {
            Add(Loc.T("AnaBlock"), $"{t.Format.BlockWidth} × {t.Format.BlockHeight} · {t.Format.BytesPerBlock} B");
        }

        Add(Loc.T("AnaSize"), $"{t.Width} × {t.Height}");
        Add(Loc.T("AnaMips"), t.MipCount.ToString(Loc.Culture));
        Add(Loc.T("AnaShape"), t.Shape switch
        {
            TextureShape.Cube => Loc.T("AnaCube"),
            TextureShape.CubeArray => Loc.F("AnaCubeArray", t.Layers),
            TextureShape.Array => Loc.F("AnaArray", t.Layers),
            TextureShape.Volume => Loc.F("AnaVolume", t.Layers),
            _ => Loc.T("Ana2D")
        });
        Add(Loc.T("AnaColorSpace"), t.IsHdr ? Loc.T("AnaLinearFloat") : t.Format.Srgb ? "sRGB" : Loc.T("AnaUnorm"));
        Add(Loc.T("AnaAlpha"), t.AlphaMode ?? (t.Format.HasAlpha ? Loc.T("AnaAlphaYes") : Loc.T("AnaAlphaNo")));
    }

    /// <summary>Saves the current view (channel, mip, exposure …) as PNG.</summary>
    [RelayCommand]
    private async Task ExportView()
    {
        if (_surface is not { } surface || _main.CurrentPath is not { } path)
        {
            return;
        }

        var suffix = HasMips ? $"_mip{Mip}" : "";
        suffix += Channel != ChannelMode.Rgba ? "_" + Channel.ToString().ToLowerInvariant() : "";
        var target = await Dialogs.SaveFileAsync(_main.Host.Window, Loc.T("DlgExportViewTitle"),
            Path.GetFileNameWithoutExtension(path) + suffix + ".png", [new Avalonia.Platform.Storage.FilePickerFileType("PNG") { Patterns = ["*.png"] }],
            path, "png");
        if (target is null)
        {
            return;
        }

        var options = Options with { Tiling = 1 };
        var ok = await Task.Run(() =>
        {
            try
            {
                using var bitmap = AnalysisRenderer.Render(surface, options);
                File.WriteAllBytes(target, ImageEncoder.Encode(bitmap, OutputFormat.Png, 100));
                return true;
            }
            catch (Exception caught)
            {
                PICTUREit.Core.Diagnostics.Log.Debug("AnalysisViewModel:381", caught);
                return false;
            }
        });
        _main.ShowToast(ok ? Loc.F("ToastExported", Path.GetFileName(target)) : Loc.T("ErrExport"), !ok);
    }

    /// <summary>Saves every mip level (of the current layer/face) as PNG into a folder.</summary>
    [RelayCommand]
    private async Task ExportMips()
    {
        if (_texture is not { } t || _main.CurrentPath is not { } path)
        {
            return;
        }

        var folder = await Dialogs.OpenFolderAsync(_main.Host.Window, Loc.T("DlgExportMipsTitle"), Path.GetDirectoryName(path));
        if (folder is null)
        {
            return;
        }

        var (layer, face) = (Layer, Face);
        var options = Options with { Tiling = 1 };
        var count = await Task.Run(() =>
        {
            var done = 0;
            for (var mip = 0; mip < t.MipCount; mip++)
            {
                try
                {
                    using var bitmap = AnalysisRenderer.Render(t.Surface(mip, layer, face), options);
                    var name = $"{Path.GetFileNameWithoutExtension(path)}_mip{mip}.png";
                    File.WriteAllBytes(Path.Combine(folder, name), ImageEncoder.Encode(bitmap, OutputFormat.Png, 100));
                    done++;
                }
                catch (Exception caught)
                {
                    PICTUREit.Core.Diagnostics.Log.Debug("AnalysisViewModel:418", caught);
                }
            }

            return done;
        });
        _main.ShowToast(Loc.F("ToastMipsExported", count, folder));
    }
}
