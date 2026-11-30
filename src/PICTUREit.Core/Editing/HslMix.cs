namespace PICTUREit.Core.Editing;

/// <summary>Hue, saturation and luminance shift of one colour range (−100 … 100 each).</summary>
public sealed record HslBand(int Hue = 0, int Saturation = 0, int Luminance = 0)
{
    public bool IsNeutral => Hue == 0 && Saturation == 0 && Luminance == 0;
}

/// <summary>HSL per colour: eight ranges like in photo editors (red, orange, yellow, green, aqua, blue, purple, magenta).</summary>
public sealed record HslMix
{
    public static readonly string[] Names = ["Red", "Orange", "Yellow", "Green", "Aqua", "Blue", "Purple", "Magenta"];

    /// <summary>Centre hue of each range in degrees.</summary>
    private static readonly float[] Centers = [0, 30, 60, 120, 180, 225, 270, 315];

    public HslBand Red { get; init; } = new();
    public HslBand Orange { get; init; } = new();
    public HslBand Yellow { get; init; } = new();
    public HslBand Green { get; init; } = new();
    public HslBand Aqua { get; init; } = new();
    public HslBand Blue { get; init; } = new();
    public HslBand Purple { get; init; } = new();
    public HslBand Magenta { get; init; } = new();

    public static readonly HslMix None = new();

    public HslBand this[int i] => i switch
    {
        0 => Red, 1 => Orange, 2 => Yellow, 3 => Green, 4 => Aqua, 5 => Blue, 6 => Purple, _ => Magenta
    };

    public HslMix With(int i, HslBand band) => i switch
    {
        0 => this with { Red = band },
        1 => this with { Orange = band },
        2 => this with { Yellow = band },
        3 => this with { Green = band },
        4 => this with { Aqua = band },
        5 => this with { Blue = band },
        6 => this with { Purple = band },
        _ => this with { Magenta = band }
    };

    public bool IsNeutral => Enumerable.Range(0, 8).All(i => this[i].IsNeutral);

    /// <summary>Applies the mix to one colour (0 … 1). Ranges blend smoothly; grey stays grey.</summary>
    public (float R, float G, float B) Apply(float r, float g, float b)
    {
        var max = MathF.Max(r, MathF.Max(g, b));
        var min = MathF.Min(r, MathF.Min(g, b));
        var chroma = max - min;
        if (chroma < 1e-4f)
        {
            return (r, g, b);
        }

        var (h, s, l) = ToHsl(r, g, b, max, min);
        float dh = 0, ds = 0, dl = 0, wsum = 0;
        for (var i = 0; i < 8; i++)
        {
            var band = this[i];
            if (band.IsNeutral)
            {
                continue;
            }

            var dist = MathF.Abs(h - Centers[i]);
            dist = MathF.Min(dist, 360 - dist);
            var width = i is 0 or 1 or 2 ? 30f : 45f;
            var wgt = MathF.Max(0, 1 - dist / width);
            wgt = wgt * wgt * (3 - 2 * wgt);
            if (wgt <= 0)
            {
                continue;
            }

            dh += band.Hue * wgt;
            ds += band.Saturation * wgt;
            dl += band.Luminance * wgt;
            wsum += wgt;
        }

        if (wsum <= 0)
        {
            return (r, g, b);
        }

        // Strength follows the saturation: muted colours change less (skin, grey stay calm).
        var amount = MathF.Min(1, s * 1.5f);
        h = (h + dh / 100f * 30f * amount + 360) % 360;
        s = Math.Clamp(s * (1 + ds / 100f * amount), 0, 1);
        l = Math.Clamp(l + dl / 100f * 0.25f * amount * s, 0, 1);
        return FromHsl(h, s, l);
    }

    private static (float H, float S, float L) ToHsl(float r, float g, float b, float max, float min)
    {
        var l = (max + min) / 2;
        var d = max - min;
        var s = l > 0.5f ? d / (2 - max - min) : d / (max + min);
        float h;
        if (max == r)
        {
            h = (g - b) / d + (g < b ? 6 : 0);
        }
        else if (max == g)
        {
            h = (b - r) / d + 2;
        }
        else
        {
            h = (r - g) / d + 4;
        }

        return (h * 60, s, l);
    }

    private static (float, float, float) FromHsl(float h, float s, float l)
    {
        if (s <= 0)
        {
            return (l, l, l);
        }

        var q = l < 0.5f ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        var hk = h / 360f;
        return (Channel(p, q, hk + 1f / 3), Channel(p, q, hk), Channel(p, q, hk - 1f / 3));
    }

    private static float Channel(float p, float q, float t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1f / 6) return p + (q - p) * 6 * t;
        if (t < 0.5f) return q;
        if (t < 2f / 3) return p + (q - p) * (2f / 3 - t) * 6;
        return p;
    }
}
