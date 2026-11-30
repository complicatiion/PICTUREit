using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>
/// Draws a <see cref="LensFlare"/> (Skia, CPU, resolution independent): flare parts on a layer (screen blend), then rain drops
/// that refract the picture, then lens dirt lit by the flare. Dirt patterns are cached per size and settings.
/// </summary>
public static class FlareRenderer
{
    /// <param name="subject">Subject mask (alpha = subject) for <see cref="LensFlare.BehindSubject"/>; null = none.</param>
    public static void Apply(SKBitmap bitmap, LensFlare flare, CancellationToken token = default, SKBitmap? subject = null)
    {
        if (flare.IsNeutral || bitmap.Width < 2 || bitmap.Height < 2)
        {
            return;
        }

        var w = bitmap.Width;
        var h = bitmap.Height;
        var unit = (float)Math.Max(w, h);
        var size = flare.Size / 100f;
        var power = flare.Intensity / 100f;
        var color = LightColor(flare);
        var source = new SKPoint((float)flare.X * w, (float)flare.Y * h);
        var target = flare.UseAxis ? new SKPoint((float)flare.AxisX * w, (float)flare.AxisY * h) : new SKPoint(w / 2f, h / 2f);

        using var layer = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(layer))
        {
            canvas.Clear(SKColors.Transparent);
            if (flare.Glow > 0)
            {
                Glow(canvas, source, unit * 0.22f * size, color, power * flare.Glow / 100f);
            }

            Core(canvas, source, unit * 0.035f * size * flare.CoreSize / 100f, power);
            if (flare.Ring > 0)
            {
                Ring(canvas, source, unit * 0.32f * size * flare.RingRadius / 100f, flare, color, power * flare.Ring / 100f);
            }

            if (flare.Rays > 0)
            {
                Rays(canvas, source, unit * 0.28f * size, flare, color, power * flare.Rays / 100f);
            }

            if (flare.Streak > 0)
            {
                Streak(canvas, source, unit, size, flare, color, power * flare.Streak / 100f);
            }

            if (flare.Ghosts > 0 && flare.GhostIntensity > 0)
            {
                Ghosts(canvas, source, target, unit * size, flare, color, power * flare.GhostIntensity / 100f);
            }

            // Light behind the subject: the subject mask cuts the flare out.
            if (flare.BehindSubject && subject is not null && subject.Width == w && subject.Height == h)
            {
                using var cut = new SKPaint { BlendMode = SKBlendMode.DstOut };
                canvas.DrawBitmap(subject, 0, 0, cut);
            }
        }

        if (token.IsCancellationRequested)
        {
            return;
        }

        using (var target2 = new SKCanvas(bitmap))
        using (var screen = new SKPaint { BlendMode = SKBlendMode.Screen })
        {
            target2.DrawBitmap(layer, 0, 0, screen);
        }

        if (flare.Rain > 0 && !token.IsCancellationRequested)
        {
            Rain(bitmap, flare, source, unit, size);
        }

