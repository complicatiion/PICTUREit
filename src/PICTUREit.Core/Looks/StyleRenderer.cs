using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Looks;

/// <summary>
/// Renders extended looks on the cropped, colour-graded image. All radii are relative to the longer side, so the reduced
/// preview and the full-size export look alike. Bitmaps are premultiplied BGRA (opaque photos: plain values).
/// </summary>
public static class StyleRenderer
{
    /// <param name="mask">Subject mask in the geometry of <paramref name="image"/> (red channel), for <see cref="LookStyle.OnlySubject"/>.</param>
    /// <returns>The image (changed in place) or a new bitmap; the caller disposes the old one when they differ.</returns>
    public static SKBitmap Apply(SKBitmap image, LookStyle style, SKBitmap? mask = null)
    {
        if (style.IsNeutral || image.Width < 2 || image.Height < 2)
        {
            return image;
        }

        var k = Math.Clamp(style.Strength, 0, 100) / 100f;
        var longer = Math.Max(image.Width, image.Height);
        var useMask = (style.OnlySubject || StyleLibrary.NeedsMask(style.Kind)) && mask is not null ? mask : null;
        switch (style.Kind)
        {
            case StyleKind.TwoTone:
                TwoTone(image, style, k);
                break;
            case StyleKind.Duotone:
                Duotone(image, style, k);
                break;
            case StyleKind.ColorSplash:
                HueWork(image, style, k, useMask, splash: true);
                break;
            case StyleKind.PaintShift:
                HueWork(image, style, k, useMask, splash: false);
                break;
            case StyleKind.Halation:
                Glow(image, Bright(image, 0.4f + style.ParamA / 100f * 0.55f, Hue(style.HueA, 1f, 0.55f)),
                    0.004f + style.ParamB / 100f * 0.03f, longer, k * 0.9f, horizontalOnly: false);
                break;
            case StyleKind.Neon:
                Neon(image, style, k, longer);
                break;
            case StyleKind.Orton:
                Orton(image, style, k, longer);
                break;
            case StyleKind.Anamorphic:
                Glow(image, Bright(image, 0.5f + style.ParamA / 100f * 0.45f, Hue(style.HueA, 0.9f, 0.6f)),
                    0.02f + style.ParamB / 100f * 0.18f, longer, k, horizontalOnly: true);
                break;
            case StyleKind.Vhs:
                return Vhs(image, style, k, longer);
            case StyleKind.LightLeak:
                LightLeak(image, style, k);
                break;
            case StyleKind.Halftone:
                Halftone(image, style, k, longer);
                break;
            case StyleKind.Showroom:
                Showroom(image, style, k, longer);
                break;
            case StyleKind.NightStreet:
                TwoTone(image, style with { ParamB = 8 }, k);
                Glow(image, Bright(image, 0.62f, Hue(style.HueB, 0.9f, 0.6f)), 0.004f + style.ParamB / 100f * 0.02f, longer, k, horizontalOnly: false);
                break;
            case StyleKind.TrackDay:
                TrackDay(image, style, k);
                break;
            case StyleKind.GoldenHourCar:
                GoldenHour(image, style, k);
                break;
            case StyleKind.WetAsphalt:
                WetAsphalt(image, style, k);
                break;
            case StyleKind.ChromeBoost:
                ChromeBoost(image, style, k, longer);
                break;
            case StyleKind.Underglow when useMask is not null:
                Underglow(image, style, k, longer, useMask);
                break;
            case StyleKind.NeonEdge:
                NeonEdge(image, style, k, longer);
                break;
            case StyleKind.Leak:
                Leak(image, style, k);
                break;
            case StyleKind.Gradient:
                GradientOverlay(image, style, k);
                break;
            case StyleKind.ZoomBlur:
            case StyleKind.Burst:
            case StyleKind.Tunnel:
            case StyleKind.SpeedBlur:
            case StyleKind.MotionStreak:
            case StyleKind.FocusBlur:
                Motion(image, style, k, longer);
                break;
            case StyleKind.Grunge:
                Grunge(image, style, k, longer);
                break;
            case StyleKind.Dramatic:
                Dramatic(image, style, k, longer);
                break;
        }

        return image;
    }

    // ------------------------------------------------------------------------------------------------ 0.0.8 looks

    /// <summary>Mask of a placed look for a w × h image: 0 … 1 like the blur mask of the Effects tab.</summary>
    private static Func<int, int, float> PlacedMask(LookStyle s, int w, int h)
    {
        var geo = s.Geometry!;
        return (x, y) => geo.BlurMask(x, y, w, h);
    }

    /// <summary>Free light leak: blob (ellipse), strip (band) or edge (one side), centre colour A → edge colour B.</summary>
    private static void Leak(SKBitmap image, LookStyle s, float k)
    {
        var mask = PlacedMask(s, image.Width, image.Height);
        var a = Hue(s.HueA, 1f, 0.6f);
        var b = Hue(s.HueB, 1f, 0.6f);
        ForEach(image, (int x, int y, ref float r, ref float g, ref float bl) =>
        {
            var m = mask(x, y);
            // Blob: full inside the ellipse · strip: full in the band · edge: full from the line to the picture edge.
            var i = s.Shape is StyleShape.Strip or StyleShape.Edge ? 1 - m : m;
            if (i <= 0)
            {
                return;
            }

            var v = MathF.Pow(i, 1.2f) * k;
            // Colour A in the core, colour B towards the edge of the light.
            var tr = b.R + (a.R - b.R) * i;
            var tg = b.G + (a.G - b.G) * i;
            var tb = b.B + (a.B - b.B) * i;
            r = 1 - (1 - r) * (1 - tr * v);
            g = 1 - (1 - g) * (1 - tg * v);
            bl = 1 - (1 - bl) * (1 - tb * v);
        });
    }

