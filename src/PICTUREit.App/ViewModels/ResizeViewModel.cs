using System.Globalization;
using PICTUREit.Core.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;

namespace PICTUREit.App.ViewModels;

/// <summary>Label for combo boxes (non-generic, so XAML templates can bind to it).</summary>
public interface IChoice
{
    string Label { get; }

    string? Tag { get; }
}

public sealed record Choice<T>(T Value, string Label) : IChoice
{
    public string? Tag => Value?.ToString();
}

/// <summary>"Resize image": pixels or percent, linked aspect ratio, powers of two for textures, interpolation, file type, quality.</summary>
public sealed partial class ResizeViewModel : ObservableObject
{
    private readonly string _path;
    private bool _updating;
    private CancellationTokenSource? _estimateCts;

    public ResizeViewModel(string path, int width, int height, bool hasAlpha)
    {
        _path = path;
        OriginalWidth = width;
        OriginalHeight = height;
        _width = width;
        _height = height;
        var preferred = SupportedFormats.Writable(path) ?? (hasAlpha ? OutputFormat.Png : OutputFormat.Jpeg);
        _format = Formats.First(f => f.Value == preferred);
        _interpolation = Interpolations[0];
        _quality = preferred == OutputFormat.Webp ? AppServices.Settings.WebpQuality : AppServices.Settings.JpegQuality;
        try
        {
            CurrentSize = Loc.Size(new FileInfo(path).Length);
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("ResizeViewModel:46", caught);
            CurrentSize = "";
        }

        Estimate();
    }

    public int OriginalWidth { get; }
    public int OriginalHeight { get; }

    public string CurrentText => $"{OriginalWidth} × {OriginalHeight} px · {CurrentSize} · {SupportedFormats.TypeName(_path)}";

    public string CurrentSize { get; }

    public IReadOnlyList<Choice<OutputFormat>> Formats { get; } =
    [
        new(OutputFormat.Jpeg, "JPEG"),
        new(OutputFormat.Png, "PNG"),
        new(OutputFormat.Webp, "WebP"),
        new(OutputFormat.Bmp, "BMP")
    ];

    public IReadOnlyList<Choice<ResampleQuality>> Interpolations { get; } =
    [
        new(ResampleQuality.High, Loc.T("ResizeHigh")),
        new(ResampleQuality.Medium, Loc.T("ResizeBilinear")),
        new(ResampleQuality.Nearest, Loc.T("ResizeNearest"))
    ];

    [ObservableProperty]
    private bool _usePercent;

    [ObservableProperty]
    private int _width;

    [ObservableProperty]
    private int _height;

    [ObservableProperty]
    private double _percent = 100;

    [ObservableProperty]
    private bool _keepAspect = true;

    [ObservableProperty]
    private bool _powerOfTwo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuality))]
    private Choice<OutputFormat> _format;

    [ObservableProperty]
    private Choice<ResampleQuality> _interpolation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QualityText))]
    private int _quality;

    [ObservableProperty]
    private string _newText = "";

    public bool UsePixels
    {
        get => !UsePercent;
        set => UsePercent = !value;
    }

    public bool HasQuality => Format.Value is OutputFormat.Jpeg or OutputFormat.Webp;

    public string QualityText => Loc.F("ResizeQualityValue", Quality);

    public OutputFormat SelectedFormat => Format.Value;

    public ResampleQuality SelectedQuality => Interpolation.Value;

    public int TargetWidth => Math.Max(1, Width);

    public int TargetHeight => Math.Max(1, Height);

    partial void OnUsePercentChanged(bool value) => OnPropertyChanged(nameof(UsePixels));

    partial void OnWidthChanged(int value)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        if (KeepAspect && !PowerOfTwo)
        {
            Height = Math.Max(1, (int)Math.Round(value * (double)OriginalHeight / OriginalWidth));
        }

        Percent = Math.Round(value * 100.0 / OriginalWidth, 1);
        _updating = false;
        Estimate();
    }

    partial void OnHeightChanged(int value)
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        if (KeepAspect && !PowerOfTwo)
        {
            Width = Math.Max(1, (int)Math.Round(value * (double)OriginalWidth / OriginalHeight));
            Percent = Math.Round(Width * 100.0 / OriginalWidth, 1);
        }

        _updating = false;
        Estimate();
    }

    partial void OnPercentChanged(double value)
    {
        if (_updating || value <= 0)
        {
            return;
        }

        _updating = true;
        Width = Math.Max(1, (int)Math.Round(OriginalWidth * value / 100));
        Height = Math.Max(1, (int)Math.Round(OriginalHeight * value / 100));
        _updating = false;
        Estimate();
    }

    partial void OnPowerOfTwoChanged(bool value)
    {
        if (!value)
        {
            return;
        }

        _updating = true;
        Width = CropMath.NearestPowerOfTwo(Width);
        Height = CropMath.NearestPowerOfTwo(Height);
        _updating = false;
        Estimate();
    }

    partial void OnFormatChanged(Choice<OutputFormat> value)
    {
        Quality = value.Value == OutputFormat.Webp ? AppServices.Settings.WebpQuality : AppServices.Settings.JpegQuality;
        Estimate();
    }

    partial void OnQualityChanged(int value) => Estimate();

    partial void OnInterpolationChanged(Choice<ResampleQuality> value) => Estimate();

    /// <summary>Rounds the current values to powers of two (used by the "snap" button).</summary>
    public void SnapNow()
    {
        Width = CropMath.NearestPowerOfTwo(Width);
        Height = CropMath.NearestPowerOfTwo(Height);
    }

    /// <summary>Encodes a reduced copy in the background to estimate the new file size.</summary>
    private void Estimate()
    {
        _estimateCts?.Cancel();
        var cts = new CancellationTokenSource();
        _estimateCts = cts;
        var (w, h, format, quality, interpolation) = (TargetWidth, TargetHeight, SelectedFormat, Quality, SelectedQuality);
        NewText = $"{w} × {h} px · … · {Format.Label}";
        Task.Run(async () =>
        {
            // Cancellation must not leave this lambda as an exception (debugger "user-unhandled").
            try
            {
                await Task.Delay(250).ConfigureAwait(false);
                if (cts.IsCancellationRequested)
                {
                    return;
                }

                long bytes;
                using (var decoded = ImageDecoder.Decode(_path, new DecodeOptions { MaxDimension = 1024, ReadMetadata = false }, cts.Token))
                {
                    // Encode at most ~1 MP and scale the size up by the pixel ratio.
                    var sample = Math.Min(1.0, Math.Sqrt(1_000_000.0 / ((double)w * h)));
                    var sw = Math.Max(1, (int)(w * sample));
                    var sh = Math.Max(1, (int)(h * sample));
                    using var resized = BitmapOps.Resize(decoded.Bitmap, sw, sh, interpolation);
                    var data = ImageEncoder.Encode(resized, format, quality);
                    bytes = (long)(data.Length / (sample * sample));
                }

                if (cts.IsCancellationRequested)
                {
                    return;
                }

                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (!cts.IsCancellationRequested)
                    {
                        NewText = $"{w} × {h} px · ≈ {Loc.Size(bytes)} · {Format.Label}";
                    }
                });
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception caught)
            {
                // estimate only
                PICTUREit.Core.Diagnostics.Log.Debug("ResizeViewModel:256", caught);
            }
        }).Forget("ResizeViewModel background job");
    }

    public string PercentText
    {
        get => Percent.ToString("0.#", CultureInfo.CurrentCulture);
        set
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out var p) && p > 0 && p <= 1000)
            {
                Percent = p;
            }
        }
    }
}
