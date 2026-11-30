using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>
/// Renders <see cref="BlurPaint"/> on the oriented image (before straighten/crop, like the mask): the painted grey value
/// picks between four blur levels (sharp, ¼, ½, full) and blends smoothly between neighbours – a variable blur that stays fast.
/// </summary>
public static class PaintBlurRenderer
{
    public static unsafe void Apply(SKBitmap image, BlurPaint paint, Orientation orientation, CancellationToken token = default)
    {
        if (paint.IsNeutral || image.Width < 2 || image.Height < 2)
        {
            return;
        }

        var w = image.Width;
        var h = image.Height;
        var longer = Math.Max(w, h);
        using var map = MaskRenderer.Render(w, h, new SubjectMask { Items = paint.Items, Feather = paint.Feather }, orientation);
        var sigma = Math.Max(0.6f, MathF.Pow(paint.Strength / 100f, 1.6f) * longer * 0.03f);
        var levels = new SKBitmap[3];
        try
        {
            for (var i = 0; i < 3 && !token.IsCancellationRequested; i++)
            {
                var s = sigma * (i switch { 0 => 0.22f, 1 => 0.5f, _ => 1f });
                levels[i] = EffectsRenderer.Blur(image, Math.Max(0.5f, s));
            }

            if (token.IsCancellationRequested)
            {
                return;
            }

            if (paint.LensBokeh)
            {
                LocalRenderer.AddBokeh(levels[2], image, null, sigma * 2.2f, Math.Max(0.35f, paint.Bokeh / 100f));
            }

            var dst = (byte*)image.GetPixels();
            var m = (byte*)map.GetPixels();
            var l1 = (byte*)levels[0].GetPixels();
            var l2 = (byte*)levels[1].GetPixels();
            var l3 = (byte*)levels[2].GetPixels();
            var rowBytes = image.RowBytes;
            var mRow = map.RowBytes;
            Parallel.For(0, h, y =>
            {
                var drow = dst + (long)y * rowBytes;
                var mrow = m + (long)y * mRow;
                for (var x = 0; x < w; x++)
                {
                    var v = mrow[x] / 255f * 3f;
                    if (v <= 0.002f)
                    {
                        continue;
                    }

                    var o = (long)y * rowBytes + x * 4;
                    byte* a;
                    byte* b;
                    float t;
                    if (v < 1)
                    {
                        a = drow + x * 4;
                        b = l1 + o;
                        t = v;
                    }
                    else if (v < 2)
                    {
                        a = l1 + o;
                        b = l2 + o;
                        t = v - 1;
                    }
                    else
                    {
                        a = l2 + o;
                        b = l3 + o;
                        t = Math.Min(1, v - 2);
                    }

                    var d = drow + x * 4;
                    for (var c = 0; c < 4; c++)
                    {
                        d[c] = (byte)(a[c] + (b[c] - a[c]) * t + 0.5f);
                    }
                }
            });
        }
        finally
        {
            foreach (var level in levels)
            {
                level?.Dispose();
            }
        }
    }
}
