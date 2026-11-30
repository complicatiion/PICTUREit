using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>
/// Runs an <see cref="EditState"/> on a bitmap: orientation → redactions → local (mask) → straighten/crop → color LUT (adjustments + filter) → extended look → vignette → sharpening.
/// The preview calls it with a scaled-down copy (<paramref name="scale"/> &lt; 1), the export with the full image (scale 1).
/// </summary>
public static class EditRenderer
{
    public const int LutSize = 33;

    /// <param name="upright">The image as shown in the viewer (EXIF orientation applied), possibly scaled down.</param>
    /// <param name="state">Edit parameters (crop in full-size pixels).</param>
    /// <param name="scale">Size of <paramref name="upright"/> relative to the full image.</param>
    /// <param name="filter">LUT of the selected filter (null = none).</param>
    /// <param name="applyCrop">False for the crop tab: shows the whole straightened image.</param>
    public static SKBitmap Render(SKBitmap upright, EditState state, double scale, Lut3D? filter, bool applyCrop = true, CancellationToken token = default)
        => TryRender(upright, state, scale, filter, applyCrop, token) ?? throw new OperationCanceledException(token);

    /// <summary>
    /// Like <see cref="Render"/>, but returns null when <paramref name="token"/> is cancelled – without throwing.
    /// The live preview cancels on every slider step; exceptions there cost time and stop the debugger.
    /// </summary>
    public static SKBitmap? TryRender(SKBitmap upright, EditState state, double scale, Lut3D? filter, bool applyCrop = true,
        CancellationToken token = default, RenderCache? cache = null)
    {
        if (token.IsCancellationRequested)
        {
            return null;
        }

        using var oriented = cache?.TryGet(upright, state) ?? Oriented(upright, state, token, cache);
        if (oriented is null || token.IsCancellationRequested)
        {
            return null;
        }

        var result = Geometry(oriented, state, scale, applyCrop);
        try
        {
            if (!token.IsCancellationRequested)
            {
                var lut = BuildColorLut(state.Adjust, filter, (float)state.FilterStrength);
                lut?.ApplyInPlace(result, token);
            }

            if (!token.IsCancellationRequested && !state.Style.IsNeutral)
            {
                // The subject mask follows straighten/crop: rendered on the oriented size, then through the same geometry.
                using var mask = (state.Style.OnlySubject || PICTUREit.Core.Looks.StyleLibrary.NeedsMask(state.Style.Kind)) && (state.Mask.HasItems || state.Mask.Invert)
                    ? GeometryMask(oriented.Width, oriented.Height, state, scale, applyCrop)
                    : null;
                var styled = PICTUREit.Core.Looks.StyleRenderer.Apply(result, state.Style, mask);
                if (!ReferenceEquals(styled, result))
                {
                    result.Dispose();
                    result = styled;
                }
            }

            if (!token.IsCancellationRequested)
            {
                // "Protect subject": the Local mask, sent through the same straighten/crop as the image.
                using var protect = state.Fx.ProtectSubject && state.Fx.Blur > 0 && (state.Mask.HasItems || state.Mask.Invert)
                    ? GeometryMask(oriented.Width, oriented.Height, state, scale, applyCrop)
                    : null;
                using var protectAlpha = protect is null ? null : LocalRenderer.RedToAlpha(protect);
                result = EffectsRenderer.Apply(result, state.Fx, scale, token, protectAlpha);
            }

            if (!token.IsCancellationRequested && state.Adjust.Vignette != 0)
            {
                var lens = state.Fx.LensFocus;
                if (state.Fx.CenterOnFocus)
                {
                    ApplyVignette(result, state.Adjust.Vignette / 100f, state.Fx.VignetteSize / 100f, state.Fx.VignetteFeather / 100f,
                        (float)lens.X, (float)lens.Y, (float)lens.Angle, (float)lens.Aspect);
                }
                else
                {
                    ApplyVignette(result, state.Adjust.Vignette / 100f, state.Fx.VignetteSize / 100f, state.Fx.VignetteFeather / 100f);
                }
            }

            if (!token.IsCancellationRequested && state.Adjust.Sharpness > 0)
            {
                var sharpened = Sharpen(result, state.Adjust.Sharpness / 100f, state.Adjust.SharpenRadius * scale);
                result.Dispose();
                result = sharpened;
            }

            // Lens flare last: light on top of the finished picture.
            if (!token.IsCancellationRequested && state.HasVisibleFlares)
            {
                // Light behind the subject: the Areas mask in the geometry of the result cuts the flare out.
                var layers = state.FlareLayers.Where(f => f.Visible && !f.IsNeutral).ToArray();
                using var subject = layers.Any(f => f.BehindSubject) && (state.Mask.HasItems || state.Mask.Invert)
                    ? GeometryMask(oriented.Width, oriented.Height, state, scale, applyCrop)
                    : null;
                using var subjectAlpha = subject is null ? null : LocalRenderer.RedToAlpha(subject);
                foreach (var flare in layers)
                {
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    FlareRenderer.Apply(result, flare, token, flare.BehindSubject ? subjectAlpha : null);
                }
            }

            if (token.IsCancellationRequested)
            {
                result.Dispose();
                return null;
            }

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <summary>Orientation → redactions → local effects (the expensive part the preview cache keeps).</summary>
    private static SKBitmap? Oriented(SKBitmap upright, EditState state, CancellationToken token, RenderCache? cache)
    {
        var oriented = state.Orientation.ApplyTo(upright);

        // Redactions first: crop, straighten and every effect work on the already hidden pixels.
        RedactionRenderer.Apply(oriented, state.Redactions, state.Orientation, token);

        // Background effects around the subject mask on the whole (uncropped) image: blur at the crop edge uses real pixels.
        if (!token.IsCancellationRequested)
        {
            LocalRenderer.Apply(oriented, state.Mask, state.Local, state.Orientation, token);
        }

        if (!token.IsCancellationRequested && !state.Paint.IsNeutral)
        {
            PaintBlurRenderer.Apply(oriented, state.Paint, state.Orientation, token);
        }

        if (token.IsCancellationRequested)
        {
            oriented.Dispose();
            return null;
        }

        cache?.Store(upright, state, oriented);
        return oriented;
    }

    /// <summary>The subject mask as a BGRA bitmap (white = subject) in the geometry of the rendered result.</summary>
    private static SKBitmap GeometryMask(int width, int height, EditState state, double scale, bool applyCrop)
    {
        using var alpha = MaskRenderer.Render(width, height, state.Mask, state.Orientation);
        using var bgra = BitmapOps.Create(width, height);
        using (var canvas = new SKCanvas(bgra))
        {
            canvas.Clear(SKColors.Black);
            using var paint = new SKPaint { Color = SKColors.White };
            canvas.DrawBitmap(alpha, 0, 0, paint); // alpha-only bitmap: drawn with the paint colour
        }

        return Geometry(bgra, state, scale, applyCrop);
    }

    /// <summary>Straighten and crop on the oriented image.</summary>
    public static SKBitmap Geometry(SKBitmap oriented, EditState state, double scale, bool applyCrop)
    {
        var w = oriented.Width;
        var h = oriented.Height;
        var angle = state.Straighten;
        var crop = applyCrop && state.Crop is { } c ? c.Scale(scale) : CropRect.Full(w, h);
        var outW = Math.Max(1, (int)Math.Round(crop.Width));
        var outH = Math.Max(1, (int)Math.Round(crop.Height));

        var exact = Math.Abs(angle) < 0.001 &&
                    Math.Abs(crop.X - Math.Round(crop.X)) < 0.01 && Math.Abs(crop.Y - Math.Round(crop.Y)) < 0.01;
        if (exact)
        {
            if (outW == w && outH == h && (int)Math.Round(crop.X) == 0 && (int)Math.Round(crop.Y) == 0)
            {
                return oriented.Copy();
            }

            var x = (int)Math.Round(crop.X);
            var y = (int)Math.Round(crop.Y);
            return BitmapOps.Crop(oriented, new SKRectI(x, y, x + outW, y + outH));
        }

        var result = new SKBitmap(new SKImageInfo(outW, outH, SKColorType.Bgra8888, SKAlphaType.Premul, ImageDecoder.Srgb));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate((float)-crop.X, (float)-crop.Y);
        canvas.RotateDegrees((float)angle, w / 2f, h / 2f);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
        canvas.DrawBitmap(oriented, 0, 0, paint);
        canvas.Flush();
        return result;
    }

    /// <summary>One LUT for adjustments and filter (null when both are neutral).</summary>
    public static Lut3D? BuildColorLut(Adjustments adjust, Lut3D? filter, float strength, int size = LutSize)
    {
        var useFilter = filter is not null && strength > 0.001f;
        if (!adjust.HasColor && !useFilter)
        {
            return null;
        }

        return Lut3D.FromFunction(size, (r, g, b) =>
        {
            var (ar, ag, ab) = adjust.HasColor ? ColorPipeline.Apply(adjust, r, g, b) : (r, g, b);
            if (adjust.Hsl is { IsNeutral: false } hsl)
            {
                (ar, ag, ab) = hsl.Apply(Math.Clamp(ar, 0, 1), Math.Clamp(ag, 0, 1), Math.Clamp(ab, 0, 1));
            }
            if (!useFilter)
            {
                return (ar, ag, ab);
            }

            var (fr, fg, fb) = filter!.Sample(ar, ag, ab);
            return (ar + (fr - ar) * strength, ag + (fg - ag) * strength, ab + (fb - ab) * strength);
        });
    }

    /// <summary>Positive = darker edges, negative = lighter edges.</summary>
    /// <param name="size">−1 small … +1 large (0 = default).</param>
    /// <param name="feather">0 hard … 1 very soft (0.5 = default).</param>
    /// <param name="angle">Turn of the vignette ellipse in degrees (lens focus).</param>
    /// <param name="aspect">Height of the ellipse relative to its width (lens focus, 0.2 … 1).</param>
    public static unsafe void ApplyVignette(SKBitmap bitmap, float amount, float size = 0, float feather = 0.5f, float centerX = 0.5f, float centerY = 0.5f,
        float angle = 0, float aspect = 1)
    {
        var cos = MathF.Cos(angle * MathF.PI / 180);
        var sin = MathF.Sin(angle * MathF.PI / 180);
        aspect = Math.Clamp(aspect, 0.2f, 1f);
        var inner = Math.Clamp(0.25f + size * 0.35f + (0.5f - feather) * 0.4f, 0f, 1.2f);
        var outer = Math.Max(inner + 0.05f, 1.05f + size * 0.35f - (0.5f - feather) * 0.4f);
        var basePtr = bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        var w = bitmap.Width;
        var h = bitmap.Height;
        var cx = (w - 1) * centerX;
        var cy = (h - 1) * centerY;
        var rx = Math.Max(1f, w / 2f);
        var ry = Math.Max(1f, h / 2f);
        Parallel.For(0, h, y =>
        {
            var row = (byte*)basePtr + (long)y * rowBytes;
            var py = (y - cy) / ry;
            for (var x = 0; x < w; x++)
            {
                var px = (x - cx) / rx;
                var dx = px * cos + py * sin;
                var dy = (-px * sin + py * cos) / aspect;
                var d = MathF.Sqrt(dx * dx + dy * dy) / 1.4142135f;
                var t = SmoothStep(inner, outer, d);
                if (t <= 0)
                {
                    continue;
                }

                var p = row + x * 4;
                int a = p[3];
                if (amount > 0)
                {
                    var f = 1f - amount * 0.85f * t;
                    p[0] = (byte)(p[0] * f);
                    p[1] = (byte)(p[1] * f);
                    p[2] = (byte)(p[2] * f);
                }
                else
                {
                    var f = -amount * 0.7f * t;
                    p[0] = (byte)(p[0] + (a - p[0]) * f);
                    p[1] = (byte)(p[1] + (a - p[1]) * f);
                    p[2] = (byte)(p[2] + (a - p[2]) * f);
                }
            }
        });
    }

    /// <summary>
    /// Unsharp mask: result = image + amount · (image − blurred), with an own separable Gaussian (mirrored edges).
    /// Skia skips blurs below sigma ≈ 0.6, which made sharpening invisible in the down-scaled preview; here the
    /// preview uses at least 0.8 px and lowers the amount accordingly, so it looks like the full-size result.
    /// </summary>
    /// <param name="sigma">Radius in pixels of this bitmap (full-size radius × preview scale).</param>
    public static unsafe SKBitmap Sharpen(SKBitmap source, float amount, double sigma)
    {
        var effective = Math.Max(0.8, sigma);
        var k = amount * 1.6f * (float)Math.Min(1, Math.Pow(Math.Max(sigma, 0.1) / effective, 0.5));
        var w = source.Width;
        var h = source.Height;
        var rowBytes = source.RowBytes;
        var kernel = GaussianKernel(effective);
        var r = kernel.Length / 2;
        var src = (byte*)source.GetPixels();
        var result = source.Copy();
        var dst = (byte*)result.GetPixels();
        var dstRow = result.RowBytes;

        // Bands of rows keep the float buffer small (large photos would need hundreds of MB otherwise).
        const int band = 64;
        var bands = (h + band - 1) / band;
        Parallel.For(0, bands, bi =>
        {
            var y0 = bi * band;
            var y1 = Math.Min(h, y0 + band);
            var t0 = y0 - r;
            var rows = y1 - y0 + 2 * r;
            var temp = new float[(long)rows * w * 3];

            // Horizontal pass for the band plus r rows above and below (mirrored at the image edges).
            for (var ty = 0; ty < rows; ty++)
            {
                var row = src + (long)Mirror(t0 + ty, h) * rowBytes;
                for (var x = 0; x < w; x++)
                {
                    float b = 0, g = 0, rr = 0;
                    for (var i = -r; i <= r; i++)
                    {
                        var xx = Mirror(x + i, w);
                        var wgt = kernel[i + r];
                        b += row[xx * 4] * wgt;
                        g += row[xx * 4 + 1] * wgt;
                        rr += row[xx * 4 + 2] * wgt;
                    }

                    var o = ((long)ty * w + x) * 3;
                    temp[o] = b;
                    temp[o + 1] = g;
                    temp[o + 2] = rr;
                }
            }

            // Vertical pass and unsharp mask.
            for (var y = y0; y < y1; y++)
            {
                var d = dst + (long)y * dstRow;
                for (var x = 0; x < w; x++)
                {
                    float b = 0, g = 0, rr = 0;
                    for (var i = -r; i <= r; i++)
                    {
                        var o = ((long)(y - t0 + i) * w + x) * 3;
                        var wgt = kernel[i + r];
                        b += temp[o] * wgt;
                        g += temp[o + 1] * wgt;
                        rr += temp[o + 2] * wgt;
                    }

                    int a = d[x * 4 + 3];
                    d[x * 4] = Unsharp(d[x * 4], b, k, a);
                    d[x * 4 + 1] = Unsharp(d[x * 4 + 1], g, k, a);
                    d[x * 4 + 2] = Unsharp(d[x * 4 + 2], rr, k, a);
                }
            }
        });
        return result;
    }

    private static byte Unsharp(byte value, float blurred, float k, int alpha)
    {
        var v = value + k * (value - blurred);
        return (byte)Math.Clamp((int)(v + 0.5f), 0, alpha);
    }

    private static int Mirror(int i, int n)
    {
        if (n == 1)
        {
            return 0;
        }

        while (i < 0 || i >= n)
        {
            i = i < 0 ? -i - 1 : 2 * n - i - 1;
        }

        return i;
    }

    private static float[] GaussianKernel(double sigma)
    {
        var r = Math.Max(1, (int)Math.Ceiling(sigma * 3));
        var k = new float[2 * r + 1];
        double sum = 0;
        for (var i = -r; i <= r; i++)
        {
            sum += k[i + r] = (float)Math.Exp(-i * i / (2 * sigma * sigma));
        }

        for (var i = 0; i < k.Length; i++)
        {
            k[i] = (float)(k[i] / sum);
        }

        return k;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3 - 2 * t);
    }
}
