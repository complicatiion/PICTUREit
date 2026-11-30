using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace PICTUREit.App.Services;

/// <summary>SKBitmap (premultiplied BGRA) → Avalonia bitmap for display.</summary>
public static class BitmapConvert
{
    public static unsafe WriteableBitmap ToAvalonia(SKBitmap source)
    {
        var alpha = source.AlphaType == SKAlphaType.Opaque ? AlphaFormat.Opaque : AlphaFormat.Premul;
        var bitmap = new WriteableBitmap(new PixelSize(source.Width, source.Height), new Vector(96, 96), PixelFormat.Bgra8888, alpha);
        using var target = bitmap.Lock();
        var src = (byte*)source.GetPixels();
        var dst = (byte*)target.Address;
        var rowBytes = Math.Min(source.RowBytes, target.RowBytes);
        if (source.RowBytes == target.RowBytes)
        {
            Buffer.MemoryCopy(src, dst, (long)target.RowBytes * source.Height, (long)source.RowBytes * source.Height);
        }
        else
        {
            for (var y = 0; y < source.Height; y++)
            {
                Buffer.MemoryCopy(src + (long)y * source.RowBytes, dst + (long)y * target.RowBytes, target.RowBytes, rowBytes);
            }
        }

        return bitmap;
    }
}
