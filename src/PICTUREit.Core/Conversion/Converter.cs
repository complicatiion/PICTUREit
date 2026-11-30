using System.Diagnostics;
using PICTUREit.Core.Diagnostics;
using PICTUREit.Core.Files;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Conversion;

public enum ConversionStatus
{
    Done,
    Skipped,
    Failed,
    Canceled
}

/// <summary>Why a file was skipped or what to know about the result.</summary>
public enum ConversionNote
{
    None,
    SameFormat,
    FirstFrameOnly,
    LargerThanSource,
    KeptPngForAlpha,
    NotAnImage,
    ReadError,
    WriteError
}

public sealed record ConversionResult(string Source, ConversionStatus Status, ConversionNote Note = ConversionNote.None)
{
    public string? Target { get; init; }

    public long SourceBytes { get; init; }

    public long TargetBytes { get; init; }

    /// <summary>Exception text for failures (log, tooltip).</summary>
    public string? Detail { get; init; }

    public TimeSpan Duration { get; init; }
}

/// <summary>Converts one file: decode (all formats PICTUREit reads, upright, sRGB) → optional downscale → encode → atomic write.</summary>
public static class Converter
{
    /// <param name="edit">Batch processing: edits the decoded (upright, full-size) picture before resizing; returns a new
    /// bitmap or null on cancellation.</param>
    public static ConversionResult Convert(string source, ConversionPreset preset, CancellationToken token = default,
        Func<string, bool>? exists = null, DateTime? now = null, Func<SKBitmap, CancellationToken, SKBitmap?>? edit = null)
    {
        preset = preset.Normalize();
        var watch = Stopwatch.StartNew();
        long sourceBytes = 0;
        try
        {
            sourceBytes = new FileInfo(source).Length;
        }
        catch (Exception caught)
        {
            // Reported below by the decoder.
            PICTUREit.Core.Diagnostics.Log.Debug("Converter:59", caught);
        }

        if (token.IsCancellationRequested)
        {
            return new ConversionResult(source, ConversionStatus.Canceled) { SourceBytes = sourceBytes };
        }

        if (!SupportedFormats.IsImage(source))
        {
            return new ConversionResult(source, ConversionStatus.Skipped, ConversionNote.NotAnImage) { SourceBytes = sourceBytes };
        }

        if (edit is null && preset.SkipSameFormat && preset.MaxSide == 0 && preset.Size == 0 && SupportedFormats.Writable(source) == preset.Format)
        {
            return new ConversionResult(source, ConversionStatus.Skipped, ConversionNote.SameFormat) { SourceBytes = sourceBytes };
        }

        DecodedImage decoded;
        try
        {
            decoded = ImageDecoder.Decode(source, new DecodeOptions(), token);
        }
        catch (OperationCanceledException)
        {
            return new ConversionResult(source, ConversionStatus.Canceled) { SourceBytes = sourceBytes };
        }
        catch (Exception e)
        {
            Log.Warn($"Convert: cannot read {source}: {e.Message}");
            return new ConversionResult(source, ConversionStatus.Failed, ConversionNote.ReadError) { SourceBytes = sourceBytes, Detail = e.Message };
        }

        using (decoded)
        {
            var note = decoded.FrameCount > 1 ? ConversionNote.FirstFrameOnly : ConversionNote.None;
            var format = preset.Format;
            if (preset.KeepsAlphaAsPng && format != OutputFormat.Png && format != OutputFormat.Webp && decoded.HasAlpha
                && ImageDecoder.HasTransparency(decoded.Bitmap))
            {
                format = OutputFormat.Png;
                note = ConversionNote.KeptPngForAlpha;
            }

            SKBitmap? scaled = null;
            SKBitmap? flat = null;
            SKBitmap? edited = null;
            try
            {
                var bitmap = decoded.Bitmap;
                if (edit is not null)
                {
                    edited = edit(bitmap, token);
                    if (edited is null || token.IsCancellationRequested)
                    {
                        return new ConversionResult(source, ConversionStatus.Canceled) { SourceBytes = sourceBytes };
                    }

                    bitmap = edited;
                }

                if (preset.TargetSize(bitmap.Width, bitmap.Height) is { } size)
                {
                    scaled = BitmapOps.Resize(bitmap, size.Width, size.Height);
                    bitmap = scaled;
                }

                if (token.IsCancellationRequested)
                {
                    return new ConversionResult(source, ConversionStatus.Canceled) { SourceBytes = sourceBytes };
                }

                // JPEG/BMP have no alpha in our writer for JPEG; flatten on the chosen background (ImageEncoder uses white).
                if (format == OutputFormat.Jpeg && bitmap.AlphaType != SKAlphaType.Opaque && preset.Background != SKColors.White)
                {
                    flat = BitmapOps.Flatten(bitmap, preset.Background);
                    bitmap = flat;
                }

                var metadata = preset.Metadata == MetadataMode.Keep ? decoded.Metadata : null;
                var encoded = ImageEncoder.Encode(bitmap, format, preset.Quality, metadata);
                var target = TargetPath(source, preset, format, exists, now ?? DateTime.Now);
                try
                {
                    var folder = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(folder))
                    {
                        Directory.CreateDirectory(folder);
                    }

                    AtomicFile.Write(target, encoded);
                    if (preset.KeepFileDate)
                    {
                        File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"Convert: cannot write {target}: {e.Message}");
                    return new ConversionResult(source, ConversionStatus.Failed, ConversionNote.WriteError)
                    {
                        SourceBytes = sourceBytes, Target = target, Detail = e.Message
                    };
                }

                if (note == ConversionNote.None && !preset.SkipSameFormat && encoded.Length > sourceBytes && sourceBytes > 0)
                {
                    note = ConversionNote.LargerThanSource;
                }

                return new ConversionResult(source, ConversionStatus.Done, note)
                {
                    Target = target, SourceBytes = sourceBytes, TargetBytes = encoded.Length, Duration = watch.Elapsed
                };
            }
            catch (OperationCanceledException)
            {
                return new ConversionResult(source, ConversionStatus.Canceled) { SourceBytes = sourceBytes };
            }
            catch (Exception e)
            {
                Log.Warn($"Convert: {source}: {e.Message}");
                return new ConversionResult(source, ConversionStatus.Failed, ConversionNote.WriteError) { SourceBytes = sourceBytes, Detail = e.Message };
            }
            finally
            {
                scaled?.Dispose();
                flat?.Dispose();
                edited?.Dispose();
            }
        }
    }

    /// <summary>Free target path: pattern expanded, next to the source or in the output folder, never an existing file.</summary>
    public static string TargetPath(string source, ConversionPreset preset, OutputFormat format, Func<string, bool>? exists = null, DateTime? now = null)
    {
        var time = now ?? DateTime.Now;
        var folder = preset.OutputFolder ?? Path.GetDirectoryName(Path.GetFullPath(source)) ?? "";
        var name = preset.NamePattern
            .Replace("{name}", Path.GetFileNameWithoutExtension(source), StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", time.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", time.ToString("HH-mm-ss"), StringComparison.OrdinalIgnoreCase)
            .Replace("{format}", SupportedFormats.Extension(format).TrimStart('.'), StringComparison.OrdinalIgnoreCase);
        name = CopyNaming.SafeFileName(name, Path.GetFileNameWithoutExtension(source));
        return CopyNaming.Unique(folder, name, SupportedFormats.Extension(format), exists);
    }
}
