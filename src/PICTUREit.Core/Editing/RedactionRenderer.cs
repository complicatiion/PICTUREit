using System.Collections.Immutable;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>Burns <see cref="Redaction"/>s into a bitmap (in place).</summary>
public static class RedactionRenderer
{
    /// <param name="bitmap">The oriented image (any scale).</param>
    /// <param name="redactions">Areas in upright coordinates.</param>
    /// <param name="orientation">Orientation that turned the upright image into <paramref name="bitmap"/>.</param>
    public static void Apply(SKBitmap bitmap, ImmutableArray<Redaction> redactions, Orientation orientation, CancellationToken token = default)
    {
        if (redactions.IsDefaultOrEmpty)
        {
            return;
        }

        foreach (var redaction in redactions)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            if (!redaction.Hidden)
            {
                Apply(bitmap, redaction.ToOriented(orientation));
            }
        }
    }

    /// <summary>One area, already in the coordinates of <paramref name="bitmap"/>.</summary>
    public static void Apply(SKBitmap bitmap, Redaction r)
    {
        var w = bitmap.Width;
        var h = bitmap.Height;
        var quad = r.Quad.Select(p => new SKPoint(p.X * w, p.Y * h)).ToArray();
        using var outline = Redaction.Outline(quad, r.Shape);
        var rect = outline.Bounds;
        rect.Intersect(new SKRect(0, 0, w, h));
        if (rect.Width < 0.5f || rect.Height < 0.5f)
        {
            return;
        }

        var bounds = SKRectI.Round(rect);
        bounds.Intersect(new SKRectI(0, 0, w, h));
        if (bounds.Width < 1 || bounds.Height < 1)
        {
            return;
        }

        var s = Math.Clamp(r.Strength, 10, 100) / 100f;
        var size = Math.Max(bounds.Width, bounds.Height);

        // Distorted plates: the mosaic follows the plate (blocks in the quad's own grid), not the image axes.
        if (r.Mode == RedactionMode.Pixelate && r.IsQuad)
        {
            PixelateQuad(bitmap, quad, r.Shape, bounds, s);
            return;
        }

        using var canvas = new SKCanvas(bitmap);
        canvas.Save();
        canvas.ClipPath(outline, SKClipOperation.Intersect, antialias: true);

        switch (r.Mode)
        {
            case RedactionMode.Fill:
                canvas.Clear(SKColors.Black);
                break;

            case RedactionMode.Pixelate:
            {
                // Block size relative to the area: strength 100 leaves ~5 blocks across the longer side.
                var block = Math.Max(2, (int)Math.Round(size * (0.04f + 0.16f * s)));
                using var region = BitmapOps.Crop(bitmap, bounds);
                var sw = Math.Max(1, (int)Math.Ceiling(bounds.Width / (double)block));
                var sh = Math.Max(1, (int)Math.Ceiling(bounds.Height / (double)block));
                using var small = region.Resize(new SKImageInfo(sw, sh, region.ColorType, region.AlphaType), SKFilterQuality.Medium);
                using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, BlendMode = SKBlendMode.Src };
                canvas.DrawBitmap(small, new SKRect(bounds.Left, bounds.Top, bounds.Left + sw * block, bounds.Top + sh * block), paint);
                break;
            }

            default:
            {
                // Sigma relative to the area (strength 100 ≈ 30 % of the longer side), surroundings included so the
                // blur blends in. Both passes together reach 4.5 σ: the padding is that wide, so the mirrored copy that
                // EffectsRenderer.Blur adds at the region border never reaches the area (no ghost edge); at the image
                // border the mirror is exactly what is wanted (like Photoshop, no dark or transparent rim).
                var sigma = Math.Max(2f, size * (0.05f + 0.25f * s));
                var feather = r.Feather / 100f * size * 0.25f;
                var pad = (int)Math.Ceiling(sigma * 4.5f + feather * 1.3f) + 2;
                var outer = new SKRectI(bounds.Left - pad, bounds.Top - pad, bounds.Right + pad, bounds.Bottom + pad);
                outer.Intersect(new SKRectI(0, 0, w, h));
                using var region = BitmapOps.Crop(bitmap, outer);
                // Two passes: the first flattens the details, the second removes what is left of their structure.
                using var first = EffectsRenderer.Blur(region, sigma);
                using var blurred = EffectsRenderer.Blur(first, sigma * 0.5f);
                if (feather < 0.5f)
                {
                    using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
                    canvas.DrawBitmap(blurred, outer.Left, outer.Top, paint);
                    break;
                }

                // Soft edge: the area stays fully blurred, the blur fades out around it (hard shape + blurred shape).
                canvas.Restore();
                canvas.Save();
                using var mask = new SKBitmap(new SKImageInfo(outer.Width, outer.Height, SKColorType.Alpha8, SKAlphaType.Premul));
                using (var mc = new SKCanvas(mask))
                {
                    mc.Clear(SKColors.Transparent);
                    mc.Translate(-outer.Left, -outer.Top);
                    using var soft = new SKPaint { Color = SKColors.White, IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, feather * 0.4f) };
                    mc.DrawPath(outline, soft);
                    using var hard = new SKPaint { Color = SKColors.White, IsAntialias = true };
                    mc.DrawPath(outline, hard);
                }

                using var shader = SKShader.CreateBitmap(blurred, SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, SKMatrix.CreateTranslation(outer.Left, outer.Top));
                using var blend = new SKPaint { Shader = shader, BlendMode = SKBlendMode.SrcOver };
                canvas.DrawBitmap(mask, outer.Left, outer.Top, blend);
                break;
            }
        }

        canvas.Flush();
    }

    /// <summary>Mosaic in the coordinates of the quad: each block is a cell of the distorted grid, filled with its average colour.</summary>
    private static unsafe void PixelateQuad(SKBitmap bitmap, SKPoint[] quad, RedactionShape shape, SKRectI bounds, float strength)
    {
        var toQuad = Redaction.SquareToQuad(quad);
        if (!toQuad.TryInvert(out var toUnit))
        {
            return;
        }

        static float Dist(SKPoint a, SKPoint b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        var width = (Dist(quad[0], quad[1]) + Dist(quad[3], quad[2])) / 2;
        var height = (Dist(quad[0], quad[3]) + Dist(quad[1], quad[2])) / 2;
        var block = Math.Max(2f, Math.Max(width, height) * (0.04f + 0.16f * strength));
        var nx = Math.Max(1, (int)MathF.Round(width / block));
        var ny = Math.Max(1, (int)MathF.Round(height / block));
        var sums = new double[nx * ny * 4];
        var counts = new int[nx * ny];
        var cells = new int[bounds.Width * bounds.Height];
        var p = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        for (var y = bounds.Top; y < bounds.Bottom; y++)
        for (var x = bounds.Left; x < bounds.Right; x++)
        {
            var uv = toUnit.MapPoint(x + 0.5f, y + 0.5f);
            var k = (y - bounds.Top) * bounds.Width + (x - bounds.Left);
            var inside = uv.X is >= 0 and < 1 && uv.Y is >= 0 and < 1 &&
                         (shape != RedactionShape.Ellipse || (uv.X - 0.5f) * (uv.X - 0.5f) + (uv.Y - 0.5f) * (uv.Y - 0.5f) <= 0.25f);
            if (!inside)
            {
                cells[k] = -1;
                continue;
            }

            var cell = Math.Min(ny - 1, (int)(uv.Y * ny)) * nx + Math.Min(nx - 1, (int)(uv.X * nx));
            cells[k] = cell;
            var px = p + (long)y * rowBytes + x * 4;
            for (var c = 0; c < 4; c++)
            {
                sums[cell * 4 + c] += px[c];
            }

            counts[cell]++;
        }

        for (var y = bounds.Top; y < bounds.Bottom; y++)
        for (var x = bounds.Left; x < bounds.Right; x++)
        {
            var cell = cells[(y - bounds.Top) * bounds.Width + (x - bounds.Left)];
            if (cell < 0 || counts[cell] == 0)
            {
                continue;
            }

            var px = p + (long)y * rowBytes + x * 4;
            for (var c = 0; c < 4; c++)
            {
                px[c] = (byte)(sums[cell * 4 + c] / counts[cell] + 0.5);
            }
        }
    }
}
