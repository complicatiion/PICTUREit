using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>Rasterizes a <see cref="SubjectMask"/> into an 8-bit alpha bitmap (255 = subject) of any size.</summary>
public static class MaskRenderer
{
    /// <param name="width">Width of the oriented image (any scale).</param>
    /// <param name="height">Height of the oriented image.</param>
    /// <param name="orientation">Orientation that turned the upright image into this one.</param>
    /// <param name="feather">Apply the mask's soft edge (off for the in-progress preview of a stroke).</param>
    public static SKBitmap Render(int width, int height, SubjectMask mask, Orientation orientation, bool feather = true)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Alpha8, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        var longer = Math.Max(width, height);
        foreach (var item in mask.Items)
        {
            Draw(canvas, item.ToOriented(orientation), width, height, longer);
        }

        canvas.Flush();
        var result = bitmap;
        if (feather && mask.Feather > 0)
        {
            var sigma = mask.Feather / 100f * 0.02f * longer;
            if (sigma >= 0.5f)
            {
                result = BlurAlpha(bitmap, sigma);
                bitmap.Dispose();
            }
        }

        if (mask.Invert)
        {
            Invert(result);
        }

        return result;
    }

    private static void Draw(SKCanvas canvas, MaskItem item, int w, int h, int longer)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true,
            Color = SKColors.White.WithAlpha((byte)Math.Round(255 * Math.Clamp(item.Flow, 0.02, 1))),
            BlendMode = item.Erase ? SKBlendMode.DstOut : SKBlendMode.SrcOver
        };
        switch (item.Kind)
        {
            case MaskItemKind.Rectangle:
                canvas.DrawRect((float)(item.X * w), (float)(item.Y * h), (float)(item.Width * w), (float)(item.Height * h), paint);
                break;
            case MaskItemKind.Ellipse:
                canvas.DrawOval(new SKRect((float)(item.X * w), (float)(item.Y * h), (float)((item.X + item.Width) * w), (float)((item.Y + item.Height) * h)), paint);
                break;
            case MaskItemKind.Stroke when item.Points.Length >= 2:
            {
                var width = (float)Math.Max(1, item.Size * longer);
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = width;
                paint.StrokeCap = SKStrokeCap.Round;
                paint.StrokeJoin = SKStrokeJoin.Round;
                var soft = (float)((1 - Math.Clamp(item.Hardness, 0, 1)) * width * 0.25);
                using var blur = soft >= 0.5f ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, soft) : null;
                paint.MaskFilter = blur;
                using var path = new SKPath();
                path.MoveTo(item.Points[0] * w, item.Points[1] * h);
                if (item.Points.Length == 2)
                {
                    path.LineTo(item.Points[0] * w + 0.01f, item.Points[1] * h); // a click = a dot
                }

                for (var i = 2; i + 1 < item.Points.Length; i += 2)
                {
                    path.LineTo(item.Points[i] * w, item.Points[i + 1] * h);
                }

                canvas.DrawPath(path, paint);
                break;
            }
        }
    }

    /// <summary>Gaussian blur of an alpha bitmap with clamped edges (the mask must not fade at the image border).</summary>
    private static SKBitmap BlurAlpha(SKBitmap source, float sigma)
    {
        var result = new SKBitmap(source.Info);
        using var canvas = new SKCanvas(result);
        using var filter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { ImageFilter = filter, BlendMode = SKBlendMode.Src };
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(source, 0, 0, paint);
        canvas.Flush();
        return result;
    }

    private static unsafe void Invert(SKBitmap alpha)
    {
        var p = (byte*)alpha.GetPixels();
        var rowBytes = alpha.RowBytes;
        for (var y = 0; y < alpha.Height; y++)
        {
            var row = p + (long)y * rowBytes;
            for (var x = 0; x < alpha.Width; x++)
            {
                row[x] = (byte)(255 - row[x]);
            }
        }
    }
}