        if (flare.Dirt > 0 && !token.IsCancellationRequested)
        {
            using var dirt = LitDirt(layer, flare, color, unit);
            using var canvas = new SKCanvas(bitmap);
            using var screen = new SKPaint { BlendMode = SKBlendMode.Screen };
            canvas.DrawBitmap(dirt, 0, 0, screen);
        }
    }

    // ------------------------------------------------------------------------------------------------ colours

    /// <summary>Warm (orange) … neutral … cool (blue) light colour.</summary>
    public static SKColor Tint(int warmth)
    {
        var t = Math.Clamp(warmth / 100f, -1f, 1f);
        return t >= 0
            ? new SKColor(255, (byte)(255 - 70 * t), (byte)(255 - 150 * t))
            : new SKColor((byte)(255 + 120 * t), (byte)(255 + 45 * t), 255);
    }

    /// <summary>Colour temperature mixed with the tint hue.</summary>
    public static SKColor LightColor(LensFlare f)
    {
        var baseColor = Tint(f.Warmth);
        if (f.TintAmount <= 0)
        {
            return baseColor;
        }

        var hue = SKColor.FromHsv(f.TintHue % 360, 75, 100);
        var t = f.TintAmount / 100f;
        return new SKColor(
            (byte)(baseColor.Red + (hue.Red - baseColor.Red) * t),
            (byte)(baseColor.Green + (hue.Green - baseColor.Green) * t),
            (byte)(baseColor.Blue + (hue.Blue - baseColor.Blue) * t));
    }

    private static SKColor A(SKColor c, float a) => c.WithAlpha((byte)Math.Clamp(a * 255, 0, 255));

    private static SKMaskFilter? Soft(float sigma) => sigma >= 0.3f ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma) : null;

    // ------------------------------------------------------------------------------------------------ light

    private static void Glow(SKCanvas canvas, SKPoint at, float radius, SKColor tint, float power)
    {
        using var shader = SKShader.CreateRadialGradient(at, Math.Max(1, radius),
            [A(tint, 0.85f * power), A(tint, 0.3f * power), A(tint, 0)], [0f, 0.35f, 1f], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader, IsAntialias = true, BlendMode = SKBlendMode.Plus };
        canvas.DrawCircle(at, radius, paint);
    }

    private static void Core(SKCanvas canvas, SKPoint at, float radius, float power)
    {
        using var shader = SKShader.CreateRadialGradient(at, Math.Max(1, radius),
            [A(SKColors.White, power), A(SKColors.White, 0.6f * power), A(SKColors.White, 0)], [0f, 0.4f, 1f], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader, IsAntialias = true, BlendMode = SKBlendMode.Plus };
        canvas.DrawCircle(at, radius, paint);
    }

    /// <summary>Iris ring around the light: a soft circle, optionally split into rainbow colours.</summary>
    private static void Ring(SKCanvas canvas, SKPoint at, float radius, LensFlare f, SKColor tint, float power)
    {
        var width = Math.Max(1, radius * f.RingWidth / 100f * 0.5f);
        var blur = width * (0.2f + 1.6f * f.RingBlur / 100f);
        var rainbow = f.RingRainbow / 100f;
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, BlendMode = SKBlendMode.Plus, MaskFilter = Soft(blur) };
        if (rainbow < 1)
        {
            paint.StrokeWidth = width;
            paint.Color = A(tint, 0.35f * power * (1 - rainbow));
            canvas.DrawCircle(at, radius, paint);
        }

        if (rainbow > 0)
        {
            paint.StrokeWidth = width * 0.45f;
            var colors = new[] { new SKColor(120, 140, 255), new SKColor(120, 255, 160), new SKColor(255, 140, 90) };
            for (var i = 0; i < 3; i++)
            {
                paint.Color = A(colors[i], 0.3f * power * rainbow);
                canvas.DrawCircle(at, radius + (i - 1) * width * 0.4f, paint);
            }
        }
    }

    // ------------------------------------------------------------------------------------------------ rays

    private static void Rays(SKCanvas canvas, SKPoint at, float length, LensFlare f, SKColor tint, float power)
    {
        var rnd = new Random(f.Seed);
        var count = Math.Clamp(f.RayCount, 2, 64);
        length *= f.RayLength / 100f;
        var thick = f.RayThickness / 100f;
        var random = f.RayRandom / 100f;
        using var paint = new SKPaint { IsAntialias = true, BlendMode = SKBlendMode.Plus };
        for (var i = 0; i < count; i++)
        {
            var jitter = f.RayStyle == RayStyle.Star ? 0 : (float)(rnd.NextDouble() - 0.5) * 8 * random;
            var angle = ((float)f.Rotation + i * 360f / count + jitter) * MathF.PI / 180;
            var len = length * (1 - random * 0.55f * (float)rnd.NextDouble());
            switch (f.RayStyle)
            {
                case RayStyle.Needles:
                    Arm(canvas, paint, at, angle, len, length * 0.004f * thick, A(tint, 0.8f * power), f.RayBlur);
                    break;
                case RayStyle.Star:
                    // Cross-screen filter: equal arms with a white core and a faint rainbow seam (diffraction).
                    Arm(canvas, paint, at, angle, len, length * 0.012f * thick, A(SKColor.FromHsv(i * 360f / count, 45, 100), 0.35f * power), f.RayBlur + 20);
                    Arm(canvas, paint, at, angle, len, length * 0.005f * thick, A(SKColors.White, 0.95f * power), f.RayBlur);
                    if (count <= 8)
                    {
                        // Short diagonals between the arms (the glint of a spark).
                        var half = angle + MathF.PI / count;
                        Arm(canvas, paint, at, half, len * 0.32f, length * 0.004f * thick, A(tint, 0.45f * power), f.RayBlur);
                    }

                    break;
                default:
                    Arm(canvas, paint, at, angle, len, length * 0.012f * thick * (0.6f + (float)rnd.NextDouble()), A(tint, 0.7f * power), f.RayBlur);
                    break;
            }
        }
    }

    /// <summary>One ray: a thin wedge from the light, fading towards its tip, softened by the blur.</summary>
    private static void Arm(SKCanvas canvas, SKPaint paint, SKPoint at, float angle, float len, float width, SKColor color, int blur)
    {
        var dir = new SKPoint(MathF.Cos(angle), MathF.Sin(angle));
        var normal = new SKPoint(-dir.Y, dir.X);
        var tip = new SKPoint(at.X + dir.X * len, at.Y + dir.Y * len);
        using var path = new SKPath();
        path.MoveTo(at.X + normal.X * width, at.Y + normal.Y * width);
        path.LineTo(tip);
        path.LineTo(at.X - normal.X * width, at.Y - normal.Y * width);
        path.Close();
        using var shader = SKShader.CreateLinearGradient(at, tip, [color, color.WithAlpha((byte)(color.Alpha / 4)), color.WithAlpha(0)], [0f, 0.45f, 1f], SKShaderTileMode.Clamp);
        paint.Shader = shader;
        paint.MaskFilter = Soft(width * blur / 100f * 4);
        canvas.DrawPath(path, paint);
        paint.Shader = null;
        paint.MaskFilter = null;
    }

    // ------------------------------------------------------------------------------------------------ streak

    private static void Streak(SKCanvas canvas, SKPoint at, float unit, float size, LensFlare f, SKColor tint, float power)
    {
        var color = f.StreakColor switch
        {
            StreakColor.Blue => new SKColor(110, 165, 255),
            StreakColor.Warm => new SKColor(255, 170, 90),
            _ => tint
        };
        var length = unit * 0.45f * size * f.StreakLength / 100f;
        var thick = Math.Max(1, unit * 0.008f * size * f.StreakThickness / 100f);
        canvas.Save();
        canvas.Translate(at.X, at.Y);
        canvas.RotateDegrees((float)f.StreakAngle);
        var lines = f.StreakStyle switch
        {
            StreakStyle.Double => new[] { (-1.6f, 1f, 1f), (1.6f, 1f, 1f) },
            StreakStyle.Lines => new[] { (0f, 1f, 1f), (-3f, 0.7f, 0.45f), (3f, 0.75f, 0.45f), (-6.5f, 0.45f, 0.25f), (6f, 0.5f, 0.25f) },
            _ => new[] { (0f, 1f, 1f) }
        };
        using var paint = new SKPaint { IsAntialias = true, BlendMode = SKBlendMode.Plus };
        // A wider blur spreads the line; brighter to keep it visible.
        var boost = 1 + 1.5f * f.StreakBlur / 100f;
        foreach (var (offset, len, alpha0) in lines)
        {
            var alpha = alpha0 * boost;
            var l = length * len;
            using var shader = SKShader.CreateLinearGradient(new SKPoint(-l, 0), new SKPoint(l, 0),
                [A(color, 0), A(color, 0.35f * power * alpha), A(SKColors.White, 0.9f * power * alpha), A(color, 0.35f * power * alpha), A(color, 0)],
                [0f, 0.3f, 0.5f, 0.7f, 1f], SKShaderTileMode.Clamp);
            paint.Shader = shader;
            paint.MaskFilter = Soft(thick * (0.3f + 3f * f.StreakBlur / 100f));
            canvas.DrawRect(new SKRect(-l, offset * thick - thick / 2, l, offset * thick + thick / 2), paint);
        }

        canvas.Restore();
    }

    // ------------------------------------------------------------------------------------------------ reflections

    private static readonly SKColor[] GhostColors =
    [
        new(120, 255, 170), new(190, 120, 255), new(255, 170, 90), new(110, 170, 255), new(255, 120, 160), new(240, 240, 140)
    ];

    /// <summary>Reflections on the line from the light through the axis point (image centre) and beyond.</summary>
    private static void Ghosts(SKCanvas canvas, SKPoint source, SKPoint target, float unit, LensFlare f, SKColor tint, float power)
    {
        var rnd = new Random(f.Seed * 7 + 3);
        var axis = target - source;
        var axisAngle = MathF.Atan2(axis.Y, axis.X) * 180 / MathF.PI;
        var count = Math.Clamp(f.Ghosts, 0, 16);
        var min = Math.Min(f.GhostSizeMin, f.GhostSizeMax) / 100f;
        var max = Math.Max(f.GhostSizeMin, f.GhostSizeMax) / 100f;
        var spread = f.GhostSpread / 100f;
        for (var i = 0; i < count; i++)
        {
            var t = 0.35f + i * (1.7f * spread / Math.Max(1, count)) + (float)(rnd.NextDouble() - 0.5) * 0.15f;
            var at = new SKPoint(source.X + axis.X * t, source.Y + axis.Y * t);
            var radius = Math.Max(1, unit * 0.1f * (min + (max - min) * (float)rnd.NextDouble()));
            var color = f.GhostColor switch
            {
                GhostColor.Mono => SKColors.White,
                GhostColor.Tinted => tint,
                _ => GhostColors[(i + rnd.Next(GhostColors.Length)) % GhostColors.Length]
            };
            var alpha = power * (0.25f + (float)rnd.NextDouble() * 0.25f);
            var shape = f.GhostShape == GhostShape.Mixed ? (GhostShape)(1 + i % 5) : f.GhostShape;
            canvas.Save();
            canvas.Translate(at.X, at.Y);
            canvas.RotateDegrees(axisAngle);
            if (shape == GhostShape.Oval)
            {
                canvas.Scale(1, Math.Clamp(f.GhostAspect / 100f, 0.2f, 1f));
            }

            using var path = ShapePath(shape, radius);
            var blur = radius * f.GhostBlur / 100f * 0.5f;
            var fill = shape == GhostShape.Ring ? GhostFill.Hollow : f.GhostFill;
            using var paint = new SKPaint { IsAntialias = true, BlendMode = SKBlendMode.Plus, MaskFilter = Soft(blur) };
            if (fill != GhostFill.Hollow)
            {
                // Brighter towards the edge, like a real reflection.
                paint.Shader = SKShader.CreateRadialGradient(SKPoint.Empty, radius,
                    [A(color, alpha * (fill == GhostFill.Edge ? 0.12f : 0.45f)), A(color, alpha * (fill == GhostFill.Edge ? 0.25f : 0.9f)), A(color, 0)],
                    [0f, 0.85f, 1f], SKShaderTileMode.Clamp);
                canvas.DrawPath(path, paint);
                paint.Shader = null;
            }

            if (fill != GhostFill.Filled)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = Math.Max(1, radius * 0.08f);
                paint.Color = A(color, alpha * 1.1f);
                canvas.DrawPath(path, paint);
            }

            if (f.GhostFringe > 0)
            {
                // Colour fringe: red just outside, blue just inside the edge.
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = Math.Max(1, radius * 0.05f);
                paint.Shader = null;
                using var outer = ShapePath(shape, radius * 1.04f);
                using var inner = ShapePath(shape, radius * 0.95f);
                paint.Color = A(new SKColor(255, 90, 70), alpha * f.GhostFringe / 100f * 0.7f);
                canvas.DrawPath(outer, paint);
                paint.Color = A(new SKColor(80, 140, 255), alpha * f.GhostFringe / 100f * 0.7f);
                canvas.DrawPath(inner, paint);
            }

            canvas.Restore();
        }
    }

    private static SKPath ShapePath(GhostShape shape, float r)
    {
        var path = new SKPath();
        var corners = shape switch
        {
            GhostShape.Hexagon => 6,
            GhostShape.Octagon => 8,
            _ => 0
        };
        if (corners == 0)
        {
            path.AddCircle(0, 0, r);
            return path;
        }

        for (var k = 0; k < corners; k++)
        {
            var a = (k * 360f / corners + 180f / corners) * MathF.PI / 180;
            var p = new SKPoint(MathF.Cos(a) * r, MathF.Sin(a) * r);
            if (k == 0)
            {
                path.MoveTo(p);
            }
            else
            {
                path.LineTo(p);
            }
        }

        path.Close();
        return path;
    }

    // ------------------------------------------------------------------------------------------------ rain drops

    private readonly record struct Drop(float X, float Y, float R, bool Trace, float TraceLength);

    /// <summary>Drops of the pattern (fractions of the picture), stable for a seed.</summary>
    private static List<Drop> Drops(LensFlare f, int w, int h, float unit, float size)
    {
        var rnd = new Random(f.Seed * 13 + 5);
        var count = (int)(8 + 90 * f.Rain / 100f);
        var list = new List<Drop>(count);
        for (var i = 0; i < count; i++)
        {
            var variation = 1 + (float)(rnd.NextDouble() * 2 - 1) * f.RainVariation / 100f * 0.8f;
            var r = Math.Max(1.5f, unit * 0.012f * f.RainSize / 100f * variation * MathF.Sqrt(size));
            var trace = rnd.NextDouble() < f.RainStreaks / 100f * 0.6;
            list.Add(new Drop((float)rnd.NextDouble() * w, (float)rnd.NextDouble() * h, r, trace, r * (3 + (float)rnd.NextDouble() * 6)));
        }

        return list;
    }

    /// <summary>Rain on the lens: each drop is a small lens that shows the picture flipped, with a dark rim and a highlight.</summary>
    private static unsafe void Rain(SKBitmap bitmap, LensFlare f, SKPoint source, float unit, float size)
    {
        var w = bitmap.Width;
        var h = bitmap.Height;
        var drops = Drops(f, w, h, unit, size);
        using var layer = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        layer.Erase(SKColors.Transparent);
        var src = (byte*)bitmap.GetPixels();
        var dst = (byte*)layer.GetPixels();
        var rowBytes = bitmap.RowBytes;
        var refr = f.RainRefraction / 100f;
        var highlight = f.RainHighlight / 100f;
        var lightRadius = unit * 0.35f * size;
        var opacity = 0.7f + 0.3f * f.Rain / 100f;

        // Traces first (thin, darker streaks below drops).
        using (var canvas = new SKCanvas(layer))
        using (var paint = new SKPaint { IsAntialias = true })
        {
            foreach (var d in drops.Where(d => d.Trace))
            {
                using var shader = SKShader.CreateLinearGradient(new SKPoint(d.X, d.Y), new SKPoint(d.X, d.Y + d.TraceLength),
                    [new SKColor(255, 255, 255, 60), new SKColor(255, 255, 255, 0)], SKShaderTileMode.Clamp);
                paint.Shader = shader;
                canvas.DrawRoundRect(new SKRect(d.X - d.R * 0.25f, d.Y, d.X + d.R * 0.25f, d.Y + d.TraceLength), d.R * 0.25f, d.R * 0.25f, paint);
            }
        }

        Parallel.ForEach(drops, d =>
        {
            var x0 = Math.Max(0, (int)(d.X - d.R));
            var x1 = Math.Min(w - 1, (int)(d.X + d.R));
            var y0 = Math.Max(0, (int)(d.Y - d.R));
            var y1 = Math.Min(h - 1, (int)(d.Y + d.R));
            var light = 1f;
            if (f.RainLightOnly)
            {
                var ddx = d.X - source.X;
                var ddy = d.Y - source.Y;
                light = MathF.Exp(-(ddx * ddx + ddy * ddy) / (2 * lightRadius * lightRadius));
            }

            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var dx = x - d.X;
                    var dy = y - d.Y;
                    var dist = MathF.Sqrt(dx * dx + dy * dy) / d.R;
                    if (dist >= 1)
                    {
                        continue;
                    }

                    // Flipped, shrunk picture inside the drop.
                    var k = 1 - 1.6f * refr;
                    var sx = Math.Clamp((int)(d.X + dx * k), 0, w - 1);
                    var sy = Math.Clamp((int)(d.Y + dy * k - d.R * 0.3f * refr), 0, h - 1);
                    var s = src + (long)sy * rowBytes + sx * 4;
                    var shade = 1 - 0.5f * SmoothStep(0.7f, 1f, dist);
                    var hx = dx / d.R + 0.35f;
                    var hy = dy / d.R + 0.4f;
                    var spot = highlight * MathF.Max(0, 1 - MathF.Sqrt(hx * hx + hy * hy) / 0.32f);
                    // Thin bright rim (light caught by the water edge).
                    spot += 0.35f * highlight * SmoothStep(0.78f, 0.92f, dist) * (1 - SmoothStep(0.92f, 1f, dist));
                    var a = (1 - SmoothStep(0.85f, 1f, dist)) * opacity * (0.15f + 0.85f * light);
                    var p = dst + (long)y * rowBytes + x * 4;
                    for (var c = 0; c < 3; c++)
                    {
                        var v = Math.Min(255f, s[c] * shade + 255 * spot);
                        p[c] = (byte)(v * a);
                    }

                    p[3] = (byte)(255 * a);
                }
            }
        });

        using var target = new SKCanvas(bitmap);
        using var blur = new SKPaint { ImageFilter = f.RainBlur > 0 ? SKImageFilter.CreateBlur(unit * 0.004f * f.RainBlur / 100f * 4, unit * 0.004f * f.RainBlur / 100f * 4) : null };
        target.DrawBitmap(layer, 0, 0, blur);
    }

    private static float SmoothStep(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    // ------------------------------------------------------------------------------------------------ lens dirt

    /// <summary>Lens dirt: the flare light spread wide, kept only inside the dirt pattern.</summary>
    private static SKBitmap LitDirt(SKBitmap layer, LensFlare f, SKColor tint, float unit)
    {
        var w = layer.Width;
        var h = layer.Height;
        var result = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        using (var blur = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(unit * 0.12f, unit * 0.12f) })
        {
            canvas.DrawBitmap(layer, 0, 0, blur);
            canvas.DrawBitmap(layer, 0, 0, blur);
        }

        if (!f.DirtLightOnly)
        {
            // Faintly lit everywhere (dirt seen against a bright sky).
            canvas.DrawColor(A(tint, 0.18f), SKBlendMode.Plus);
        }

        var mask = DirtPattern(w, h, f);
        using var dstIn = new SKPaint { BlendMode = SKBlendMode.DstIn, FilterQuality = SKFilterQuality.Medium };
        canvas.DrawBitmap(mask, new SKRect(0, 0, w, h), dstIn);
        return result;
    }

    private static readonly object CacheLock = new();
    private static readonly List<(string Key, SKBitmap Pattern)> Cache = [];

    /// <summary>Alpha pattern of the dirt (cached; generated at most 1024 px wide, scaled up when drawn).</summary>
    public static SKBitmap DirtPattern(int w, int h, LensFlare f)
    {
        var scale = Math.Min(1f, 1024f / Math.Max(w, h));
        var pw = Math.Max(8, (int)(w * scale));
        var ph = Math.Max(8, (int)(h * scale));
        var key = $"{pw}x{ph}|{f.Seed}|{f.DirtKind}|{f.DirtScale}|{f.DirtDensity}|{f.DirtGrunge}|{f.DirtBlur}|{f.Dirt}";
        lock (CacheLock)
        {
            var hit = Cache.FindIndex(c => c.Key == key);
            if (hit >= 0)
            {
                return Cache[hit].Pattern;
            }
        }

        var pattern = BuildDirt(pw, ph, f);
        lock (CacheLock)
        {
            Cache.Add((key, pattern));
            if (Cache.Count > 6)
            {
                Cache.RemoveAt(0); // not disposed: a running render may still draw it (the GC frees it)
            }
        }

        return pattern;
    }

    private static unsafe SKBitmap BuildDirt(int w, int h, LensFlare f)
    {
        var rnd = new Random(f.Seed * 31 + 1);
        var unit = (float)Math.Max(w, h);
        var a = Math.Clamp(f.Dirt / 100f, 0, 1);
        var scale = f.DirtScale / 100f;
        var density = f.DirtDensity / 100f;
        var raw = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(raw))
        using (var paint = new SKPaint { IsAntialias = true, Color = SKColors.White })
        {
            canvas.Clear(SKColors.Transparent);
            switch (f.DirtKind)
            {
                case DirtKind.Dust:
                    for (var i = 0; i < (int)(70 * density); i++)
                    {
                        var at = new SKPoint((float)rnd.NextDouble() * w, (float)rnd.NextDouble() * h);
                        var r = unit * scale * (0.004f + (float)rnd.NextDouble() * 0.016f);
                        paint.Shader = SKShader.CreateRadialGradient(at, r,
                            [SKColors.White.WithAlpha((byte)(110 * a)), SKColors.White.WithAlpha((byte)(235 * a)), SKColors.Transparent], [0f, 0.85f, 1f],
                            SKShaderTileMode.Clamp);
                        canvas.DrawCircle(at, r, paint);
                    }

                    paint.Shader = null;
                    break;
                case DirtKind.Fingerprint:
                    for (var i = 0; i < (int)Math.Max(1, 3 * density); i++)
                    {
                        var at = new SKPoint((float)rnd.NextDouble() * w, (float)rnd.NextDouble() * h);
                        var r = unit * scale * (0.05f + (float)rnd.NextDouble() * 0.05f);
                        paint.Style = SKPaintStyle.Stroke;
                        paint.StrokeWidth = Math.Max(1, r * 0.03f);
                        paint.Color = SKColors.White.WithAlpha((byte)(170 * a));
                        canvas.Save();
                        canvas.RotateDegrees((float)rnd.NextDouble() * 180, at.X, at.Y);
                        for (var ring = 1; ring <= 14; ring++)
                        {
                            var rr = r * ring / 14f;
                            canvas.DrawOval(at, new SKSize(rr, rr * 1.35f), paint);
                        }

                        canvas.Restore();
                    }

                    paint.Style = SKPaintStyle.Fill;
                    break;
                case DirtKind.Scratches:
                    paint.Style = SKPaintStyle.Stroke;
                    for (var i = 0; i < (int)(14 * density); i++)
                    {
                        var start = new SKPoint((float)rnd.NextDouble() * w, (float)rnd.NextDouble() * h);
                        var len = unit * scale * (0.08f + (float)rnd.NextDouble() * 0.25f);
                        var ang = (float)rnd.NextDouble() * MathF.PI;
                        var end = new SKPoint(start.X + MathF.Cos(ang) * len, start.Y + MathF.Sin(ang) * len);
                        var mid = new SKPoint((start.X + end.X) / 2 + (float)(rnd.NextDouble() - 0.5) * len * 0.2f, (start.Y + end.Y) / 2 + (float)(rnd.NextDouble() - 0.5) * len * 0.2f);
                        using var path = new SKPath();
                        path.MoveTo(start);
                        path.QuadTo(mid, end);
                        paint.StrokeWidth = Math.Max(0.7f, unit * 0.0012f * (0.5f + (float)rnd.NextDouble()));
                        paint.Color = SKColors.White.WithAlpha((byte)(220 * a));
                        canvas.DrawPath(path, paint);
                    }

                    paint.Style = SKPaintStyle.Fill;
                    break;
                default:
                    for (var i = 0; i < (int)(9 * density + 1); i++)
                    {
                        var at = new SKPoint((float)rnd.NextDouble() * w, (float)rnd.NextDouble() * h);
                        var rx = unit * scale * (0.06f + (float)rnd.NextDouble() * 0.12f);
                        var ry = rx * (0.3f + (float)rnd.NextDouble() * 0.6f);
                        paint.Color = SKColors.White.WithAlpha((byte)(255 * a * (0.3f + (float)rnd.NextDouble() * 0.4f)));
                        paint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, rx * 0.25f);
                        canvas.Save();
                        canvas.RotateDegrees((float)rnd.NextDouble() * 180, at.X, at.Y);
                        canvas.DrawOval(at, new SKSize(rx, ry), paint);
                        canvas.Restore();
                    }

                    paint.MaskFilter = null;
                    break;
            }

            // Fine specks for every kind.
            for (var i = 0; i < (int)(120 * density); i++)
            {
                var at = new SKPoint((float)rnd.NextDouble() * w, (float)rnd.NextDouble() * h);
                paint.Color = SKColors.White.WithAlpha((byte)(255 * a * (float)rnd.NextDouble()));
                canvas.DrawCircle(at, Math.Max(0.5f, unit * 0.0012f * (0.5f + (float)rnd.NextDouble())), paint);
            }
        }

        // Grunge: noise warps the shapes (frayed edges) and eats parts of them (irregular).
        var grunge = f.DirtGrunge / 100f;
        SKBitmap shaped;
        if (grunge > 0)
        {
            shaped = new SKBitmap(raw.Info);
            var noise = new Noise(f.Seed);
            var src = (byte*)raw.GetPixels();
            var dst = (byte*)shaped.GetPixels();
            var rowBytes = raw.RowBytes;
            var amp = unit * 0.012f * grunge;
            var freq = 24f / unit;
            Parallel.For(0, h, y =>
            {
                for (var x = 0; x < w; x++)
                {
                    var nx = noise.Fbm(x * freq, y * freq) - 0.5f;
                    var ny = noise.Fbm(x * freq + 31.7f, y * freq + 11.3f) - 0.5f;
                    var sx = Math.Clamp((int)(x + nx * 2 * amp), 0, w - 1);
                    var sy = Math.Clamp((int)(y + ny * 2 * amp), 0, h - 1);
                    var keep = Math.Clamp(1 - grunge + grunge * 1.6f * noise.Fbm(x * freq * 3, y * freq * 3), 0, 1);
                    var s = src + (long)sy * rowBytes + sx * 4;
                    var d = dst + (long)y * rowBytes + x * 4;
                    for (var c = 0; c < 4; c++)
                    {
                        d[c] = (byte)(s[c] * keep);
                    }
                }
            });
            raw.Dispose();
        }
        else
        {
            shaped = raw;
        }

        if (f.DirtBlur <= 0)
        {
            return shaped;
        }

        var blurred = new SKBitmap(shaped.Info);
        using (var canvas = new SKCanvas(blurred))
        using (var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(unit * 0.006f * f.DirtBlur / 100f * 3, unit * 0.006f * f.DirtBlur / 100f * 3) })
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(shaped, 0, 0, paint);
        }

        shaped.Dispose();
        return blurred;
    }
}

/// <summary>Where a light source fits: the brightest area of a (small) picture.</summary>
public static class FlareSpot
{
    /// <summary>Centre of the brightest 5 × 5 area as fractions of the picture.</summary>
    public static (double X, double Y) Brightest(SKBitmap bitmap)
    {
        var w = bitmap.Width;
        var h = bitmap.Height;
        var lum = new float[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var c = bitmap.GetPixel(x, y);
                lum[y * w + x] = 0.2126f * c.Red + 0.7152f * c.Green + 0.0722f * c.Blue;
            }
        }

        var best = float.MinValue;
        var (bx, by) = (w / 2, h / 2);
        for (var y = 2; y < h - 2; y++)
        {
            for (var x = 2; x < w - 2; x++)
            {
                float sum = 0;
                for (var dy = -2; dy <= 2; dy++)
                {
                    for (var dx = -2; dx <= 2; dx++)
                    {
                        sum += lum[(y + dy) * w + x + dx];
                    }
                }

                if (sum > best)
                {
                    best = sum;
                    (bx, by) = (x, y);
                }
            }
        }

        return ((bx + 0.5) / w, (by + 0.5) / h);
    }
}
