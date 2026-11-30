using PICTUREit.Core.Editing;
using PICTUREit.Core.Files;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.App.Services;

/// <summary>Writes edited images: lossless EXIF rotation for JPEG, otherwise render → encode (EXIF/XMP carried over) → atomic write.</summary>
public static class ImageSaver
{
    /// <summary>Output format for a target path; non-writable source types become PNG (transparency) or JPEG.</summary>
    public static OutputFormat FormatFor(string target, bool hasAlpha) =>
        SupportedFormats.Writable(target) ?? (hasAlpha ? OutputFormat.Png : OutputFormat.Jpeg);

    public static int Quality(OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => AppServices.Settings.JpegQuality,
        OutputFormat.Webp => AppServices.Settings.WebpQuality,
        _ => 100
    };

    /// <summary>
    /// Saves <paramref name="state"/> applied to the file <paramref name="source"/> into <paramref name="target"/>
    /// (same path = overwrite). Runs on a background thread.
    /// </summary>
    public static void Save(string source, string target, EditState state, Lut3D? filter, bool overwrite, CancellationToken token = default)
    {
        var settings = AppServices.Settings;
        var sameFile = string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase);

        // JPEG rotated/mirrored only: change the EXIF orientation, the image data stays untouched (no quality loss).
        if (state.IsOrientationOnly && settings.LosslessJpegRotation && SupportedFormats.IsJpeg(source) && SupportedFormats.IsJpeg(target))
        {
            var bytes = File.ReadAllBytes(source);
            var current = Orientation.FromExif(ImageMetadata.Read(bytes).ExifData?.Orientation ?? 1);
            var rotated = MetadataWriter.SetJpegOrientation(bytes, current.Then(state.Orientation).ToExif());
            Write(target, rotated, overwrite || sameFile, settings.KeepFileDate && sameFile);
            return;
        }

        using var decoded = ImageDecoder.Decode(source, new DecodeOptions(), token);
        using var result = state.IsUnchanged ? decoded.Bitmap.Copy() : EditRenderer.Render(decoded.Bitmap, state, 1.0, filter, true, token);
        token.ThrowIfCancellationRequested();
        var format = FormatFor(target, decoded.HasAlpha);
        var encoded = ImageEncoder.Encode(result, format, Quality(format), decoded.Metadata);
        Write(target, encoded, overwrite || sameFile, settings.KeepFileDate && sameFile);
    }

    /// <summary>Encodes a ready bitmap (resize dialog) and writes it.</summary>
    public static void SaveBitmap(SKBitmap bitmap, string target, OutputFormat format, int quality, ImageMetadata? metadata)
    {
        var encoded = ImageEncoder.Encode(bitmap, format, quality, metadata);
        Write(target, encoded, overwrite: true, keepDate: false);
    }

    private static void Write(string target, byte[] data, bool overwrite, bool keepDate)
    {
        if (!overwrite && File.Exists(target))
        {
            throw new IOException("exists");
        }

        AtomicFile.Write(target, data, keepDate);
    }
}
