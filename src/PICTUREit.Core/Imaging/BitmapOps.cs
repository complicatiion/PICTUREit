using SkiaSharp;

namespace PICTUREit.Core.Imaging;

public enum ResampleQuality
{
    /// <summary>Smooth (mipmaps + bicubic) – photos.</summary>
    High,

    /// <summary>Bilinear.</summary>
    Medium,

    /// <summary>Nearest neighbor – pixel art, masks, textures.</summary>
    Nearest
}

/// <summary>Bitmap helpers (all bitmaps are premultiplied BGRA in sRGB).</summary>
public static class BitmapOps
{
    public static SKImageInfo Info(int width, int height, bool opaque = false) =>
        new(width, height, SKColorType.Bgra8888, opaque ? SKAlphaType.Opaque : SKAlphaType.Premul, ImageDecoder.Srgb);

    public static SKBitmap Create(int width, int height, bool opaque = false) => new(Info(width, height, opaque));

    public static SKBitmap Resize(SKBitmap source, int width, int height, ResampleQuality quality = ResampleQuality.High)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == source.Width && height == source.Height)
        {
            return source.Copy();
        }

        var filter = quality switch
        {
            ResampleQuality.Nearest => SKFilterQuality.None,
            ResampleQuality.Medium => SKFilterQuality.Low,
            _ => SKFilterQuality.High
        };

        var target = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, source.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul, ImageDecoder.Srgb));
        if (!source.ScalePixels(target, filter))
        {
            using var canvas = new SKCanvas(target);
            using var paint = new SKPaint { FilterQuality = filter, IsAntialias = true };
            canvas.DrawBitmap(source, new SKRect(0, 0, width, height), paint);
        }

        return target;
    }

    public static SKBitmap ResizeToFit(SKBitmap source, int maxDimension, ResampleQuality quality = ResampleQuality.High)
    {
        var scale = Math.Min(1.0, (double)maxDimension / Math.Max(source.Width, source.Height));
        return Resize(source, (int)Math.Round(source.Width * scale), (int)Math.Round(source.Height * scale), quality);
    }

    /// <summary>Copy of a pixel-exact sub-rectangle.</summary>
    public static SKBitmap Crop(SKBitmap source, SKRectI rect)
    {
        rect.Intersect(new SKRectI(0, 0, source.Width, source.Height));
        var result = new SKBitmap(new SKImageInfo(Math.Max(1, rect.Width), Math.Max(1, rect.Height), source.ColorType, source.AlphaType, source.ColorSpace));
        using var canvas = new SKCanvas(result);
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src, FilterQuality = SKFilterQuality.None };
        canvas.DrawBitmap(source, rect, new SKRect(0, 0, rect.Width, rect.Height), paint);
        return result;
    }

    /// <summary>Composes the bitmap on a solid background (JPEG and BMP have no transparency).</summary>
    public static SKBitmap Flatten(SKBitmap source, SKColor background)
    {
        var result = Create(source.Width, source.Height, opaque: true);
        using var canvas = new SKCanvas(result);
        canvas.Clear(background);
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }
}
