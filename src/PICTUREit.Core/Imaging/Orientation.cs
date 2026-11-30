using SkiaSharp;

namespace PICTUREit.Core.Imaging;

/// <summary>
/// One of the 8 lossless orientations (dihedral group D4): optional horizontal mirror, then <see cref="Rotation"/> quarter turns
/// clockwise. Maps 1:1 to the EXIF orientation tag (1–8), so rotating a JPEG can be saved without re-encoding.
/// </summary>
public readonly record struct Orientation(int Rotation, bool Flip)
{
    public static readonly Orientation Identity = new(0, false);

    public bool IsIdentity => Normalized.Rotation == 0 && !Flip;

    /// <summary>Width and height swap (90° or 270°).</summary>
    public bool SwapsAxes => (Normalized.Rotation & 1) == 1;

    private Orientation Normalized => this with { Rotation = ((Rotation % 4) + 4) % 4 };

    /// <summary>First this, then <paramref name="next"/>.</summary>
    public Orientation Then(Orientation next)
    {
        var a = Normalized;
        var b = next.Normalized;
        // b ∘ a = R^kb F^gb R^ka F^fa;  F R^k = R^-k F.
        return b.Flip
            ? new Orientation(((b.Rotation - a.Rotation) % 4 + 4) % 4, !a.Flip)
            : new Orientation((a.Rotation + b.Rotation) % 4, a.Flip);
    }

    public Orientation RotateClockwise() => Then(new Orientation(1, false));

    public Orientation RotateCounterClockwise() => Then(new Orientation(3, false));

    public Orientation FlipHorizontal() => Then(new Orientation(0, true));

    public Orientation FlipVertical() => Then(new Orientation(2, true));

    /// <summary>The inverse orientation (undo).</summary>
    public Orientation Inverse()
    {
        var a = Normalized;
        return a.Flip ? a : new Orientation((4 - a.Rotation) % 4, false);
    }

    public static Orientation FromExif(int value) => value switch
    {
        2 => new(0, true),
        3 => new(2, false),
        4 => new(2, true),
        5 => new(3, true),
        6 => new(1, false),
        7 => new(1, true),
        8 => new(3, false),
        _ => Identity
    };

    public int ToExif()
    {
        var n = Normalized;
        return (n.Rotation, n.Flip) switch
        {
            (0, false) => 1,
            (0, true) => 2,
            (2, false) => 3,
            (2, true) => 4,
            (3, true) => 5,
            (1, false) => 6,
            (1, true) => 7,
            _ => 8
        };
    }

    public (int Width, int Height) Apply(int width, int height) => SwapsAxes ? (height, width) : (width, height);

    /// <summary>Matrix that maps source pixel coordinates to the oriented image.</summary>
    public SKMatrix Matrix(int width, int height)
    {
        var n = Normalized;
        var m = SKMatrix.CreateIdentity();
        float w = width, h = height;
        if (n.Flip)
        {
            m = SKMatrix.Concat(new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1), m);
        }

        for (var i = 0; i < n.Rotation; i++)
        {
            // 90° clockwise in an image of the current size: (x, y) → (h − y, x).
            m = SKMatrix.Concat(new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1), m);
            (w, h) = (h, w);
        }

        return m;
    }

    /// <summary>New bitmap in this orientation (exact pixel copy, no resampling).</summary>
    public SKBitmap ApplyTo(SKBitmap source)
    {
        if (IsIdentity)
        {
            return source.Copy();
        }

        var (w, h) = Apply(source.Width, source.Height);
        var result = new SKBitmap(new SKImageInfo(w, h, source.ColorType, source.AlphaType, source.ColorSpace));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(Matrix(source.Width, source.Height));
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.None, IsAntialias = false, BlendMode = SKBlendMode.Src };
        canvas.DrawBitmap(source, 0, 0, paint);
        canvas.Flush();
        return result;
    }
}
