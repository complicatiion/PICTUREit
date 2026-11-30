using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>
/// Background effects around the subject mask (vehicle photography):
/// <list type="number">
/// <item>The image is reduced so the blur radius is about 12 px there – a blurred background has no fine detail, so this
/// costs nothing visible and keeps preview and export equally fast.</item>
/// <item>The subject is filled with the surrounding background (push-pull) <b>before</b> blurring, so the subject's colours
/// never bleed into the background as a halo.</item>
/// <item>Lens: linear-light blur with boosted highlights plus bokeh discs drawn at full resolution;
/// motion: directional blur (panning).</item>
/// <item>Composite at full size: background = (1 − mask) × depth gradient; background brightness/saturation.</item>
/// </list>
/// All sizes are relative to the image, so the reduced preview and the full-size export look the same.
/// </summary>
public static class LocalRenderer
{
    private const float WorkRadius = 12f;

    /// <summary>Applies <paramref name="local"/> to the oriented image in place.</summary>
    public static void Apply(SKBitmap image, SubjectMask mask, LocalAdjust local, Orientation orientation, CancellationToken token = default)
    {
        if (local.IsNeutral || image.Width < 2 || image.Height < 2)
        {
            return;
        }

        using var alpha = MaskRenderer.Render(image.Width, image.Height, mask, orientation);
        if (token.IsCancellationRequested)
        {
            return;
        }

        var gradient = local.Gradient ? local.OrientedGradient(orientation) : ((SKPoint, SKPoint)?)null;

        // Progressive depth: three blur levels, the gradient picks between them (radius grows with depth).
        var levels = local.Blur > 0 && gradient is not null && local.ProgressiveDepth ? new[] { 1 / 3f, 2 / 3f, 1f } : [1f];
        var backgrounds = new List<SKBitmap>();
        try
        {
            if (local.Blur > 0)
            {
                foreach (var level in levels)
                {
                    if (Background(image, alpha, local, token, level) is not { } bg)
                    {
                        return;
                    }

                    backgrounds.Add(bg);
                }
            }

            if (token.IsCancellationRequested)
            {
                return;
            }

            Composite(image, backgrounds, alpha, local, gradient);
        }
        finally
        {
            foreach (var bg in backgrounds)
            {
                bg.Dispose();
            }
        }
    }

    /// <summary>Radius (lens) or length (motion) of the blur in pixels of an image with this longer side.</summary>
    public static float BlurSize(LocalAdjust local, int longer) => local.Kind == BackgroundBlurKind.Lens
        ? MathF.Pow(local.Blur / 100f, 1.6f) * 0.028f * longer
        : local.Blur / 100f * 0.12f * longer;

    // ------------------------------------------------------------------------------------------------ background

    private static SKBitmap? Background(SKBitmap image, SKBitmap alpha, LocalAdjust local, CancellationToken token, float level = 1)
    {
        var w = image.Width;
        var h = image.Height;
        var longer = Math.Max(w, h);
        var size = Math.Max(1f, BlurSize(local, longer) * level);
        var f = Math.Min(1f, WorkRadius / size);
        f = Math.Min(f, 1536f / longer);
        f = Math.Max(f, Math.Min(1f, 64f / longer));
        var ww = Math.Max(2, (int)Math.Round(w * f));
        var wh = Math.Max(2, (int)Math.Round(h * f));
        var workSize = size * ww / w;

        using var small = BitmapOps.Resize(image, ww, wh);
        using var smallMask = ResizeAlpha(alpha, ww, wh);
        using var filled = Fill(small, smallMask);
        if (token.IsCancellationRequested)
        {
            return null;
        }

        SKBitmap blurred;
        List<Sprite>? sprites = null;
        if (local.Kind == BackgroundBlurKind.Lens)
        {
            var bokeh = local.Bokeh / 100f;
            if (bokeh > 0)
            {
                sprites = Highlights(filled, smallMask, workSize, bokeh, (float)w / ww);
            }

            blurred = EffectsRenderer.LensBlur(filled, workSize * 0.5f, bokeh * 0.6f);
        }
        else
        {
            blurred = Motion(filled, workSize, local.MotionAngle, token);
        }

        using (blurred)
        {
            if (token.IsCancellationRequested)
            {
                return null;
            }

            var up = BitmapOps.Resize(blurred, w, h);
            if (sprites is { Count: > 0 })
            {
                DrawSprites(up, sprites, size);
            }

            return up;
        }
    }