    /// <summary>Colour gradient A → B (linear from the line, radial from the centre) mixed with a blend mode.</summary>
    private static void GradientOverlay(SKBitmap image, LookStyle s, float k)
    {
        var mask = PlacedMask(s, image.Width, image.Height);
        var a = Hue(s.HueA, 0.9f, 0.55f);
        var b = Hue(s.HueB, 0.9f, 0.55f);
        var blend = s.Blend;
        ForEach(image, (int x, int y, ref float r, ref float g, ref float bl) =>
        {
            var t = mask(x, y);
            var cr = a.R + (b.R - a.R) * t;
            var cg = a.G + (b.G - a.G) * t;
            var cb = a.B + (b.B - a.B) * t;
            r += (BlendOne(r, cr, blend) - r) * k;
            g += (BlendOne(g, cg, blend) - g) * k;
            bl += (BlendOne(bl, cb, blend) - bl) * k;
        });
    }

    internal static float BlendOne(float v, float c, StyleBlend blend) => blend switch
    {
        StyleBlend.Overlay => v < 0.5f ? 2 * v * c : 1 - 2 * (1 - v) * (1 - c),
        StyleBlend.SoftLight => c < 0.5f ? v - (1 - 2 * c) * v * (1 - v) : v + (2 * c - 1) * (MathF.Sqrt(v) - v),
        StyleBlend.Multiply => v * c,
        StyleBlend.Color => c,
        _ => 1 - (1 - v) * (1 - c)
    };

    /// <summary>Zoom, burst, tunnel, speed, streak and focus blur: placed, sharp inside the circle or band.</summary>
    private static unsafe void Motion(SKBitmap image, LookStyle s, float k, int longer)
    {
        var w = image.Width;
        var h = image.Height;
        var mask = PlacedMask(s, w, h);
        var cx = (float)s.X * w;
        var cy = (float)s.Y * h;
        switch (s.Kind)
        {
            case StyleKind.ZoomBlur:
            {
                using var zoom = MotionBlur.Zoom(image, cx, cy, k * 0.5f);
                MotionBlur.Mix(image, zoom, mask);
                break;
            }
            case StyleKind.FocusBlur:
            {
                using var blur = EffectsRenderer.Blur(image, Math.Max(0.6f, k * longer * 0.02f));
                MotionBlur.Mix(image, blur, mask);
                break;
            }
            case StyleKind.Tunnel:
            {
                using (var zoom = MotionBlur.Zoom(image, cx, cy, k * 0.4f))
                {
                    MotionBlur.Mix(image, zoom, mask);
                }

                var dark = Math.Clamp(s.ParamA, 0, 100) / 100f * 0.85f;
                ForEach(image, (int x, int y, ref float r, ref float g, ref float b) =>
                {
                    var f = 1 - dark * mask(x, y);
                    r *= f;
                    g *= f;
                    b *= f;
                });
                break;
            }
            case StyleKind.Burst:
            {
                using (var zoom = MotionBlur.Zoom(image, cx, cy, k * 0.15f))
                {
                    MotionBlur.Mix(image, zoom, mask);
                }

                using var light = MotionBlur.Highlights(image, 0.45f + Math.Clamp(s.ParamB, 0, 100) / 100f * 0.45f, 2.2f);
                using var rays = MotionBlur.Zoom(light, cx, cy, 0.25f + Math.Clamp(s.ParamA, 0, 100) / 100f * 0.55f);
                MotionBlur.Screen(image, rays, Math.Min(1, k * 1.4f));
                break;
            }
            case StyleKind.SpeedBlur:
            {
                using var speed = MotionBlur.Directional(image, k * longer * 0.15f, s.Angle);
                MotionBlur.Mix(image, speed, mask);
                break;
            }
            case StyleKind.MotionStreak:
            {
                using var light = MotionBlur.Highlights(image, 0.5f + Math.Clamp(s.ParamB, 0, 100) / 100f * 0.42f, 2.4f);
                using var streak = MotionBlur.Directional(light, (0.04f + Math.Clamp(s.ParamA, 0, 100) / 100f * 0.35f) * longer, s.Angle);
                MotionBlur.Screen(image, streak, Math.Min(1, k * 1.5f), mask);
                break;
            }
        }
    }

