using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Tests;

internal static class TestImages
{
    /// <summary>Gradient test image with a distinct top-left corner (red) to check orientations.</summary>
    public static SKBitmap Gradient(int width = 64, int height = 32, bool alpha = false)
    {
        var bitmap = BitmapOps.Create(width, height, opaque: !alpha);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var a = alpha ? (byte)(x * 255 / Math.Max(1, width - 1)) : (byte)255;
            bitmap.SetPixel(x, y, new SKColor((byte)(x * 255 / width), (byte)(y * 255 / height), 128, a));
        }

        bitmap.SetPixel(0, 0, new SKColor(255, 0, 0));
        return bitmap;
    }

    public static string TempFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pictureit-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }
}
