using PICTUREit.Core.Editing;
using SkiaSharp;

namespace PICTUREit.Core.Collage;

/// <summary>Renders a <see cref="CollageDocument"/> at any size (preview or export). Pictures come from a loader (upright bitmaps).</summary>
public static class CollageRenderer
{
    /// <summary>Slot rectangle in canvas pixels (template: spacing between slots, margin at the border; free: as placed).</summary>
    public static SKRect CellRect(CollageDocument doc, CollageCell cell, float width, float height)
    {
        var shorter = Math.Min(width, height);
        var m = (float)doc.Margin * shorter;
        var s = (float)doc.Spacing * shorter;
        var iw = width - 2 * m;
        var ih = height - 2 * m;
        var x0 = m + (float)cell.X * iw;
        var y0 = m + (float)cell.Y * ih;
        var x1 = m + (float)(cell.X + cell.Width) * iw;
        var y1 = m + (float)(cell.Y + cell.Height) * ih;
        if (!doc.Freeform)
        {
            const double eps = 0.001;
            x0 += cell.X <= eps ? 0 : s / 2;
            y0 += cell.Y <= eps ? 0 : s / 2;
            x1 -= cell.X + cell.Width >= 1 - eps ? 0 : s / 2;
            y1 -= cell.Y + cell.Height >= 1 - eps ? 0 : s / 2;
        }

        return new SKRect(x0, y0, Math.Max(x0 + 1, x1), Math.Max(y0 + 1, y1));
    }

    /// <param name="load">Returns the upright picture for a path (owned by the caller, not disposed here) or null.</param>
    /// <param name="placeholders">Draw empty slots as grey boxes (editor).</param>
    public static SKBitmap Render(CollageDocument doc, int width, int height, Func<string, SKBitmap?> load, bool placeholders = false,
        int selected = -1, CancellationToken token = default)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        DrawBackground(canvas, doc, width, height, load);
        var shorter = Math.Min(width, height);
        var radius = (float)doc.Radius * shorter;
        for (var i = 0; i < doc.Cells.Length && !token.IsCancellationRequested; i++)
        {
            var cell = doc.Cells[i];
            var rect = CellRect(doc, cell, width, height);
            canvas.Save();
            if (doc.Freeform && Math.Abs(cell.Rotation) > 0.01)
            {
                canvas.RotateDegrees((float)cell.Rotation, rect.MidX, rect.MidY);
            }

            if (doc.Freeform)
            {
                var frame = (float)doc.Frame * shorter;
                var outer = SKRect.Inflate(rect, frame, frame);
                if (doc.Shadow)
                {
                    using var shadow = new SKPaint
                    {
                        Color = new SKColor(0, 0, 0, 90), IsAntialias = true,
                        MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, shorter * 0.008f)
                    };
                    canvas.DrawRoundRect(SKRect.Create(outer.Left + shorter * 0.004f, outer.Top + shorter * 0.006f, outer.Width, outer.Height), radius, radius, shadow);
                }

                if (frame > 0)
                {
                    using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
                    canvas.DrawRoundRect(outer, radius, radius, white);
                }
            }

            using (var clip = new SKRoundRect(rect, radius, radius))
            {
                canvas.ClipRoundRect(clip, SKClipOperation.Intersect, true);
            }

            var picture = cell.Path is { } p ? load(p) : null;
            if (picture is not null)
            {
                DrawCover(canvas, picture, rect, cell);
            }
            else if (placeholders)
            {
                using var fill = new SKPaint { Color = new SKColor(128, 128, 128, 70) };
                canvas.DrawRect(rect, fill);
                using var plus = new SKPaint { Color = new SKColor(255, 255, 255, 170), IsAntialias = true, StrokeWidth = Math.Max(2, shorter * 0.004f), Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
                var l = Math.Min(rect.Width, rect.Height) * 0.12f;
                canvas.DrawLine(rect.MidX - l, rect.MidY, rect.MidX + l, rect.MidY, plus);
                canvas.DrawLine(rect.MidX, rect.MidY - l, rect.MidX, rect.MidY + l, plus);
            }

            canvas.Restore();
        }

        foreach (var text in doc.Texts)
        {
            DrawText(canvas, text, width, height);
        }