    /// <summary>Edges glow in a neon colour over a slightly darker picture.</summary>
    private static unsafe void NeonEdge(SKBitmap image, LookStyle s, float k, int longer)
    {
        var w = image.Width;
        var h = image.Height;
        var (tr, tg, tb) = Hue(s.HueA, 1f, 0.6f);
        var threshold = 0.04f + Math.Clamp(s.ParamA, 0, 100) / 100f * 0.3f;
        using var edges = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        var src = (byte*)image.GetPixels();
        var dst = (byte*)edges.GetPixels();
        var rowBytes = image.RowBytes;
        var eRow = edges.RowBytes;
        float L(int x, int y)
        {
            x = Math.Clamp(x, 0, w - 1);
            y = Math.Clamp(y, 0, h - 1);
            var p = src + (long)y * rowBytes + x * 4;
            return Luma(p[2], p[1], p[0]) / 255f;
        }

        Parallel.For(0, h, y =>
        {
            var d = dst + (long)y * eRow;
            for (var x = 0; x < w; x++)
            {
                var gx = L(x + 1, y - 1) + 2 * L(x + 1, y) + L(x + 1, y + 1) - L(x - 1, y - 1) - 2 * L(x - 1, y) - L(x - 1, y + 1);
                var gy = L(x - 1, y + 1) + 2 * L(x, y + 1) + L(x + 1, y + 1) - L(x - 1, y - 1) - 2 * L(x, y - 1) - L(x + 1, y - 1);
                var e = SmoothStep(threshold, threshold * 2.5f + 0.05f, MathF.Sqrt(gx * gx + gy * gy));
                d[x * 4 + 2] = (byte)(255 * Math.Min(1, e * (0.3f + tr)));
                d[x * 4 + 1] = (byte)(255 * Math.Min(1, e * (0.3f + tg)));
                d[x * 4] = (byte)(255 * Math.Min(1, e * (0.3f + tb)));
                d[x * 4 + 3] = 255;
            }
        });

        ForEach(image, (int _, int _, ref float r, ref float g, ref float b) =>
        {
            var f = 1 - 0.35f * k;
            r *= f;
            g *= f;
            b *= f;
        });
        using var glow = EffectsRenderer.Blur(edges, Math.Max(0.6f, (0.002f + Math.Clamp(s.ParamB, 0, 100) / 100f * 0.012f) * longer));
        Screen(image, glow, Math.Min(1, k * 1.6f));
        Screen(image, edges, k * 0.8f);
    }

