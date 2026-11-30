namespace PICTUREit.Core.Editing;

/// <summary>
/// The color part of the "Adjust" tab as a pure function RGB → RGB (sRGB 0 … 1). It is baked into a 3D LUT, so the preview,
/// the export and "Export adjustments as LUT" give identical colors – and it runs the same on a GPU-less terminal server.
/// </summary>
public static class ColorPipeline
{
    public static (float R, float G, float B) Apply(Adjustments a, float r, float g, float b)
    {
        // 1. Exposure in linear light: ±2 EV.
        if (a.Exposure != 0)
        {
            var gain = MathF.Pow(2f, a.Exposure / 50f);
            r = ToSrgb(ToLinear(r) * gain);
            g = ToSrgb(ToLinear(g) * gain);
            b = ToSrgb(ToLinear(b) * gain);
        }

        // 2. Brightness: gamma-like midtone lift that keeps black and white.
        if (a.Brightness != 0)
        {
            var k = a.Brightness / 100f;
            var gamma = k > 0 ? 1f / (1f + 1.2f * k) : 1f - 1.2f * k;
            r = Pow(r, gamma);
            g = Pow(g, gamma);
            b = Pow(b, gamma);
        }

        // 3. Contrast around mid grey.
        if (a.Contrast != 0)
        {
            var k = a.Contrast / 100f;
            var factor = k > 0 ? 1f + 1.5f * k : 1f + 0.75f * k;
            r = 0.5f + (r - 0.5f) * factor;
            g = 0.5f + (g - 0.5f) * factor;
            b = 0.5f + (b - 0.5f) * factor;
            r = Clamp(r);
            g = Clamp(g);
            b = Clamp(b);
        }

        // 4. Highlights and shadows: luminance-weighted tone shift (global, no halos).
        if (a.Highlights != 0 || a.Shadows != 0)
        {
            var l = Luma(r, g, b);
            var shadowWeight = (1f - l) * (1f - l) * (1f - l);
            var highlightWeight = l * l * l;
            var delta = a.Shadows / 100f * 0.45f * shadowWeight + a.Highlights / 100f * 0.45f * highlightWeight;
            var target = Clamp(l + delta);
            if (l > 0.0005f)
            {
                var ratio = target / l;
                r = Clamp(r * ratio);
                g = Clamp(g * ratio);
                b = Clamp(b * ratio);
            }
            else
            {
                r = g = b = target;
            }
        }

        // 5. White balance: warmth (blue ↔ amber) and tint (green ↔ magenta).
        if (a.Warmth != 0 || a.Tint != 0)
        {
            var w = a.Warmth / 100f * 0.12f;
            var t = a.Tint / 100f * 0.10f;
            r = Clamp(r * (1f + w) + t * 0.5f * r);
            g = Clamp(g * (1f - t));
            b = Clamp(b * (1f - w) + t * 0.5f * b);
        }

        // 6. Hue rotation (YIQ, ±180°).
        if (a.Hue != 0)
        {
            var angle = a.Hue / 100f * MathF.PI;
            var y = 0.299f * r + 0.587f * g + 0.114f * b;
            var i = 0.596f * r - 0.274f * g - 0.322f * b;
            var q = 0.211f * r - 0.523f * g + 0.312f * b;
            var cos = MathF.Cos(angle);
            var sin = MathF.Sin(angle);
            var i2 = i * cos - q * sin;
            var q2 = i * sin + q * cos;
            r = Clamp(y + 0.956f * i2 + 0.621f * q2);
            g = Clamp(y - 0.272f * i2 - 0.647f * q2);
            b = Clamp(y - 1.106f * i2 + 1.703f * q2);
        }

        // 7. Saturation (−100 = greyscale).
        if (a.Saturation != 0)
        {
            var s = 1f + a.Saturation / 100f * (a.Saturation > 0 ? 1f : 1f);
            var l = Luma(r, g, b);
            r = Clamp(l + (r - l) * s);
            g = Clamp(l + (g - l) * s);
            b = Clamp(l + (b - l) * s);
        }

        return (Clamp(r), Clamp(g), Clamp(b));
    }

    public static float Luma(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b;

    public static float Clamp(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

    private static float Pow(float v, float p) => v <= 0 ? 0 : MathF.Pow(v, p);

    public static float ToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public static float ToSrgb(float c)
    {
        c = Clamp(c);
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }
}
