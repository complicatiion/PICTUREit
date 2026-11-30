using System.Buffers.Binary;
using SkiaSharp;

namespace PICTUREit.Core.Imaging;

/// <summary>Encodes bitmaps to JPEG, PNG, WebP or BMP and carries EXIF/XMP over from the original.</summary>
public static class ImageEncoder
{
    public static byte[] Encode(SKBitmap bitmap, OutputFormat format, int quality = 92, ImageMetadata? source = null)
    {
        byte[] encoded;
        switch (format)
        {
            case OutputFormat.Bmp:
                encoded = EncodeBmp(bitmap);
                break;
            case OutputFormat.Jpeg:
            {
                // JPEG has no alpha: transparent areas become white (like the Windows Photos app).
                using var flat = bitmap.AlphaType == SKAlphaType.Opaque ? null : BitmapOps.Flatten(bitmap, SKColors.White);
                encoded = SkiaEncode(flat ?? bitmap, SKEncodedImageFormat.Jpeg, quality);
                break;
            }
            case OutputFormat.Webp:
                encoded = SkiaEncode(bitmap, SKEncodedImageFormat.Webp, quality);
                break;
            default:
                encoded = SkiaEncode(bitmap, SKEncodedImageFormat.Png, 100);
                break;
        }

        if (source is not null && (source.Exif is not null || source.Xmp is not null))
        {
            var exif = MetadataWriter.PrepareExif(source.Exif, bitmap.Width, bitmap.Height);
            encoded = MetadataWriter.Embed(encoded, format, exif, format == OutputFormat.Jpeg ? source.Xmp : null);
        }

        return encoded;
    }

    private static byte[] SkiaEncode(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, Math.Clamp(quality, 1, 100))
                         ?? throw new InvalidOperationException("Encoding failed: " + format);
        return data.ToArray();
    }

    /// <summary>24-bit BMP (opaque) or 32-bit BMP with BITMAPV5 alpha mask (transparent images).</summary>
    internal static unsafe byte[] EncodeBmp(SKBitmap source)
    {
        var alpha = ImageDecoder.HasTransparency(source);
        using var unpremul = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, alpha ? SKAlphaType.Unpremul : SKAlphaType.Opaque));
        // ReadPixels converts premultiplied → unpremultiplied (BMP stores straight alpha).
        using (var pixmap = source.PeekPixels())
        {
            pixmap.ReadPixels(unpremul.Info, unpremul.GetPixels(), unpremul.RowBytes, 0, 0);
        }

        int w = source.Width, h = source.Height;
        var bpp = alpha ? 4 : 3;
        var stride = (w * bpp + 3) & ~3;
        var headerSize = alpha ? 124 : 40;
        var offset = 14 + headerSize;
        var size = offset + stride * h;
        var bmp = new byte[size];
        var span = bmp.AsSpan();
        span[0] = (byte)'B';
        span[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(span[2..], size);
        BinaryPrimitives.WriteInt32LittleEndian(span[10..], offset);
        BinaryPrimitives.WriteInt32LittleEndian(span[14..], headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(span[18..], w);
        BinaryPrimitives.WriteInt32LittleEndian(span[22..], h);
        BinaryPrimitives.WriteInt16LittleEndian(span[26..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[28..], (short)(bpp * 8));
        BinaryPrimitives.WriteInt32LittleEndian(span[30..], alpha ? 3 : 0); // BI_BITFIELDS for 32-bit with alpha
        BinaryPrimitives.WriteInt32LittleEndian(span[34..], stride * h);
        BinaryPrimitives.WriteInt32LittleEndian(span[38..], 2835);
        BinaryPrimitives.WriteInt32LittleEndian(span[42..], 2835);
        if (alpha)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span[54..], 0x00FF0000);
            BinaryPrimitives.WriteUInt32LittleEndian(span[58..], 0x0000FF00);
            BinaryPrimitives.WriteUInt32LittleEndian(span[62..], 0x000000FF);
            BinaryPrimitives.WriteUInt32LittleEndian(span[66..], 0xFF000000);
            BinaryPrimitives.WriteUInt32LittleEndian(span[70..], 0x73524742); // LCS_sRGB
            BinaryPrimitives.WriteInt32LittleEndian(span[122..], 4); // LCS_GM_IMAGES
        }

        var src = (byte*)unpremul.GetPixels();
        var rowBytes = unpremul.RowBytes;
        for (var y = 0; y < h; y++)
        {
            var srcRow = src + (long)(h - 1 - y) * rowBytes;
            var dst = offset + y * stride;
            for (var x = 0; x < w; x++)
            {
                bmp[dst + x * bpp] = srcRow[x * 4];
                bmp[dst + x * bpp + 1] = srcRow[x * 4 + 1];
                bmp[dst + x * bpp + 2] = srcRow[x * 4 + 2];
                if (alpha)
                {
                    bmp[dst + x * bpp + 3] = srcRow[x * 4 + 3];
                }
            }
        }

        return bmp;
    }
}
