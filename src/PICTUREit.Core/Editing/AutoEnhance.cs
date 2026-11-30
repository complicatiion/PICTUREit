using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>"Auto enhance": slider values from the histogram (tonal range, midtones) and a grey-world white balance estimate.</summary>
public static class AutoEnhance
{
    public static unsafe Adjustments Suggest(SKBitmap bitmap)
    {
        var histogram = new long[256];
        double sumR = 0, sumG = 0, sumB = 0;
        long midCount = 0, count = 0;
        var basePtr = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        var step = Math.Max(1, (int)Math.Sqrt((double)bitmap.Width * bitmap.Height / 400_000));
        for (var y = 0; y < bitmap.Height; y += step)
        {
            var row = basePtr + (long)y * rowBytes;
            for (var x = 0; x < bitmap.Width; x += step)
            {
                var p = row + x * 4;
                int a = p[3];
                if (a < 128)
                {
                    continue;
                }

                var r = p[2] * 255f / a / 255f;
                var g = p[1] * 255f / a / 255f;
                var b = p[0] * 255f / a / 255f;
                var l = ColorPipeline.Luma(r, g, b);
                histogram[Math.Clamp((int)(l * 255), 0, 255)]++;
                count++;
                if (l is > 0.15f and < 0.85f)
                {
                    sumR += r;
                    sumG += g;
                    sumB += b;
                    midCount++;
                }
            }
        }

        if (count == 0)
        {
            return Adjustments.None;
        }

        float Percentile(double p)
        {
            var target = (long)(count * p);
            long acc = 0;
            for (var i = 0; i < 256; i++)
            {
                acc += histogram[i];
                if (acc > target)
                {
                    return i / 255f;
                }
            }

            return 1f;
        }

        var low = Percentile(0.005);
        var high = Percentile(0.995);
        var median = Percentile(0.5);
        var spread = Math.Max(0.05f, high - low);

        var contrast = spread < 0.92f ? (int)Math.Clamp((0.92f / spread - 1f) * 55f, 0, 35) : 0;
        var brightness = (int)Math.Clamp((0.48f - median) * 140f, -35, 35);
        var shadows = low > 0.08f ? 0 : (int)Math.Clamp(median < 0.35f ? 20 : 8, 0, 25);
        var highlights = high > 0.97f ? -12 : 0;

        int warmth = 0, tint = 0;
        if (midCount > 100)
        {
            var avgR = sumR / midCount;
            var avgG = sumG / midCount;
            var avgB = sumB / midCount;
            var avg = (avgR + avgG + avgB) / 3;
            if (avg > 0.05)
            {
                warmth = (int)Math.Clamp((avgB - avgR) / avg * 120, -25, 25);
                tint = (int)Math.Clamp((avgG - (avgR + avgB) / 2) / avg * 120, -20, 20);
            }
        }

        return new Adjustments
        {
            Brightness = brightness,
            Contrast = contrast,
            Shadows = shadows,
            Highlights = highlights,
            Warmth = warmth,
            Tint = tint,
            Saturation = 8
        };
    }
}
