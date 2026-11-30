namespace PICTUREit.Core.Editing;

/// <summary>Aspect ratio presets of the crop tab. Width/Height 0 = free.</summary>
public readonly record struct AspectRatio(string Key, double Width, double Height)
{
    public bool IsFree => Width <= 0 || Height <= 0;

    public double Value => IsFree ? 0 : Width / Height;

    public static readonly AspectRatio Free = new("Free", 0, 0);
    public static readonly AspectRatio Original = new("Original", -1, -1);

    public static IReadOnlyList<AspectRatio> Presets { get; } =
    [
        Free,
        Original,
        new("1:1", 1, 1),
        new("4:3", 4, 3),
        new("3:2", 3, 2),
        new("16:9", 16, 9),
        new("16:10", 16, 10),
        new("5:4", 5, 4),
        new("21:9", 21, 9),
        new("2:1", 2, 1)
    ];

    public AspectRatio Portrait() => IsFree ? this : this with { Width = Height, Height = Width };
}

/// <summary>
/// Geometry of straighten + crop. The crop rectangle lives in the coordinates of the oriented image (W×H); the straightened image
/// is that image rotated about its center, so every crop corner must lie inside the rotated rectangle.
/// </summary>
public static class CropMath
{
    /// <summary>True when the point lies inside the W×H image rotated by <paramref name="degrees"/> about its center.</summary>
    public static bool Inside(double width, double height, double degrees, double x, double y, double epsilon = 1e-6)
    {
        var rad = -degrees * Math.PI / 180;
        var cx = width / 2;
        var cy = height / 2;
        var dx = x - cx;
        var dy = y - cy;
        var rx = dx * Math.Cos(rad) - dy * Math.Sin(rad) + cx;
        var ry = dx * Math.Sin(rad) + dy * Math.Cos(rad) + cy;
        return rx >= -epsilon && rx <= width + epsilon && ry >= -epsilon && ry <= height + epsilon;
    }

    public static bool Valid(double width, double height, double degrees, CropRect rect) =>
        rect.Width >= 1 && rect.Height >= 1 &&
        Inside(width, height, degrees, rect.X, rect.Y) &&
        Inside(width, height, degrees, rect.Right, rect.Y) &&
        Inside(width, height, degrees, rect.X, rect.Bottom) &&
        Inside(width, height, degrees, rect.Right, rect.Bottom);

    /// <summary>Largest rectangle of the given aspect (0 = image aspect) centered in the straightened image.</summary>
    public static CropRect MaxCentered(double width, double height, double degrees, double aspect = 0)
    {
        if (aspect <= 0)
        {
            aspect = width / height;
        }

        var rad = Math.Abs(degrees) * Math.PI / 180;
        var cos = Math.Abs(Math.Cos(rad));
        var sin = Math.Abs(Math.Sin(rad));
        // Half sizes (a, b) with a = aspect·b must satisfy a·cos + b·sin ≤ W/2 and a·sin + b·cos ≤ H/2.
        var b = Math.Min(width / 2 / (aspect * cos + sin), height / 2 / (aspect * sin + cos));
        var a = aspect * b;
        return new CropRect(width / 2 - a, height / 2 - b, 2 * a, 2 * b);
    }

    /// <summary>
    /// Moves a proposed rectangle as far as possible toward <paramref name="proposed"/> from the last valid one
    /// (keeps dragging smooth at the edges of a rotated image).
    /// </summary>
    public static CropRect Constrain(double width, double height, double degrees, CropRect previous, CropRect proposed)
    {
        if (Valid(width, height, degrees, proposed))
        {
            return proposed;
        }

        if (!Valid(width, height, degrees, previous))
        {
            previous = MaxCentered(width, height, degrees, previous.Width / Math.Max(1e-6, previous.Height));
        }

        double lo = 0, hi = 1;
        for (var i = 0; i < 24; i++)
        {
            var mid = (lo + hi) / 2;
            if (Valid(width, height, degrees, Lerp(previous, proposed, mid)))
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return Lerp(previous, proposed, lo);
    }

    /// <summary>Shrinks the rectangle about its center to the aspect ratio.</summary>
    public static CropRect FitAspect(CropRect rect, double aspect)
    {
        if (aspect <= 0)
        {
            return rect;
        }

        var w = rect.Width;
        var h = rect.Height;
        if (w / h > aspect)
        {
            w = h * aspect;
        }
        else
        {
            h = w / aspect;
        }

        return new CropRect(rect.CenterX - w / 2, rect.CenterY - h / 2, w, h);
    }

    /// <summary>Largest valid rectangle with the aspect around the current center (after straighten or aspect changes).</summary>
    public static CropRect Refit(double width, double height, double degrees, CropRect current, double aspect)
    {
        var max = MaxCentered(width, height, degrees, aspect > 0 ? aspect : current.Width / Math.Max(1e-6, current.Height));
        var candidate = aspect > 0 ? FitAspect(current, aspect) : current;
        if (candidate.Width > max.Width)
        {
            candidate = max;
        }

        if (Valid(width, height, degrees, candidate))
        {
            return candidate;
        }

        // Shift toward the center until it fits, else fall back to the maximum.
        var shifted = Constrain(width, height, degrees, new CropRect(max.CenterX - candidate.Width / 2, max.CenterY - candidate.Height / 2, candidate.Width, candidate.Height), candidate);
        return Valid(width, height, degrees, shifted) ? shifted : max;
    }

    /// <summary>Rounds position and size to whole pixels (and optionally to multiples of 4 for block-compressed textures).</summary>
    public static CropRect Snap(CropRect rect, int block = 1)
    {
        block = Math.Max(1, block);
        var w = Math.Max(block, Math.Round(rect.Width / block) * block);
        var h = Math.Max(block, Math.Round(rect.Height / block) * block);
        return new CropRect(Math.Round(rect.X), Math.Round(rect.Y), w, h);
    }

    /// <summary>Nearest power of two not larger than <paramref name="value"/> (at least 1).</summary>
    public static int FloorPowerOfTwo(double value)
    {
        var v = 1;
        while (v * 2 <= value)
        {
            v *= 2;
        }

        return v;
    }

    /// <summary>Nearest power of two (1, 2, 4 … 16384).</summary>
    public static int NearestPowerOfTwo(double value)
    {
        var floor = FloorPowerOfTwo(Math.Max(1, value));
        return value - floor >= floor * 2 - value ? floor * 2 : floor;
    }

    public static CropRect Lerp(CropRect a, CropRect b, double t) => new(
        a.X + (b.X - a.X) * t,
        a.Y + (b.Y - a.Y) * t,
        a.Width + (b.Width - a.Width) * t,
        a.Height + (b.Height - a.Height) * t);
}