    private static SKBitmap ResizeAlpha(SKBitmap alpha, int w, int h)
    {
        var target = new SKBitmap(new SKImageInfo(w, h, SKColorType.Alpha8, SKAlphaType.Premul));
        if (!alpha.ScalePixels(target, SKFilterQuality.Medium))
        {
            using var canvas = new SKCanvas(target);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium };
            canvas.DrawBitmap(alpha, new SKRect(0, 0, w, h), paint);
        }

        return target;
    }

    /// <summary>
    /// Push-pull fill: pixels of the subject (mask ≥ ~0.6, slightly grown so its edge colours are excluded too) get the
    /// colour of the nearby background; background pixels stay as they are.
    /// </summary>
    internal static unsafe SKBitmap Fill(SKBitmap image, SKBitmap mask)
    {
        var w = image.Width;
        var h = image.Height;
        var levels = new List<(float[] C, float[] W, int Width, int Height)>();
        var c0 = new float[w * h * 4];
        var w0 = new float[w * h];
        var src = (byte*)image.GetPixels();
        var m = (byte*)mask.GetPixels();
        var anyBackground = false;
        for (var y = 0; y < h; y++)
        {
            var row = src + (long)y * image.RowBytes;
            var mrow = m + (long)y * mask.RowBytes;
            for (var x = 0; x < w; x++)
            {
                var weight = Math.Clamp(1f - mrow[x] / 255f * 1.6f, 0f, 1f);
                weight *= weight;
                var i = y * w + x;
                w0[i] = weight;
                anyBackground |= weight > 0;
                for (var c = 0; c < 4; c++)
                {
                    c0[i * 4 + c] = row[x * 4 + c] * weight;
                }
            }
        }

        var known = (float[])w0.Clone(); // w0 is filled in place by the push step
        var result = image.Copy();
        if (!anyBackground)
        {
            return result; // nothing to take colours from: the whole image is the subject
        }

        levels.Add((c0, w0, w, h));
        // Pull: halve until 1 px, weighted average (weights travel with the colours).
        while (levels[^1].Width > 1 || levels[^1].Height > 1)
        {
            var (pc, pw, lw, lh) = levels[^1];
            var nw = Math.Max(1, (lw + 1) / 2);
            var nh = Math.Max(1, (lh + 1) / 2);
            var nc = new float[nw * nh * 4];
            var nwt = new float[nw * nh];
            for (var y = 0; y < nh; y++)
            for (var x = 0; x < nw; x++)
            {
                float sw = 0, s0 = 0, s1 = 0, s2 = 0, s3 = 0;
                for (var dy = 0; dy < 2; dy++)
                for (var dx = 0; dx < 2; dx++)
                {
                    var sx = Math.Min(lw - 1, x * 2 + dx);
                    var sy = Math.Min(lh - 1, y * 2 + dy);
                    var si = sy * lw + sx;
                    sw += pw[si];
                    s0 += pc[si * 4];
                    s1 += pc[si * 4 + 1];
                    s2 += pc[si * 4 + 2];
                    s3 += pc[si * 4 + 3];
                }

                // Colours stay multiplied by their weight; a level is "known" (weight 1) once its sources carry 1 in total.
                var di = y * nw + x;
                var k = sw > 1 ? 1 / sw : 1f;
                nwt[di] = sw * k;
                nc[di * 4] = s0 * k;
                nc[di * 4 + 1] = s1 * k;
                nc[di * 4 + 2] = s2 * k;
                nc[di * 4 + 3] = s3 * k;
            }

            levels.Add((nc, nwt, nw, nh));
        }

        // Push: from coarse to fine, fill the unknown part of each level with the (bilinear) coarser level.
        for (var l = levels.Count - 2; l >= 0; l--)
        {
            var (cc, cw, cwid, chei) = levels[l + 1];
            var (fc, fw, fwid, fhei) = levels[l];
            for (var y = 0; y < fhei; y++)
            {
                var gy = Math.Clamp((y + 0.5f) / 2f - 0.5f, 0, chei - 1);
                var y0 = (int)gy;
                var y1 = Math.Min(chei - 1, y0 + 1);
                var ty = gy - y0;
                for (var x = 0; x < fwid; x++)
                {
                    var i = y * fwid + x;
                    var missing = 1 - fw[i];
                    if (missing <= 0)
                    {
                        continue;
                    }

                    var gx = Math.Clamp((x + 0.5f) / 2f - 0.5f, 0, cwid - 1);
                    var x0 = (int)gx;
                    var x1 = Math.Min(cwid - 1, x0 + 1);
                    var tx = gx - x0;
                    var i00 = y0 * cwid + x0;
                    var i10 = y0 * cwid + x1;
                    var i01 = y1 * cwid + x0;
                    var i11 = y1 * cwid + x1;
                    float Lerp(float[] a, int stride, int c) =>
                        (a[i00 * stride + c] * (1 - tx) + a[i10 * stride + c] * tx) * (1 - ty) +
                        (a[i01 * stride + c] * (1 - tx) + a[i11 * stride + c] * tx) * ty;

                    for (var c = 0; c < 4; c++)
                    {
                        fc[i * 4 + c] += missing * Lerp(cc, 4, c);
                    }

                    fw[i] += missing * Lerp(cw, 1, 0);
                }
            }
        }

        var dst = (byte*)result.GetPixels();
        for (var y = 0; y < h; y++)
        {
            var row = dst + (long)y * result.RowBytes;
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                var weight = known[i];
                if (weight >= 1)
                {
                    continue;
                }

                var total = c0Weight(levels[0].W, i);
                var a = Math.Clamp(levels[0].C[i * 4 + 3] / total, 0, 255);
                for (var c = 0; c < 3; c++)
                {
                    row[x * 4 + c] = (byte)Math.Clamp(levels[0].C[i * 4 + c] / total + 0.5f, 0, a);
                }

                row[x * 4 + 3] = (byte)(a + 0.5f);
            }
        }

        return result;

        static float c0Weight(float[] weights, int i) => Math.Max(1e-4f, weights[i]);
    }

    // ------------------------------------------------------------------------------------------------ bokeh

    private readonly record struct Sprite(float X, float Y, SKColor Color, float Strength);

    /// <summary>Bright points of the background on a coarse grid (one per cell, strongest first, at most 2500).</summary>
    private static unsafe List<Sprite> Highlights(SKBitmap filled, SKBitmap? mask, float radius, float bokeh, float toFull)
    {
        var cell = Math.Max(2, (int)(radius * 0.6f));
        var w = filled.Width;
        var h = filled.Height;
        var p = (byte*)filled.GetPixels();
        var m = mask is null ? null : (byte*)mask.GetPixels();
        var list = new List<Sprite>();
        const float threshold = 0.78f;
        for (var cy = 0; cy < h; cy += cell)
        for (var cx = 0; cx < w; cx += cell)
        {
            float best = 0;
            int bx = -1, by = -1;
            for (var y = cy; y < Math.Min(h, cy + cell); y++)
            {
                var row = p + (long)y * filled.RowBytes;
                for (var x = cx; x < Math.Min(w, cx + cell); x++)
                {
                    var l = (0.0722f * row[x * 4] + 0.7152f * row[x * 4 + 1] + 0.2126f * row[x * 4 + 2]) / 255f;
                    if (l > best)
                    {
                        best = l;
                        bx = x;
                        by = y;
                    }
                }
            }

            if (best < threshold || bx < 0 || (m != null && m[(long)by * mask!.RowBytes + bx] > 100))
            {
                continue;
            }

            var px = p + (long)by * filled.RowBytes + bx * 4;
            list.Add(new Sprite((bx + 0.5f) * toFull, (by + 0.5f) * toFull, new SKColor(px[2], px[1], px[0]),
                (best - threshold) / (1 - threshold) * bokeh));
        }

        return list.OrderByDescending(s => s.Strength).Take(2500).ToList();
    }

    /// <summary>Soft-edged discs with a faint rim, added with "screen" so they glow but never darken.</summary>
    private static void DrawSprites(SKBitmap target, List<Sprite> sprites, float radius)
    {
        using var canvas = new SKCanvas(target);
        var r = radius * 0.85f;
        foreach (var s in sprites)
        {
            var a = (byte)Math.Clamp(s.Strength * 150, 0, 150);
            if (a < 4)
            {
                continue;
            }

            var core = s.Color.WithAlpha((byte)(a * 0.75f));
            var rim = s.Color.WithAlpha(a);
            using var shader = SKShader.CreateRadialGradient(new SKPoint(s.X, s.Y), r,
                [core, core, rim, s.Color.WithAlpha(0)], [0f, 0.82f, 0.94f, 1f], SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader, IsAntialias = true, BlendMode = SKBlendMode.Screen };
            canvas.DrawCircle(s.X, s.Y, r, paint);
        }

        canvas.Flush();
    }

    /// <summary>Bokeh discs at the bright points of <paramref name="source"/>, drawn onto the blurred <paramref name="target"/> (same size).</summary>
    internal static void AddBokeh(SKBitmap target, SKBitmap source, SKBitmap? mask, float radius, float bokeh)
    {
        // Scan on a reduced copy (the grid cell is about half a disc anyway), draw at full size.
        var longer = Math.Max(source.Width, source.Height);
        var f = Math.Min(1f, Math.Max(WorkRadius / Math.Max(1, radius), 256f / longer));
        using var small = f < 1 ? BitmapOps.Resize(source, (int)Math.Round(source.Width * f), (int)Math.Round(source.Height * f)) : source.Copy();
        using var smallMask = mask is null ? null : ResizeAlpha(mask, small.Width, small.Height);
        var sprites = Highlights(small, smallMask, radius * f, bokeh, (float)source.Width / small.Width);
        if (sprites.Count > 0)
        {
            DrawSprites(target, sprites, radius);
        }
    }

    /// <summary>The image with the subject replaced by the surrounding background (blur input without halo), full size.</summary>
    internal static unsafe SKBitmap FillSubject(SKBitmap image, SKBitmap mask)
    {
        var w = image.Width;
        var h = image.Height;
        var f = Math.Min(1f, 1536f / Math.Max(w, h));
        using var small = BitmapOps.Resize(image, Math.Max(2, (int)Math.Round(w * f)), Math.Max(2, (int)Math.Round(h * f)));
        using var smallMask = ResizeAlpha(mask, small.Width, small.Height);
        using var filled = Fill(small, smallMask);
        using var up = BitmapOps.Resize(filled, w, h);
        var result = image.Copy();
        var r = (byte*)result.GetPixels();
        var u = (byte*)up.GetPixels();
        var m = (byte*)mask.GetPixels();
        Parallel.For(0, h, y =>
        {
            var row = r + (long)y * result.RowBytes;
            var urow = u + (long)y * up.RowBytes;
            var mrow = m + (long)y * mask.RowBytes;
            for (var x = 0; x < w; x++)
            {
                var k = Math.Min(1f, mrow[x] / 255f * 1.6f);
                if (k <= 0)
                {
                    continue;
                }

                for (var c = 0; c < 4; c++)
                {
                    row[x * 4 + c] = (byte)(row[x * 4 + c] + (urow[x * 4 + c] - row[x * 4 + c]) * k + 0.5f);
                }
            }
        });
        return result;
    }

    /// <summary>Red channel of a BGRA bitmap as an Alpha8 mask.</summary>
    internal static unsafe SKBitmap RedToAlpha(SKBitmap bgra)
    {
        var alpha = new SKBitmap(new SKImageInfo(bgra.Width, bgra.Height, SKColorType.Alpha8, SKAlphaType.Premul));
        var s = (byte*)bgra.GetPixels();
        var d = (byte*)alpha.GetPixels();
        for (var y = 0; y < bgra.Height; y++)
        {
            var srow = s + (long)y * bgra.RowBytes;
            var drow = d + (long)y * alpha.RowBytes;
            for (var x = 0; x < bgra.Width; x++)
            {
                drow[x] = srow[x * 4 + 2];
            }
        }

        return alpha;
    }

    // ------------------------------------------------------------------------------------------------ motion

    /// <summary>Directional blur (box along the angle, bilinear samples, clamped at the border).</summary>
    internal static unsafe SKBitmap Motion(SKBitmap source, float length, int angleDegrees, CancellationToken token = default)
    {
        var w = source.Width;
        var h = source.Height;
        var result = new SKBitmap(source.Info);
        var samples = Math.Clamp((int)Math.Ceiling(length), 2, 96);
        var rad = angleDegrees * MathF.PI / 180f;
        var dx = MathF.Cos(rad) * length / (samples - 1);
        var dy = -MathF.Sin(rad) * length / (samples - 1);
        var src = (byte*)source.GetPixels();
        var dst = (byte*)result.GetPixels();
        var srcRow = source.RowBytes;
        var dstRow = result.RowBytes;
        Parallel.For(0, h, (y, loop) =>
        {
            if (token.IsCancellationRequested)
            {
                loop.Stop(); // no exception: the caller checks the token
                return;
            }

            Span<float> acc = stackalloc float[4];
            var drow = dst + (long)y * dstRow;
            for (var x = 0; x < w; x++)
            {
                acc.Clear();
                var used = 0;
                for (var s = 0; s < samples; s++)
                {
                    var t = s - (samples - 1) / 2f;
                    var sx = x + dx * t;
                    var sy = y + dy * t;
                    // Samples outside the picture are left out (normalised at the border, no streaks of edge pixels).
                    if (sx < -0.5f || sy < -0.5f || sx > w - 0.5f || sy > h - 0.5f)
                    {
                        continue;
                    }

                    used++;
                    sx = Math.Clamp(sx, 0, w - 1);
                    sy = Math.Clamp(sy, 0, h - 1);
                    var x0 = (int)sx;
                    var y0 = (int)sy;
                    var x1 = Math.Min(w - 1, x0 + 1);
                    var y1 = Math.Min(h - 1, y0 + 1);
                    var fx = sx - x0;
                    var fy = sy - y0;
                    var p00 = src + (long)y0 * srcRow + x0 * 4;
                    var p10 = src + (long)y0 * srcRow + x1 * 4;
                    var p01 = src + (long)y1 * srcRow + x0 * 4;
                    var p11 = src + (long)y1 * srcRow + x1 * 4;
                    for (var c = 0; c < 4; c++)
                    {
                        acc[c] += (p00[c] * (1 - fx) + p10[c] * fx) * (1 - fy) + (p01[c] * (1 - fx) + p11[c] * fx) * fy;
                    }
                }

                for (var c = 0; c < 4; c++)
                {
                    drow[x * 4 + c] = (byte)(acc[c] / Math.Max(1, used) + 0.5f);
                }
            }
        });
        return result;
    }

    // ------------------------------------------------------------------------------------------------ composite

    private static unsafe void Composite(SKBitmap image, IReadOnlyList<SKBitmap> backgrounds, SKBitmap alpha, LocalAdjust local, (SKPoint Start, SKPoint End)? gradient)
    {
        var w = image.Width;
        var h = image.Height;
        var p = (byte*)image.GetPixels();
        var levels = backgrounds.Count;
        var bases = new IntPtr[levels];
        for (var i = 0; i < levels; i++)
        {
            bases[i] = backgrounds[i].GetPixels();
        }

        var m = (byte*)alpha.GetPixels();
        var rowBytes = image.RowBytes;
        var bgRow = levels > 0 ? backgrounds[0].RowBytes : 0;
        var maskRow = alpha.RowBytes;
        var exposure = MathF.Pow(2, local.Exposure / 100f * 1.5f);
        var saturation = 1 + local.Saturation / 100f;
        var adjust = local.Exposure != 0 || local.Saturation != 0;

        // Gradient in pixels: strength 1 at the start point, 0 at the end point.
        float gx = 0, gy = 0, gdx = 0, gdy = 0, glen2 = 0;
        if (gradient is { } g)
        {
            gx = g.Start.X * w;
            gy = g.Start.Y * h;
            gdx = (g.End.X - g.Start.X) * w;
            gdy = (g.End.Y - g.Start.Y) * h;
            glen2 = gdx * gdx + gdy * gdy;
        }

        Parallel.For(0, h, y =>
        {
            var row = p + (long)y * rowBytes;
            var offset = (long)y * bgRow;
            var mrow = m + (long)y * maskRow;
            for (var x = 0; x < w; x++)
            {
                var back = 1 - mrow[x] / 255f;
                if (back <= 0)
                {
                    continue;
                }

                var depth = 1f;
                if (glen2 > 1)
                {
                    var t = ((x - gx) * gdx + (y - gy) * gdy) / glen2;
                    t = Math.Clamp(t, 0, 1);
                    depth = 1 - t * t * (3 - 2 * t); // smoothstep: full at the start, none at the end
                }

                var px = row + x * 4;
                if (levels == 1)
                {
                    var k = back * depth;
                    var q = (byte*)bases[0] + offset + x * 4;
                    for (var c = 0; c < 4; c++)
                    {
                        px[c] = (byte)(px[c] + (q[c] - px[c]) * k + 0.5f);
                    }
                }
                else if (levels > 1 && depth > 0)
                {
                    // Between two blur levels (level 0 = sharp), then faded in by the mask.
                    var pos = depth * levels;
                    var i = Math.Min(levels - 1, (int)pos);
                    var frac = pos - i;
                    var hi = (byte*)bases[i] + offset + x * 4;
                    var lo = i == 0 ? px : (byte*)bases[i - 1] + offset + x * 4;
                    for (var c = 0; c < 4; c++)
                    {
                        var v = lo[c] + (hi[c] - lo[c]) * frac;
                        px[c] = (byte)(px[c] + (v - px[c]) * back + 0.5f);
                    }
                }

                if (adjust)
                {
                    // The depth gradient limits the whole background effect, brightness and saturation included.
                    var e = 1 + (exposure - 1) * back * depth;
                    var s = 1 + (saturation - 1) * back * depth;
                    float bl = px[0] * e, gr = px[1] * e, rd = px[2] * e;
                    var l = 0.0722f * bl + 0.7152f * gr + 0.2126f * rd;
                    var a = px[3];
                    px[0] = (byte)Math.Clamp(l + (bl - l) * s + 0.5f, 0, a);
                    px[1] = (byte)Math.Clamp(l + (gr - l) * s + 0.5f, 0, a);
                    px[2] = (byte)Math.Clamp(l + (rd - l) * s + 0.5f, 0, a);
                }
            }
        });
    }
}
