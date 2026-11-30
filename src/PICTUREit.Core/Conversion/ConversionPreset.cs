using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Conversion;

/// <summary>What happens to EXIF/XMP when converting.</summary>
public enum MetadataMode
{
    /// <summary>EXIF and XMP are carried over (orientation reset, without the old thumbnail).</summary>
    Keep,

    /// <summary>No metadata at all (GPS, camera, author removed).</summary>
    Remove
}

/// <summary>How <see cref="ConversionPreset.Size"/> is meant.</summary>
public enum ResizeKind
{
    /// <summary>Longest side in pixels (never enlarges).</summary>
    LongestSide,

    /// <summary>Width in pixels, height follows (never enlarges).</summary>
    Width,

    /// <summary>Height in pixels, width follows (never enlarges).</summary>
    Height,

    /// <summary>Percent of the original (also above 100).</summary>
    Percent
}

/// <summary>Settings for one conversion run (context menu, command line, convert dialog).</summary>
public sealed record ConversionPreset
{
    /// <summary>Stable id for settings, command line and policies ("jpg", "web" …).</summary>
    public string Id { get; init; } = "custom";

    public OutputFormat Format { get; init; } = OutputFormat.Jpeg;

    /// <summary>1 … 100 for JPEG and WebP; ignored for PNG and BMP.</summary>
    public int Quality { get; init; } = 90;

    /// <summary>Longest side in pixels; 0 = keep the size. Never enlarges.</summary>
    public int MaxSide { get; init; }

    /// <summary>Own size (convert dialog: "Custom …"); used instead of <see cref="MaxSide"/> when <see cref="Size"/> &gt; 0.</summary>
    public ResizeKind Resize { get; init; } = ResizeKind.LongestSide;

    public int Size { get; init; }

    public MetadataMode Metadata { get; init; } = MetadataMode.Keep;

    /// <summary>Background for transparent images saved as JPEG/BMP without alpha.</summary>
    public SKColor Background { get; init; } = SKColors.White;

    /// <summary>Keep the modification date of the source file.</summary>
    public bool KeepFileDate { get; init; }

    /// <summary>Target folder; null = next to the source.</summary>
    public string? OutputFolder { get; init; }

    /// <summary>File name without extension: {name} (source name), {date}, {time}, {format}.</summary>
    public string NamePattern { get; init; } = "{name}";

    /// <summary>A pure format change: sources already in the target format are skipped instead of re-encoded.</summary>
    public bool SkipSameFormat { get; init; } = true;

    // ------------------------------------------------------------------------------------------------ built-in

    public static ConversionPreset ToJpeg { get; } = new() { Id = "jpg", Format = OutputFormat.Jpeg, Quality = 92 };

    public static ConversionPreset ToPng { get; } = new() { Id = "png", Format = OutputFormat.Png };

    public static ConversionPreset ToWebp { get; } = new() { Id = "webp", Format = OutputFormat.Webp, Quality = 90 };

    /// <summary>For websites: 1920 px, JPEG 80, no metadata (no GPS position on the web).</summary>
    public static ConversionPreset Web { get; } = new()
    {
        Id = "web", Format = OutputFormat.Jpeg, Quality = 80, MaxSide = 1920, Metadata = MetadataMode.Remove,
        NamePattern = "{name}_web", SkipSameFormat = false
    };

    /// <summary>For e-mail attachments: 1280 px, JPEG 75, no metadata.</summary>
    public static ConversionPreset Mail { get; } = new()
    {
        Id = "mail", Format = OutputFormat.Jpeg, Quality = 75, MaxSide = 1280, Metadata = MetadataMode.Remove,
        NamePattern = "{name}_mail", SkipSameFormat = false
    };

    /// <summary>Same size, JPEG 85 (PNG sources with transparency stay PNG).</summary>
    public static ConversionPreset Original { get; } = new()
    {
        Id = "original", Format = OutputFormat.Jpeg, Quality = 85, NamePattern = "{name}_small", SkipSameFormat = false
    };

    public static IReadOnlyList<ConversionPreset> BuiltIn { get; } = [ToJpeg, ToPng, ToWebp, Web, Mail, Original];

    public static ConversionPreset? Find(string? id) =>
        BuiltIn.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Target size for an image of <paramref name="w"/> × <paramref name="h"/>; null = keep the size.</summary>
    public (int Width, int Height)? TargetSize(int w, int h)
    {
        double k;
        if (Size > 0)
        {
            k = Resize switch
            {
                ResizeKind.Width => Math.Min(1, (double)Size / w),
                ResizeKind.Height => Math.Min(1, (double)Size / h),
                ResizeKind.Percent => Size / 100.0,
                _ => Math.Min(1, (double)Size / Math.Max(w, h))
            };
        }
        else if (MaxSide > 0)
        {
            k = Math.Min(1, (double)MaxSide / Math.Max(w, h));
        }
        else
        {
            return null;
        }

        if (Math.Abs(k - 1) < 1e-9)
        {
            return null;
        }

        return (Math.Max(1, (int)Math.Round(w * k)), Math.Max(1, (int)Math.Round(h * k)));
    }

    /// <summary>Compress presets keep transparency: a source with alpha is written as PNG instead of JPEG.</summary>
    public bool KeepsAlphaAsPng => Id is "web" or "mail" or "original";

    /// <summary>Clamped values.</summary>
    public ConversionPreset Normalize() => this with
    {
        Quality = Math.Clamp(Quality, 1, 100),
        MaxSide = Math.Clamp(MaxSide, 0, 65535),
        Size = Math.Clamp(Size, 0, Resize == ResizeKind.Percent ? 1000 : 65535),
        NamePattern = string.IsNullOrWhiteSpace(NamePattern) ? "{name}" : NamePattern
    };
}
