using PICTUREit.Core.Imaging.Textures;
using SkiaSharp;

namespace PICTUREit.Core.Imaging;

/// <summary>A decoder outside Skia (Windows Imaging Component on Windows).</summary>
public interface IExternalDecoder
{
    /// <summary>Decodes into a premultiplied BGRA bitmap; null when no codec can read the file.</summary>
    SKBitmap? Decode(string path, int? maxDimension, CancellationToken token);
}

/// <summary>Result of the fallback decoder (ImageMagick): an upright bitmap or, for float formats, a texture.</summary>
public sealed class FallbackImage
{
    public SKBitmap? Bitmap { get; init; }

    public TextureImage? Texture { get; init; }

    public required string FormatName { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public int FrameCount { get; init; } = 1;
}

/// <summary>A decoder for everything else (ImageMagick) – used when Skia, the own decoders and Windows cannot read a file.</summary>
public interface IFallbackDecoder
{
    FallbackImage? Decode(string path, int? maxDimension, CancellationToken token);
}

public sealed class DecodeOptions
{
    /// <summary>Longest side of the result (thumbnails, previews); null = full size.</summary>
    public int? MaxDimension { get; init; }

    /// <summary>Apply the EXIF orientation (default) – the bitmap is then upright.</summary>
    public bool ApplyOrientation { get; init; } = true;

    /// <summary>Read EXIF/ICC (skipped for thumbnails).</summary>
    public bool ReadMetadata { get; init; } = true;
}

/// <summary>An upright, premultiplied BGRA bitmap in sRGB plus everything the viewer shows about the file.</summary>
public sealed class DecodedImage : IDisposable
{
    public required SKBitmap Bitmap { get; init; }

    /// <summary>Size of the stored image before orientation and scaling.</summary>
    public required int StoredWidth { get; init; }

    public required int StoredHeight { get; init; }

    /// <summary>Orientation from the file (EXIF), already applied to <see cref="Bitmap"/> when requested.</summary>
    public Orientation SourceOrientation { get; init; } = Orientation.Identity;

    public required string FormatName { get; init; }

    public ImageMetadata Metadata { get; init; } = ImageMetadata.Empty;

    public bool HasAlpha { get; init; }

    public int FrameCount { get; init; } = 1;

    /// <summary>Mips, layers, faces and raw values (DDS, KTX, TGA, HDR …); null for ordinary images.</summary>
    public TextureImage? Texture { get; init; }

    /// <summary>Upright full size (width) of the image, also when the bitmap was decoded smaller.</summary>
    public int Width => SourceOrientation.SwapsAxes ? StoredHeight : StoredWidth;

    public int Height => SourceOrientation.SwapsAxes ? StoredWidth : StoredHeight;

    public bool IsReduced => Bitmap.Width < Width || Bitmap.Height < Height;

    public void Dispose() => Bitmap.Dispose();
}

public sealed class ImageDecodeException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Decodes images with Skia; formats Skia cannot read go to the <see cref="External"/> decoder (WIC).</summary>
public static class ImageDecoder
{
    public static IExternalDecoder? External { get; set; }

    public static IFallbackDecoder? Fallback { get; set; }

    public static readonly SKColorSpace Srgb = SKColorSpace.CreateSrgb();

    public static DecodedImage Decode(string path, DecodeOptions? options = null, CancellationToken token = default)
    {
        options ??= new DecodeOptions();
        var ext = Path.GetExtension(path);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImageDecodeException(e.Message, e);
        }

        token.ThrowIfCancellationRequested();
        var metadata = options.ReadMetadata ? ImageMetadata.Read(bytes) : ImageMetadata.Empty;

        using (var data = SKData.CreateCopy(bytes))
        using (var codec = SKCodec.Create(data))
        {
            if (codec is not null)
            {
                return DecodeSkia(codec, metadata, options, token);
            }
        }