        canvas.Flush();
        return bitmap;
    }

    /// <summary>The picture fills the slot (cover), turned by quarter turns, zoomed and moved by the cell's values.</summary>
    public static void DrawCover(SKCanvas canvas, SKBitmap picture, SKRect rect, CollageCell cell)
    {
        var turned = cell.Turns % 2 == 1;
        float iw = turned ? picture.Height : picture.Width;
        float ih = turned ? picture.Width : picture.Height;
        var scale = Math.Max(rect.Width / iw, rect.Height / ih) * (float)Math.Max(1, cell.Zoom);
        var dw = iw * scale;
        var dh = ih * scale;
        var cx = rect.MidX - (float)cell.PanX * (dw - rect.Width) / 2;
        var cy = rect.MidY - (float)cell.PanY * (dh - rect.Height) / 2;
        canvas.Save();
        canvas.Translate(cx, cy);
        canvas.RotateDegrees(cell.Turns * 90);
        canvas.Scale(scale);
        using var image = SKImage.FromBitmap(picture);
        using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
        canvas.DrawImage(image, new SKRect(-picture.Width / 2f, -picture.Height / 2f, picture.Width / 2f, picture.Height / 2f), paint);
        canvas.Restore();
    }

    private static void DrawBackground(SKCanvas canvas, CollageDocument doc, int width, int height, Func<string, SKBitmap?> load)
    {
        var c1 = ParseColor(doc.Color1, SKColors.White);
        var c2 = ParseColor(doc.Color2, SKColors.Black);
        switch (doc.Background)
        {
            case CollageBackground.Gradient:
            {
                var a = doc.GradientAngle * Math.PI / 180;
                var dx = (float)Math.Cos(a) * width / 2;
                var dy = (float)Math.Sin(a) * height / 2;
                using var shader = SKShader.CreateLinearGradient(new SKPoint(width / 2f - dx, height / 2f - dy),
                    new SKPoint(width / 2f + dx, height / 2f + dy), [c1, c2], SKShaderTileMode.Clamp);
                using var paint = new SKPaint { Shader = shader };
                canvas.DrawRect(0, 0, width, height, paint);
                break;
            }
            case CollageBackground.BlurredPhoto when doc.Cells.FirstOrDefault(c => c.Path is not null)?.Path is { } path && load(path) is { } picture:
            {
                canvas.Clear(c1);
                using var layer = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
                using (var lc = new SKCanvas(layer))
                {
                    DrawCover(lc, picture, new SKRect(0, 0, width, height), new CollageCell());
                }

                using var blurred = EffectsRenderer.Blur(layer, Math.Max(2, Math.Min(width, height) * 0.03f));
                using var dim = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(0, 0, 0, 60), SKBlendMode.SrcOver) };
                canvas.DrawBitmap(blurred, 0, 0, dim);
                break;
            }
            case CollageBackground.Transparent:
                canvas.Clear(SKColors.Transparent);
                break;
            default:
                canvas.Clear(c1);
                break;
        }
    }

    private static SKPaint TextPaint(CollageText text, int height)
    {
        var typeface = SKTypeface.FromFamilyName(string.IsNullOrWhiteSpace(text.Font) ? null : text.Font,
            text.Bold ? SKFontStyle.Bold : SKFontStyle.Normal) ?? SKTypeface.Default;
        return new SKPaint
        {
            Typeface = typeface,
            TextSize = (float)Math.Max(4, text.Size * height),
            TextAlign = SKTextAlign.Center,
            IsAntialias = true,
            Color = ParseColor(text.Color, SKColors.White)
        };
    }

    public static void DrawText(SKCanvas canvas, CollageText text, int width, int height)
    {
        if (string.IsNullOrWhiteSpace(text.Text))
        {
            return;
        }

        using var paint = TextPaint(text, height);
        var lines = text.Text.Replace("\r", "").Split('\n');
        var lineHeight = paint.FontSpacing;
        var x = (float)text.X * width;
        var y = (float)text.Y * height;
        canvas.Save();
        canvas.RotateDegrees((float)text.Rotation, x, y);
        if (text.Shadow)
        {
            paint.ImageFilter = SKImageFilter.CreateDropShadow(0, paint.TextSize * 0.05f, paint.TextSize * 0.08f, paint.TextSize * 0.08f, new SKColor(0, 0, 0, 150));
        }

        var top = y - lineHeight * lines.Length / 2 - paint.FontMetrics.Ascent;
        for (var i = 0; i < lines.Length; i++)
        {
            canvas.DrawText(lines[i], x, top + i * lineHeight, paint);
        }

        canvas.Restore();
    }

    /// <summary>Text bounds in canvas pixels (hit test in the editor).</summary>
    public static SKRect TextBounds(CollageText text, int width, int height)
    {
        using var paint = TextPaint(text, height);
        var lines = (string.IsNullOrEmpty(text.Text) ? " " : text.Text).Replace("\r", "").Split('\n');
        var w = lines.Max(l => paint.MeasureText(l));
        var h = paint.FontSpacing * lines.Length;
        var x = (float)text.X * width;
        var y = (float)text.Y * height;
        return new SKRect(x - w / 2, y - h / 2, x + w / 2, y + h / 2);
    }

    public static SKColor ParseColor(string? hex, SKColor fallback) =>
        hex is not null && SKColor.TryParse(hex, out var c) ? c : fallback;
}
