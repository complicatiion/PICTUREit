using ImageMagick;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Imaging.Textures;
using SkiaSharp;

namespace PICTUREit.Codecs.Magick;

/// <summary>
/// Fallback decoder with ImageMagick (Magick.NET): formats that neither Skia, the own decoders nor Windows can read –
/// PSD/PSB, XCF, SVG, JPEG 2000, OpenEXR, DICOM, FITS … – and HEIF/AVIF/JPEG XL/RAW when the Windows codecs are missing
/// (Windows Server). The first frame / composite layer is shown; float formats keep their range (HDR exposure in the viewer).
/// </summary>
public sealed class MagickDecoder : IFallbackDecoder
{
    private static readonly HashSet<string> FloatFormats = new(StringComparer.OrdinalIgnoreCase) { ".exr" };

    static MagickDecoder()
    {
        // Moderate limits: a viewer must not take the whole machine on a terminal server.
        ResourceLimits.Memory = Math.Min(ResourceLimits.Memory, 2UL * 1024 * 1024 * 1024);
        ResourceLimits.Width = 65000;
        ResourceLimits.Height = 65000;
        // 0.1.1: a broken or huge file (PSD with hundreds of layers, giant TIFF) must neither fill the disk with pixel cache
        // files nor decode for minutes – the viewer shows an error instead.
        ResourceLimits.Disk = 4UL * 1024 * 1024 * 1024;
        ResourceLimits.Time = 120;
    }

    public FallbackImage? Decode(string path, int? maxDimension, CancellationToken token)
    {
        var ext = Path.GetExtension(path);
        var settings = new MagickReadSettings
        {
            FrameIndex = 0,
            FrameCount = 1
        };
        if (ext.Equals(".svg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".svgz", StringComparison.OrdinalIgnoreCase))
        {
            settings.Density = new Density(144);
            settings.BackgroundColor = MagickColors.Transparent;
        }

        using var image = new MagickImage(path, settings);
        token.ThrowIfCancellationRequested();
        image.AutoOrient();
        var width = (int)image.Width;
        var height = (int)image.Height;
        var format = image.Format.ToString().ToUpperInvariant();

        if (FloatFormats.Contains(ext) && maxDimension is null)
        {
            return new FallbackImage { Texture = ToTexture(image, format), FormatName = format, Width = width, Height = height };
        }

        if (image.ColorSpace == ColorSpace.CMYK || image.ColorSpace == ColorSpace.Gray && image.ChannelCount > 2)
        {
            image.ColorSpace = ColorSpace.sRGB;
        }

        if (image.GetColorProfile() is not null)
        {
            image.TransformColorSpace(ColorProfiles.SRGB);
        }

        if (FloatFormats.Contains(ext))
        {
            // Thumbnails of linear float images: tone map roughly into sRGB.
            image.ColorSpace = ColorSpace.sRGB;
        }

        if (maxDimension is { } max && Math.Max(width, height) > max)
        {
            image.Thumbnail(new MagickGeometry((uint)max, (uint)max));
        }

        token.ThrowIfCancellationRequested();
        return new FallbackImage { Bitmap = ToBitmap(image), FormatName = format, Width = width, Height = height };
    }

    private static unsafe SKBitmap ToBitmap(MagickImage image)
    {
        var w = (int)image.Width;
        var h = (int)image.Height;
        using var pixels = image.GetPixelsUnsafe();
        var bgra = pixels.ToByteArray(PixelMapping.BGRA) ?? throw new ImageDecodeException("decode-failed");
        var bitmap = BitmapOps.Create(w, h);
        var dst = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        var hasAlpha = image.HasAlpha;
        for (var y = 0; y < h; y++)
        {
            var row = dst + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                int a = hasAlpha ? bgra[i + 3] : 255;
                row[x * 4] = (byte)((bgra[i] * a + 127) / 255);
                row[x * 4 + 1] = (byte)((bgra[i + 1] * a + 127) / 255);
                row[x * 4 + 2] = (byte)((bgra[i + 2] * a + 127) / 255);
                row[x * 4 + 3] = (byte)a;
            }
        }

        bitmap.NotifyPixelsChanged();
        return bitmap;
    }

    /// <summary>Float formats (EXR): linear RGBA float surface for exposure control in the viewer.</summary>
    private static TextureImage ToTexture(MagickImage image, string format)
    {
        var w = (int)image.Width;
        var h = (int)image.Height;
        using var pixels = image.GetPixelsUnsafe();
        var values = pixels.ToArray() ?? throw new ImageDecodeException("decode-failed");
        var channels = (int)image.ChannelCount;
        var hasAlpha = image.HasAlpha;
        var scale = 1f / Quantum.Max;
        var rgba = new float[w * h * 4];
        for (var i = 0; i < w * h; i++)
        {
            var s = i * channels;
            if (channels >= 3)
            {
                rgba[i * 4] = values[s] * scale;
                rgba[i * 4 + 1] = values[s + 1] * scale;
                rgba[i * 4 + 2] = values[s + 2] * scale;
                rgba[i * 4 + 3] = hasAlpha && channels >= 4 ? values[s + 3] * scale : 1;
            }
            else
            {
                rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = values[s] * scale;
                rgba[i * 4 + 3] = hasAlpha && channels >= 2 ? values[s + 1] * scale : 1;
            }
        }

        var surface = new TextureSurface { Width = w, Height = h, RgbaF = rgba };
        var info = new TextureFormat { Name = format + " float", Family = format, BytesPerBlock = 16, Kind = PixelKind.Hdr, HasAlpha = hasAlpha };
        return new TextureImage((_, _, _) => surface) { Container = format, Format = info, Width = w, Height = h };
    }
}