    /// <summary>Value noise 0 … 1 on a grid of <paramref name="cell"/> pixels (smooth blotches).</summary>
    private static float Noise(float x, float y, float cell, int seed)
    {
        var gx = x / cell;
        var gy = y / cell;
        var ix = (int)MathF.Floor(gx);
        var iy = (int)MathF.Floor(gy);
        var fx = gx - ix;
        var fy = gy - iy;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        var a = Hash(ix + seed, iy);
        var b = Hash(ix + 1 + seed, iy);
        var c = Hash(ix + seed, iy + 1);
        var d = Hash(ix + 1 + seed, iy + 1);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    /// <summary>Grunge: less colour, more contrast, blotches, specks, scratches and burnt edges (all procedural).</summary>
    private static void Grunge(SKBitmap image, LookStyle s, float k, int longer)
    {
        var w = image.Width;
        var h = image.Height;
        var texture = Math.Clamp(s.ParamA, 0, 100) / 100f;
        var dust = Math.Clamp(s.ParamB, 0, 100) / 100f;
        var (tr, tg, tb) = Hue(s.HueA, 0.5f, 0.5f);
        var tint = s.HueA == 0 ? 0 : 0.18f;
        var big = longer / 7f;
        var mid = longer / 40f;
        var speck = Math.Max(1f, longer / 900f);
        ForEach(image, (int x, int y, ref float r, ref float g, ref float b) =>
        {
            var l = Luma(r, g, b);
            // less colour, harder tones, optional tint
            var sr = l + (r - l) * 0.6f;
            var sg = l + (g - l) * 0.6f;
            var sb = l + (b - l) * 0.6f;
            sr = SmoothStep(-0.05f, 1.05f, sr);
            sg = SmoothStep(-0.05f, 1.05f, sg);
            sb = SmoothStep(-0.05f, 1.05f, sb);
            sr += (l * (0.5f + tr) - sr) * tint;
            sg += (l * (0.5f + tg) - sg) * tint;
            sb += (l * (0.5f + tb) - sb) * tint;

            // blotches and fine grit
            var n = Noise(x, y, big, 11) * 0.6f + Noise(x, y, mid, 37) * 0.4f;
            var dirt = 1 - texture * 0.45f * MathF.Max(0, n - 0.35f) * 1.6f;
            // specks (dark) and scratches (light vertical lines)
            var sp = Hash((int)(x / speck), (int)(y / speck));
            var spot = sp > 1 - dust * 0.012f ? 0.35f : 1f;
            var line = Hash((int)(x / speck), 7) > 1 - dust * 0.004f && Noise(x, y, mid * 3, 91) > 0.4f ? 0.25f : 0f;
            // burnt edges
            var ex = (x / (float)w - 0.5f) * 2;
            var ey = (y / (float)h - 0.5f) * 2;
            var burn = 1 - 0.45f * texture * SmoothStep(0.55f, 1.35f, MathF.Sqrt(ex * ex + ey * ey));
            var f = dirt * spot * burn;
            sr = sr * f + line;
            sg = sg * f + line;
            sb = sb * f + line;
            r += (sr - r) * k;
            g += (sg - g) * k;
            b += (sb - b) * k;
        });
    }

    /// <summary>Strong local contrast and less colour.</summary>
    private static void Dramatic(SKBitmap image, LookStyle s, float k, int longer)
    {
        var amount = (0.4f + Math.Clamp(s.ParamA, 0, 100) / 100f * 2.2f) * k;
        Detail(image, Math.Max(1, longer * 0.02f), (_, _, _) => amount);
        var desat = Math.Clamp(s.ParamB, 0, 100) / 100f * 0.8f * k;
        ForEach(image, (int _, int _, ref float r, ref float g, ref float b) =>
        {
            var l = Luma(r, g, b);
            r = l + (r - l) * (1 - desat);
            g = l + (g - l) * (1 - desat);
            b = l + (b - l) * (1 - desat);
            // slightly darker midtones, held highlights
            var c = 1 - 0.12f * k * (1 - MathF.Abs(2 * l - 1));
            r *= c;
            g *= c;
            b *= c;
        });
    }

    // ------------------------------------------------------------------------------------------------ colour helpers

    private static float Luma(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b;

    /// <summary>Fully saturated colour of a hue (swatches in the UI).</summary>
    public static (float R, float G, float B) HueColor(int hue) => Hue(hue, 0.85f, 0.55f);

    /// <summary>HSL → RGB (0 … 1).</summary>
    internal static (float R, float G, float B) Hue(float hue, float saturation, float lightness)
    {
        var h = ((hue % 360) + 360) % 360 / 60f;
        var c = (1 - MathF.Abs(2 * lightness - 1)) * saturation;
        var x = c * (1 - MathF.Abs(h % 2 - 1));
        var (r, g, b) = h switch
        {
            < 1 => (c, x, 0f),
            < 2 => (x, c, 0f),
            < 3 => (0f, c, x),
            < 4 => (0f, x, c),
            < 5 => (x, 0f, c),
            _ => (c, 0f, x)
        };
        var m = lightness - c / 2;
        return (r + m, g + m, b + m);
    }

    private static (float H, float S, float V) ToHsv(float r, float g, float b)
    {
        var max = MathF.Max(r, MathF.Max(g, b));
        var min = MathF.Min(r, MathF.Min(g, b));
        var d = max - min;
        float h = 0;
        if (d > 1e-5f)
        {
            if (max == r)
            {
                h = 60 * (((g - b) / d) % 6);
            }
            else if (max == g)
            {
                h = 60 * ((b - r) / d + 2);
            }
            else
            {
                h = 60 * ((r - g) / d + 4);
            }
        }

        if (h < 0)
        {
            h += 360;
        }

        return (h, max <= 0 ? 0 : d / max, max);
    }

    private static (float R, float G, float B) FromHsv(float h, float s, float v)
    {
        var c = v * s;
        var hh = ((h % 360) + 360) % 360 / 60f;
        var x = c * (1 - MathF.Abs(hh % 2 - 1));
        var (r, g, b) = hh switch
        {
            < 1 => (c, x, 0f),
            < 2 => (x, c, 0f),
            < 3 => (0f, c, x),
            < 4 => (0f, x, c),
            < 5 => (x, 0f, c),
            _ => (c, 0f, x)
        };
        var m = v - c;
        return (r + m, g + m, b + m);
    }

    private static float HueDistance(float a, float b)
    {
        var d = MathF.Abs(a - b) % 360;
        return d > 180 ? 360 - d : d;
    }

    private static float SmoothStep(float e0, float e1, float x)
    {
        var t = Math.Clamp((x - e0) / Math.Max(1e-5f, e1 - e0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static byte B(float v, byte a) => (byte)Math.Clamp(v * 255 + 0.5f, 0, a);

    /// <summary>Runs <paramref name="pixel"/> on every pixel (values 0 … 1, BGRA order unpacked to r, g, b).</summary>
    private static unsafe void ForEach(SKBitmap image, PixelFunc pixel)
    {
        var p = (byte*)image.GetPixels();
        var rowBytes = image.RowBytes;
        var w = image.Width;
        Parallel.For(0, image.Height, y =>
        {
            var row = p + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var px = row + x * 4;
                var a = px[3];
                if (a == 0)
                {
                    continue;
                }

                float r = px[2] / 255f, g = px[1] / 255f, b = px[0] / 255f;
                pixel(x, y, ref r, ref g, ref b);
                px[2] = B(r, a);
                px[1] = B(g, a);
                px[0] = B(b, a);
            }
        });
    }

    private delegate void PixelFunc(int x, int y, ref float r, ref float g, ref float b);

    private static unsafe float MaskAt(SKBitmap mask, int x, int y) =>
        ((byte*)mask.GetPixels())[(long)y * mask.RowBytes + x * 4 + 2] / 255f;

    // ------------------------------------------------------------------------------------------------ looks

    /// <summary>Split toning with fade: teal shadows / pink highlights for the JDM look.</summary>
    private static void TwoTone(SKBitmap image, LookStyle s, float k)
    {
        var (sr, sg, sb) = Hue(s.HueA, 0.8f, 0.5f);
        var (hr, hg, hb) = Hue(s.HueB, 0.8f, 0.5f);
        var balance = Math.Clamp(s.ParamA, -100, 100) / 100f;
        var fade = Math.Clamp(s.ParamB, 0, 100) / 100f * 0.14f;
        ForEach(image, (int _, int _, ref float r, ref float g, ref float b) =>
        {
            var l = Luma(r, g, b);
            var ws = (1 - l) * (1 - l) * (1 - balance) * 0.45f;
            var wh = l * l * (1 + balance) * 0.45f;
            var nr = r + (sr - 0.5f) * ws + (hr - 0.5f) * wh;
            var ng = g + (sg - 0.5f) * ws + (hg - 0.5f) * wh;
            var nb = b + (sb - 0.5f) * ws + (hb - 0.5f) * wh;
            // Fade: lifted blacks, softer whites, a little more colour.
            nr = fade + nr * (1 - fade * 1.6f);
            ng = fade + ng * (1 - fade * 1.6f);
            nb = fade + nb * (1 - fade * 1.6f);
            var nl = Luma(nr, ng, nb);
            nr = nl + (nr - nl) * 1.1f;
            ng = nl + (ng - nl) * 1.1f;
            nb = nl + (nb - nl) * 1.1f;
            r += (nr - r) * k;
            g += (ng - g) * k;
            b += (nb - b) * k;
        });
    }

    private static void Duotone(SKBitmap image, LookStyle s, float k)
    {
        var (dr, dg, db) = Hue(s.HueA, 0.75f, 0.18f);
        var (lr, lg, lb) = Hue(s.HueB, 0.85f, 0.82f);
        var contrast = 1 + Math.Clamp(s.ParamA, -100, 100) / 100f;
        ForEach(image, (int _, int _, ref float r, ref float g, ref float b) =>
        {
            var l = Math.Clamp(0.5f + (Luma(r, g, b) - 0.5f) * contrast, 0, 1);
            r += (dr + (lr - dr) * l - r) * k;
            g += (dg + (lg - dg) * l - g) * k;
            b += (db + (lb - db) * l - b) * k;
        });
    }

    /// <summary>Colour splash (keep one hue, grey the rest) or paint shift (move one hue to another).</summary>
    private static void HueWork(SKBitmap image, LookStyle s, float k, SKBitmap? mask, bool splash)
    {
        var range = 5 + Math.Clamp(s.ParamA, 0, 100) * 0.85f;   // degrees either side
        var soft = 1 + Math.Clamp(s.ParamB, 0, 100) * 0.6f;
        var shift = s.HueB - s.HueA;
        ForEach(image, (int x, int y, ref float r, ref float g, ref float b) =>
        {
            var (h, sat, v) = ToHsv(r, g, b);
            // Weight of "this is the chosen hue": by hue distance, faded out for greys.
            var w = (1 - SmoothStep(range, range + soft, HueDistance(h, s.HueA))) * SmoothStep(0.08f, 0.25f, sat);
            if (mask is not null)
            {
                var m = MaskAt(mask, x, y);
                w = splash ? Math.Max(w, m) : w * m; // splash: the subject always keeps its colour
            }

            if (splash)
            {
                var l = Luma(r, g, b);
                var keep = w + (1 - w) * (1 - k);
                r = l + (r - l) * keep;
                g = l + (g - l) * keep;
                b = l + (b - l) * keep;
            }
            else if (w > 0)
            {
                var (nr, ng, nb) = FromHsv(h + shift * w * k, sat, v);
                r = nr;
                g = ng;
                b = nb;
            }
        });
    }

    /// <summary>Bright parts tinted with <paramref name="tint"/> (BGRA, black elsewhere).</summary>
    private static unsafe SKBitmap Bright(SKBitmap image, float threshold, (float R, float G, float B) tint)
    {
        var result = new SKBitmap(image.Info);
        var src = (byte*)image.GetPixels();
        var dst = (byte*)result.GetPixels();
        var w = image.Width;
        Parallel.For(0, image.Height, y =>
        {
            var s = src + (long)y * image.RowBytes;
            var d = dst + (long)y * result.RowBytes;
            for (var x = 0; x < w; x++)
            {
                var l = Luma(s[x * 4 + 2], s[x * 4 + 1], s[x * 4]) / 255f;
                var v = SmoothStep(threshold - 0.08f, threshold + 0.12f, l);
                d[x * 4 + 2] = (byte)(255 * Math.Clamp(v * (0.35f + tint.R), 0, 1));
                d[x * 4 + 1] = (byte)(255 * Math.Clamp(v * (0.35f + tint.G), 0, 1));
                d[x * 4] = (byte)(255 * Math.Clamp(v * (0.35f + tint.B), 0, 1));
                d[x * 4 + 3] = 255;
            }
        });
        return result;
    }

    /// <summary>Blurs <paramref name="light"/> (disposed here) and adds it with "screen".</summary>
    private static void Glow(SKBitmap image, SKBitmap light, float radius, int longer, float k, bool horizontalOnly)
    {
        using (light)
        {
            var sigma = Math.Max(0.6f, radius * longer);
            using var blurred = horizontalOnly ? BlurXY(light, sigma, Math.Max(0.5f, sigma * 0.015f)) : EffectsRenderer.Blur(light, sigma);
            Screen(image, blurred, horizontalOnly ? k * 1.6f : k);
        }
    }

    private static SKBitmap BlurXY(SKBitmap source, float sx, float sy)
    {
        var result = new SKBitmap(source.Info);
        using var canvas = new SKCanvas(result);
        using var filter = SKImageFilter.CreateBlur(sx, sy, SKShaderTileMode.Decal);
        using var paint = new SKPaint { ImageFilter = filter, BlendMode = SKBlendMode.Src };
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(source, 0, 0, paint);
        canvas.Flush();
        return result;
    }

    private static unsafe void Screen(SKBitmap image, SKBitmap light, float k)
    {
        var p = (byte*)image.GetPixels();
        var q = (byte*)light.GetPixels();
        var w = image.Width;
        Parallel.For(0, image.Height, y =>
        {
            var row = p + (long)y * image.RowBytes;
            var lrow = q + (long)y * light.RowBytes;
            for (var x = 0; x < w; x++)
            {
                var a = row[x * 4 + 3];
                for (var c = 0; c < 3; c++)
                {
                    var v = row[x * 4 + c] / 255f;
                    var l = lrow[x * 4 + c] / 255f * k;
                    row[x * 4 + c] = B(1 - (1 - v) * (1 - Math.Clamp(l, 0, 1)), a);
                }
            }
        });
    }

    private static void Neon(SKBitmap image, LookStyle s, float k, int longer)
    {
        ForEach(image, (int _, int _, ref float r, ref float g, ref float b) =>
        {
            var l = Luma(r, g, b);
            // Teal shadows, magenta highlights, strong saturation.
            var nr = r + 0.10f * l * l - 0.06f * (1 - l) * (1 - l);
            var ng = g - 0.04f * l * l + 0.03f * (1 - l) * (1 - l);
            var nb = b + 0.10f * l * l + 0.10f * (1 - l) * (1 - l);
            var nl = Luma(nr, ng, nb);
            nr = nl + (nr - nl) * 1.45f;
            ng = nl + (ng - nl) * 1.45f;
            nb = nl + (nb - nl) * 1.45f;
            r += (nr - r) * k;
            g += (ng - g) * k;
            b += (nb - b) * k;
        });
        var glow = Bright(image, 0.6f, (0.5f, 0.2f, 0.6f));
        Glow(image, glow, 0.004f + s.ParamB / 100f * 0.02f, longer, k * 0.8f, horizontalOnly: false);
    }

    private static unsafe void Orton(SKBitmap image, LookStyle s, float k, int longer)
    {
        var sigma = Math.Max(0.8f, (0.003f + s.ParamB / 100f * 0.02f) * longer);
        using var blurred = EffectsRenderer.Blur(image, sigma);
        var p = (byte*)image.GetPixels();
        var q = (byte*)blurred.GetPixels();
        var w = image.Width;
        Parallel.For(0, image.Height, y =>
        {
            var row = p + (long)y * image.RowBytes;
            var brow = q + (long)y * blurred.RowBytes;
            for (var x = 0; x < w; x++)
            {
                var a = row[x * 4 + 3];
                for (var c = 0; c < 3; c++)
                {
                    var v = row[x * 4 + c] / 255f;
                    var bl = brow[x * 4 + c] / 255f;
                    // Screen of the blurred copy, then multiply back for depth: luminous but not washed out.
                    var screen = 1 - (1 - v) * (1 - bl);
                    var mix = screen * (0.75f + 0.25f * bl);
                    row[x * 4 + c] = B(v + (mix - v) * k, a);
                }
            }
        });
    }

    private static unsafe SKBitmap Vhs(SKBitmap image, LookStyle s, float k, int longer)
    {
        var w = image.Width;
        var h = image.Height;
        var shift = Math.Max(1, (int)Math.Round((0.001f + s.ParamA / 100f * 0.006f) * longer * k));
        var lineGap = Math.Max(2, (int)Math.Round(longer / 360f));
        var lines = s.ParamB / 100f * 0.35f * k;
        var result = new SKBitmap(image.Info);
        var src = (byte*)image.GetPixels();
        var dst = (byte*)result.GetPixels();
        Parallel.For(0, h, y =>
        {
            var srow = src + (long)y * image.RowBytes;
            var drow = dst + (long)y * result.RowBytes;
            var dark = y % lineGap == 0 ? 1 - lines : 1f;
            for (var x = 0; x < w; x++)
            {
                var a = srow[x * 4 + 3];
                var rx = Math.Clamp(x + shift, 0, w - 1);
                var bx = Math.Clamp(x - shift, 0, w - 1);
                float r = srow[rx * 4 + 2] / 255f, g = srow[x * 4 + 1] / 255f, b = srow[bx * 4] / 255f;
                var l = Luma(r, g, b);
                var noise = (Hash(x, y) - 0.5f) * 0.06f * k;
                r = (l + (r - l) * 0.85f + noise) * dark;
                g = (l + (g - l) * 0.85f + noise) * dark;
                b = (l + (b - l) * 0.85f + noise) * dark;
                drow[x * 4 + 2] = B(r, a);
                drow[x * 4 + 1] = B(g, a);
                drow[x * 4] = B(b, a);
                drow[x * 4 + 3] = a;
            }
        });
        return result;
    }

    private static float Hash(int x, int y)
    {
        var n = (uint)(x * 374761393 + y * 668265263);
        n = (n ^ (n >> 13)) * 1274126177;
        return (n ^ (n >> 16)) / (float)uint.MaxValue;
    }

    private static void LightLeak(SKBitmap image, LookStyle s, float k)
    {
        var (tr, tg, tb) = Hue(s.HueA, 1f, 0.6f);
        var w = image.Width;
        var h = image.Height;
        // ParamA moves the leak along the left edge (0 = top, 100 = bottom); ParamB is its size.
        var cy = Math.Clamp(s.ParamA, 0, 100) / 100f * h;
        var radius = (0.2f + Math.Clamp(s.ParamB, 0, 100) / 100f * 0.8f) * Math.Max(w, h);
        ForEach(image, (int x, int y, ref float r, ref float g, ref float b) =>
        {
            var dx = x;
            var dy = y - cy;
            var d = MathF.Sqrt(dx * dx + dy * dy) / radius;
            var v = Math.Clamp(1 - d, 0, 1);
            v = MathF.Pow(v, 1.4f) * k;
            r = 1 - (1 - r) * (1 - tr * v);
            g = 1 - (1 - g) * (1 - tg * v);
            b = 1 - (1 - b) * (1 - tb * v);
        });
    }

    private static unsafe void Halftone(SKBitmap image, LookStyle s, float k, int longer)
    {
        var cell = Math.Max(3, (int)Math.Round((0.003f + s.ParamB / 100f * 0.015f) * longer));
        var w = image.Width;
        var h = image.Height;
        using var small = BitmapOps.Resize(image, Math.Max(1, w / cell), Math.Max(1, h / cell), ResampleQuality.Medium);
        var sp = (byte*)small.GetPixels();
        var sw = small.Width;
        var sh = small.Height;
        const float angle = 0.785f; // 45° raster
        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);
        ForEach(image, (int x, int y, ref float r, ref float g, ref float b) =>
        {
            // Rotated grid cell and the distance to its centre.
            var u = (x * cos + y * sin) / cell;
            var v = (-x * sin + y * cos) / cell;
            var fu = u - MathF.Floor(u) - 0.5f;
            var fv = v - MathF.Floor(v) - 0.5f;
            var sx = Math.Clamp(x / cell, 0, sw - 1);
            var sy = Math.Clamp(y / cell, 0, sh - 1);
            var px = sp + (long)sy * small.RowBytes + sx * 4;
            var l = Luma(px[2], px[1], px[0]) / 255f;
            var dotRadius = MathF.Sqrt(1 - l) * 0.62f;
            var d = MathF.Sqrt(fu * fu + fv * fv);
            var ink = 1 - SmoothStep(dotRadius - 0.06f, dotRadius + 0.06f, d);
            var paper = 0.96f;
            var t = paper * (1 - ink);
            r += (t * (0.6f + 0.4f * r) - r) * k;
            g += (t * (0.6f + 0.4f * g) - g) * k;
            b += (t * (0.6f + 0.4f * b) - b) * k;
        });
    }

    // ------------------------------------------------------------------------------------------------ automotive

    /// <summary>Local contrast: v + (v − blur(v)) · amount, weighted per pixel.</summary>
    private static unsafe void Detail(SKBitmap image, float sigma, Func<float, float, float, float> weight)
    {
        using var blurred = EffectsRenderer.Blur(image, sigma);
        var p = (byte*)image.GetPixels();
        var q = (byte*)blurred.GetPixels();
        var w = image.Width;
        Parallel.For(0, image.Height, y =>
        {
            var row = p + (long)y * image.RowBytes;
            var brow = q + (long)y * blurred.RowBytes;
            for (var x = 0; x < w; x++)
            {
                var a = row[x * 4 + 3];
                float r = row[x * 4 + 2] / 255f, g = row[x * 4 + 1] / 255f, b = row[x * 4] / 255f;
                var k = weight(r, g, b);
                if (k <= 0)
                {
                    continue;
                }

                for (var c = 0; c < 3; c++)
                {
                    var v = row[x * 4 + c] / 255f;
                    var bl = brow[x * 4 + c] / 255f;
                    row[x * 4 + c] = B(v + (v - bl) * k, a);
                }
            }
        });
    }

    private static void Showroom(SKBitmap image, LookStyle s, float k, int longer)
    {
        var (tr, tg, tb) = Hue(s.HueA, 0.6f, 0.5f);
        var cool = Math.Clamp(s.ParamA, 0, 100) / 100f * 0.12f;
        ForEach(image, (int _, int _, ref float r, ref float g, ref float b) =>
        {
            // Crisp S-curve, neutral-cool whites, slightly calmer colours.
            float S(float v) => v + (v - 0.5f) * (1 - MathF.Abs(2 * v - 1)) * 0.5f;
            var l = Luma(r, g, b);
            var hi = l * l;
            var nr = S(r) + (tr - 0.5f) * hi * cool;
            var ng = S(g) + (tg - 0.5f) * hi * cool;
            var nb = S(b) + (tb - 0.5f) * hi * cool;
            var nl = Luma(nr, ng, nb);
            nr = nl + (nr - nl) * 0.92f;
            ng = nl + (ng - nl) * 0.92f;
            nb = nl + (nb - nl) * 0.92f;
            r += (nr - r) * k;
            g += (ng - g) * k;
            b += (nb - b) * k;
        });
        var clarity = Math.Clamp(s.ParamB, 0, 100) / 100f * 0.9f * k;
        if (clarity > 0)
        {
            Detail(image, Math.Max(1, 0.01f * longer), (r, g, b) =>
            {
                var l = Luma(r, g, b);
                return clarity * (1 - MathF.Abs(2 * l - 1)); // midtones
            });
        }
    }

    private static void TrackDay(SKBitmap image, LookStyle s, float k)
    {
        var paint = Math.Clamp(s.ParamA, 0, 100) / 100f;
        var sky = Math.Clamp(s.ParamB, 0, 100) / 100f;
        ForEach(image, (int _, int _, ref float r, ref float g, ref float b) =>
        {
            var (h, sat, v) = ToHsv(r, g, b);
            // Warm paint (red … yellow) gets more saturation, blue sky less; a little more contrast.
            var warm = 1 - SmoothStep(30, 70, Math.Min(HueDistance(h, 20), 360));
            var blue = 1 - SmoothStep(25, 60, HueDistance(h, 215));
            var ns = Math.Clamp(sat * (1 + paint * 0.6f * warm - sky * 0.55f * blue), 0, 1);
            var nv = Math.Clamp(0.5f + (v - 0.5f) * 1.12f, 0, 1);
            var (nr, ng, nb) = FromHsv(h, ns, nv);
            r += (nr - r) * k;
            g += (ng - g) * k;
            b += (nb - b) * k;
        });
    }

    private static void GoldenHour(SKBitmap image, LookStyle s, float k)
    {
        var (tr, tg, tb) = Hue(s.HueA, 1f, 0.58f);
        var w = image.Width;
        var h = image.Height;
        // Light source along the top edge (ParamA = left … right), ParamB = reach.
        var cx = Math.Clamp(s.ParamA, 0, 100) / 100f * w;
        var cy = -0.1f * h;
        var reach = (0.4f + Math.Clamp(s.ParamB, 0, 100) / 100f * 1.1f) * Math.Max(w, h);
        ForEach(image, (int x, int y, ref float r, ref float g, ref float b) =>
        {
            var d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / reach;
            var light = Math.Clamp(1 - d, 0, 1);
            light = light * light * k;
            var l = Luma(r, g, b);
            // Warm grade everywhere (stronger in the highlights) plus the screen of the light.
            var warm = 0.08f * k * (0.4f + l);
            var nr = r + warm * 0.9f;
            var ng = g + warm * 0.35f;
            var nb = b - warm * 0.5f;
            r = 1 - (1 - nr) * (1 - tr * light * 0.85f);
            g = 1 - (1 - ng) * (1 - tg * light * 0.85f);
            b = 1 - (1 - nb) * (1 - tb * light * 0.85f);
        });
    }

    private static void WetAsphalt(SKBitmap image, LookStyle s, float k)
    {
        var h = image.Height;
        var top = h * (1 - (0.15f + Math.Clamp(s.ParamA, 0, 100) / 100f * 0.6f));
        var gloss = Math.Clamp(s.ParamB, 0, 100) / 100f;
        ForEach(image, (int _, int y, ref float r, ref float g, ref float b) =>
        {
            var t = SmoothStep(top - h * 0.08f, top + h * 0.08f, y) * k;
            if (t <= 0)
            {
                return;
            }

            var l = Luma(r, g, b);
            // Darker, cooler, more contrast; highlights (reflections) brighter with gloss.
            var dark = 1 - 0.35f * t;
            var spec = SmoothStep(0.55f, 0.9f, l) * gloss * 0.5f * t;
            var nr = (0.5f + (r - 0.5f) * (1 + 0.25f * t)) * dark;
            var ng = (0.5f + (g - 0.5f) * (1 + 0.25f * t)) * dark;
            var nb = (0.5f + (b - 0.5f) * (1 + 0.25f * t)) * dark + 0.03f * t;
            r = nr + spec;
            g = ng + spec;
            b = nb + spec * 1.05f;
        });
    }

    private static void ChromeBoost(SKBitmap image, LookStyle s, float k, int longer)
    {
        var threshold = 0.35f + Math.Clamp(s.ParamA, 0, 100) / 100f * 0.5f;
        var sigma = Math.Max(0.8f, (0.002f + s.ParamB / 100f * 0.012f) * longer);
        Detail(image, sigma, (r, g, b) =>
        {
            var (_, sat, v) = ToHsv(r, g, b);
            return SmoothStep(threshold - 0.1f, threshold + 0.1f, v) * (1 - SmoothStep(0.15f, 0.45f, sat)) * 2.2f * k;
        });
    }

    /// <summary>Glow under the subject: the mask, moved down and blurred, minus the subject itself, in the chosen colour.</summary>
    private static unsafe void Underglow(SKBitmap image, LookStyle s, float k, int longer, SKBitmap mask)
    {
        var w = image.Width;
        var h = image.Height;
        var (tr, tg, tb) = Hue(s.HueA, 1f, 0.55f);
        var offset = (0.004f + Math.Clamp(s.ParamB, 0, 100) / 100f * 0.03f) * longer;
        var sigma = Math.Max(1, (0.006f + Math.Clamp(s.ParamA, 0, 100) / 100f * 0.03f) * longer);
        // Only the lower edge of the subject throws light: the part of the mask moved down that lies below the
        // subject (a crescent under the car), blurred wide and flat. Blurring the whole mask would ring the subject.
        var shift = Math.Max(1, (int)Math.Round(offset));
        using var edge = new SKBitmap(mask.Info);
        var ep = (byte*)edge.GetPixels();
        var msrc = (byte*)mask.GetPixels();
        var mRow = mask.RowBytes;
        var eRow = edge.RowBytes;
        Parallel.For(0, h, y =>
        {
            var er = ep + (long)y * eRow;
            var here = msrc + (long)y * mRow;
            var above = y - shift >= 0 ? msrc + (long)(y - shift) * mRow : null;
            for (var x = 0; x < w; x++)
            {
                var v = above is null ? 0 : Math.Max(0, above[x * 4 + 2] - here[x * 4 + 2]);
                er[x * 4] = er[x * 4 + 1] = er[x * 4 + 2] = (byte)v;
                er[x * 4 + 3] = 255;
            }
        });

        using var glow = new SKBitmap(mask.Info);
        using (var canvas = new SKCanvas(glow))
        using (var filter = SKImageFilter.CreateBlur(sigma * 2.2f, sigma * 0.7f, SKShaderTileMode.Decal))
        using (var paint = new SKPaint { ImageFilter = filter })
        {
            canvas.Clear(SKColors.Black);
            canvas.DrawBitmap(edge, 0, 0, paint);
        }

        var p = (byte*)image.GetPixels();
        var gp = (byte*)glow.GetPixels();
        var mp = (byte*)mask.GetPixels();
        Parallel.For(0, h, y =>
        {
            var row = p + (long)y * image.RowBytes;
            var grow = gp + (long)y * glow.RowBytes;
            var mrow = mp + (long)y * mask.RowBytes;
            for (var x = 0; x < w; x++)
            {
                var v = Math.Min(1, grow[x * 4 + 2] / 255f * 2.2f) * (1 - mrow[x * 4 + 2] / 255f) * k * 1.3f;
                if (v <= 0.002f)
                {
                    continue;
                }

                var a = row[x * 4 + 3];
                var r = row[x * 4 + 2] / 255f;
                var g = row[x * 4 + 1] / 255f;
                var b = row[x * 4] / 255f;
                row[x * 4 + 2] = B(1 - (1 - r) * (1 - Math.Clamp(tr * v, 0, 1)), a);
                row[x * 4 + 1] = B(1 - (1 - g) * (1 - Math.Clamp(tg * v, 0, 1)), a);
                row[x * 4] = B(1 - (1 - b) * (1 - Math.Clamp(tb * v, 0, 1)), a);
            }
        });
    }
}