        var info = SupportedFormats.Find(ext);
        TextureImage? texture;
        try
        {
            texture = OwnDecoders.TryRead(path, bytes);
        }
        catch (Exception e) when (e is not (OperationCanceledException or ImageDecodeException))
        {
            throw new ImageDecodeException("decode-failed: " + e.Message, e);
        }

        if (texture is not null)
        {
            try
            {
                return FromTexture(texture, metadata, options);
            }
            catch (Exception e) when (e is not (OperationCanceledException or ImageDecodeException))
            {
                throw new ImageDecodeException("decode-failed: " + e.Message, e);
            }
        }

        token.ThrowIfCancellationRequested();
        if (External is not null && info?.Source is DecoderSource.Windows or DecoderSource.WindowsOrMagick)
        {
            SKBitmap? bitmap = null;
            try
            {
                bitmap = External.Decode(path, options.MaxDimension, token);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (Fallback is null || info.Source == DecoderSource.Windows)
                {
                    throw new ImageDecodeException(e.Message, e);
                }
            }

            if (bitmap is not null)
            {
                // The Windows codec does not apply the orientation; TIFF/RAW keep it in IFD0.
                var orientation = options.ReadMetadata && metadata.ExifData?.Orientation is { } o ? Orientation.FromExif(o) : Orientation.Identity;
                var storedW = bitmap.Width;
                var storedH = bitmap.Height;
                var upright = Orient(bitmap, orientation, options.ApplyOrientation);
                return new DecodedImage
                {
                    Bitmap = upright,
                    StoredWidth = storedW,
                    StoredHeight = storedH,
                    SourceOrientation = orientation,
                    FormatName = SupportedFormats.TypeName(path),
                    Metadata = metadata,
                    HasAlpha = HasTransparency(upright)
                };
            }
        }

        if (Fallback is not null)
        {
            FallbackImage? result;
            try
            {
                result = Fallback.Decode(path, options.MaxDimension, token);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new ImageDecodeException(e.Message, e);
            }

            if (result?.Texture is { } t)
            {
                return FromTexture(t, metadata, options, result.FormatName);
            }

            if (result?.Bitmap is { } bmp)
            {
                // ImageMagick returns the image already upright (auto-orient).
                return new DecodedImage
                {
                    Bitmap = bmp,
                    StoredWidth = result.Width,
                    StoredHeight = result.Height,
                    FormatName = result.FormatName,
                    Metadata = metadata,
                    HasAlpha = HasTransparency(bmp),
                    FrameCount = result.FrameCount
                };
            }
        }

        throw new ImageDecodeException(info?.Source is DecoderSource.Windows or DecoderSource.WindowsOrMagick ? "codec-missing" : "unsupported");
    }

    /// <summary>Exposure (EV) for HDR images in the viewer.</summary>
    public static float HdrExposure { get; set; }

    private static DecodedImage FromTexture(TextureImage texture, ImageMetadata metadata, DecodeOptions options, string? formatName = null)
    {
        var surface = texture.Surface();
        var bitmap = TextureImage.ToBitmap(surface, HdrExposure);
        if (options.MaxDimension is { } max && Math.Max(bitmap.Width, bitmap.Height) > max)
        {
            var resized = BitmapOps.ResizeToFit(bitmap, max);
            bitmap.Dispose();
            bitmap = resized;
        }

        return new DecodedImage
        {
            Bitmap = bitmap,
            StoredWidth = texture.Width,
            StoredHeight = texture.Height,
            FormatName = formatName ?? (texture.Container == texture.Format.Family ? texture.Container : $"{texture.Container} · {texture.Format.Family}"),
            Metadata = metadata,
            HasAlpha = texture.Format.HasAlpha && HasTransparency(bitmap),
            Texture = texture
        };
    }

