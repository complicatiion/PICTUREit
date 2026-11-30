using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>
/// Zoom and directional blurs shared by the Effects tab (zoom, motion) and the extended looks (zoom, burst, tunnel,
/// speed, streak). Premultiplied BGRA in, new bitmap out. Two passes with few samples each keep it smooth and fast.
/// </summary>
public static class MotionBlur
{
    /// <summary>Radial (zoom) blur towards (<paramref name="cx"/>, <paramref name="cy"/>) in pixels.</summary>
    /// <param name="amount">Length of the streak as a fraction of the distance to the centre (0 … 0.6).</param>
    public static SKBitmap Zoom(SKBitmap source, float cx, float cy, float amount, CancellationToken token = default)
    {
        amount = Math.Clamp(amount, 0, 0.8f);
        var first = ZoomPass(source, cx, cy, amount, 14, token);
        if (token.IsCancellationRequested || amount < 0.02f)
        {
            return first;
        }

        // The second pass fills the gaps between the samples of the first one.
        var second = ZoomPass(first, cx, cy, amount / 14f, 8, token);
        first.Dispose();
        return second;
    }

    private static unsafe SKBitmap ZoomPass(SKBitmap source, float cx, float cy, float amount, int samples, CancellationToken token)
    {
        var w = source.Width;
        var h = source.Height;
        var result = new SKBitmap(source.Info);
        var src = (byte*)source.GetPixels();
        var dst = (byte*)result.GetPixels();
        var rowBytes = source.RowBytes;
        var scales = new float[samples];
        for (var i = 0; i < samples; i++)
        {
            scales[i] = 1 - amount * i / (samples - 1f);
        }

        Parallel.For(0, h, (y, loop) =>
        {
            if (token.IsCancellationRequested)
            {
                loop.Stop();
                return;
            }

            Span<float> acc = stackalloc float[4];
            var drow = dst + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                acc.Clear();
                var dx = x - cx;
                var dy = y - cy;
                foreach (var sc in scales)
                {
                    Bilinear(src, rowBytes, w, h, cx + dx * sc, cy + dy * sc, acc);
                }

                var d = drow + x * 4;
                for (var c = 0; c < 4; c++)
                {
                    d[c] = (byte)Math.Min(255, acc[c] / samples + 0.5f);
                }
            }
        });
        return result;
    }

    /// <summary>Directional blur along <paramref name="angleDegrees"/> in screen terms (0 = horizontal, positive = clockwise
    /// like the focus band), length in pixels.</summary>
    public static SKBitmap Directional(SKBitmap source, float length, double angleDegrees, CancellationToken token = default) =>
        LocalRenderer.Motion(source, Math.Max(1, length), -(int)Math.Round(angleDegrees), token);

    /// <summary>Only the parts brighter than <paramref name="threshold"/> (0 … 1), smoothly; the rest black.</summary>
    public static unsafe SKBitmap Highlights(SKBitmap source, float threshold, float gain = 1.6f)
    {
        var result = new SKBitmap(source.Info);
        var src = (byte*)source.GetPixels();
        var dst = (byte*)result.GetPixels();
        var rowBytes = source.RowBytes;
        var w = source.Width;
        Parallel.For(0, source.Height, y =>
        {
            var s = src + (long)y * rowBytes;
            var d = dst + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var p = s + x * 4;
                var l = (0.0722f * p[0] + 0.7152f * p[1] + 0.2126f * p[2]) / 255f;
                var k = Math.Clamp((l - threshold) / Math.Max(0.02f, 1 - threshold), 0, 1) * gain;
                var q = d + x * 4;
                q[0] = (byte)Math.Min(255, p[0] * k);
                q[1] = (byte)Math.Min(255, p[1] * k);
                q[2] = (byte)Math.Min(255, p[2] * k);
                q[3] = 255;
            }
        });
        return result;
    }

    /// <summary>Screen-blends <paramref name="light"/> onto <paramref name="target"/> (in place), weighted by <paramref name="k"/>.</summary>
    public static unsafe void Screen(SKBitmap target, SKBitmap light, float k, Func<int, int, float>? weight = null)
    {
        var t = (byte*)target.GetPixels();
        var l = (byte*)light.GetPixels();
        var rowBytes = target.RowBytes;
        var lRow = light.RowBytes;
        var w = target.Width;
        Parallel.For(0, target.Height, y =>
        {
            var tr = t + (long)y * rowBytes;
            var lr = l + (long)y * lRow;
            for (var x = 0; x < w; x++)
            {
                var kk = weight is null ? k : k * weight(x, y);
                if (kk <= 0)
                {
                    continue;
                }

                var a = tr[x * 4 + 3];
                for (var c = 0; c < 3; c++)
                {
                    var v = tr[x * 4 + c] / 255f;
                    var o = lr[x * 4 + c] / 255f * kk;
                    tr[x * 4 + c] = (byte)Math.Min(a, (1 - (1 - v) * (1 - o)) * 255 + 0.5f);
                }
            }
        });
    }

    /// <summary>Mixes <paramref name="other"/> into <paramref name="target"/> by <paramref name="mask"/> (0 = target, 1 = other).</summary>
    public static unsafe void Mix(SKBitmap target, SKBitmap other, Func<int, int, float> mask)
    {
        var t = (byte*)target.GetPixels();
        var o = (byte*)other.GetPixels();
        var rowBytes = target.RowBytes;
        var w = target.Width;
        Parallel.For(0, target.Height, y =>
        {
            var tr = t + (long)y * rowBytes;
            var or = o + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var k = mask(x, y);
                if (k <= 0)
                {
                    continue;
                }

                for (var c = 0; c < 4; c++)
                {
                    tr[x * 4 + c] = (byte)(tr[x * 4 + c] + (or[x * 4 + c] - tr[x * 4 + c]) * k + 0.5f);
                }
            }
        });
    }

    private static unsafe void Bilinear(byte* p, int rowBytes, int w, int h, float x, float y, Span<float> acc)
    {
        x = Math.Clamp(x, 0, w - 1);
        y = Math.Clamp(y, 0, h - 1);
        var ix = (int)x;
        var iy = (int)y;
        var jx = Math.Min(w - 1, ix + 1);
        var jy = Math.Min(h - 1, iy + 1);
        var fx = x - ix;
        var fy = y - iy;
        var p00 = p + (long)iy * rowBytes + ix * 4;
        var p10 = p + (long)iy * rowBytes + jx * 4;
        var p01 = p + (long)jy * rowBytes + ix * 4;
        var p11 = p + (long)jy * rowBytes + jx * 4;
        for (var c = 0; c < 4; c++)
        {
            acc[c] += (p00[c] * (1 - fx) + p10[c] * fx) * (1 - fy) + (p01[c] * (1 - fx) + p11[c] * fx) * fy;
        }
    }
}