    private static DecodedImage DecodeSkia(SKCodec codec, ImageMetadata metadata, DecodeOptions options, CancellationToken token)
    {
        var info = codec.Info;
        var size = new SKSizeI(info.Width, info.Height);
        if (options.MaxDimension is { } max && Math.Max(info.Width, info.Height) > max)
        {
            // JPEG/WebP decode directly at 1/2, 1/4, 1/8 – much faster for thumbnails.
            var scaled = codec.GetScaledDimensions((float)max / Math.Max(info.Width, info.Height));
            if (scaled.Width > 0 && scaled.Height > 0)
            {
                size = scaled;
            }
        }

        var hasAlpha = info.AlphaType != SKAlphaType.Opaque;
        var target = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, hasAlpha ? SKAlphaType.Premul : SKAlphaType.Opaque, Srgb);
        var bitmap = new SKBitmap(target);
        try
        {
            token.ThrowIfCancellationRequested();
            var result = codec.GetPixels(target, bitmap.GetPixels());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                if (size.Width == info.Width && size.Height == info.Height)
                {
                    throw new ImageDecodeException("decode-failed: " + result);
                }

                // Scaled decode not supported for this format after all: decode full and resize.
                bitmap.Dispose();
                target = target.WithSize(info.Width, info.Height);
                bitmap = new SKBitmap(target);
                result = codec.GetPixels(target, bitmap.GetPixels());
                if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                {
                    throw new ImageDecodeException("decode-failed: " + result);
                }
            }

            if (options.MaxDimension is { } limit && Math.Max(bitmap.Width, bitmap.Height) > limit)
            {
                var resized = BitmapOps.ResizeToFit(bitmap, limit);
                bitmap.Dispose();
                bitmap = resized;
            }

            // Skia reports the JPEG orientation; PNG/WebP keep it only in their EXIF block.
            var origin = (int)codec.EncodedOrigin;
            if (origin <= 1 && metadata.ExifData?.Orientation is { } exifOrientation && codec.EncodedFormat != SKEncodedImageFormat.Jpeg)
            {
                origin = exifOrientation;
            }

            var orientation = Orientation.FromExif(origin);
            var upright = Orient(bitmap, orientation, options.ApplyOrientation);
            if (!ReferenceEquals(upright, bitmap))
            {
                bitmap.Dispose();
            }

            return new DecodedImage
            {
                Bitmap = upright,
                StoredWidth = info.Width,
                StoredHeight = info.Height,
                SourceOrientation = orientation,
                FormatName = codec.EncodedFormat switch
                {
                    SKEncodedImageFormat.Jpeg => "JPEG",
                    SKEncodedImageFormat.Png => "PNG",
                    SKEncodedImageFormat.Webp => "WebP",
                    SKEncodedImageFormat.Gif => "GIF",
                    SKEncodedImageFormat.Bmp => "BMP",
                    SKEncodedImageFormat.Ico => "ICO",
                    SKEncodedImageFormat.Wbmp => "WBMP",
                    SKEncodedImageFormat.Heif => "HEIF",
                    SKEncodedImageFormat.Avif => "AVIF",
                    var other => other.ToString().ToUpperInvariant()
                },
                Metadata = metadata,
                HasAlpha = hasAlpha,
                FrameCount = Math.Max(1, codec.FrameCount)
            };
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static SKBitmap Orient(SKBitmap bitmap, Orientation orientation, bool apply)
    {
        if (!apply || orientation.IsIdentity)
        {
            return bitmap;
        }

        var result = orientation.ApplyTo(bitmap);
        if (!ReferenceEquals(result, bitmap))
        {
            bitmap.Dispose();
        }

        return result;
    }

    /// <summary>True when at least one pixel is not fully opaque.</summary>
    public static unsafe bool HasTransparency(SKBitmap bitmap)
    {
        if (bitmap.AlphaType == SKAlphaType.Opaque || bitmap.ColorType != SKColorType.Bgra8888)
        {
            return bitmap.AlphaType != SKAlphaType.Opaque;
        }

        var p = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        for (var y = 0; y < bitmap.Height; y++)
        {
            var row = p + (long)y * rowBytes;
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (row[x * 4 + 3] != 255)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
