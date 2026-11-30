using System.Collections.Immutable;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Editing;

public enum MaskItemKind
{
    Rectangle,
    Ellipse,
    Stroke
}

/// <summary>
/// One part of the subject mask. Coordinates are fractions (0 … 1) of the upright image, like <see cref="Redaction"/>;
/// a stroke's points are x/y pairs, its <see cref="Size"/> is the brush diameter relative to the longer image side.
/// </summary>
public sealed record MaskItem(MaskItemKind Kind)
{
    /// <summary>Removes from the mask instead of adding (eraser, Alt).</summary>
    public bool Erase { get; init; }

    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }

    public ImmutableArray<float> Points { get; init; } = ImmutableArray<float>.Empty;

    public double Size { get; init; } = 0.05;

    /// <summary>0 (soft edge) … 1 (hard edge).</summary>
    public double Hardness { get; init; } = 0.6;

    /// <summary>Opacity of one stroke (0 … 1); overlapping strokes build up (blur brush).</summary>
    public double Flow { get; init; } = 1;

    public static MaskItem Shape(MaskItemKind kind, double x, double y, double w, double h, bool erase = false) =>
        new(kind) { X = x, Y = y, Width = w, Height = h, Erase = erase };

    public static MaskItem Stroke(IEnumerable<float> points, double size, double hardness, bool erase = false, double flow = 1) =>
        new(MaskItemKind.Stroke) { Points = [.. points], Size = size, Hardness = hardness, Erase = erase, Flow = flow };

    /// <summary>Same item in coordinates of the image after <paramref name="orientation"/> (and back with <see cref="FromOriented"/>).</summary>
    public MaskItem ToOriented(Orientation orientation) => Map(orientation.Matrix(1, 1));

    public MaskItem FromOriented(Orientation orientation) =>
        orientation.Matrix(1, 1).TryInvert(out var inverse) ? Map(inverse) : this;

    private MaskItem Map(SKMatrix m)
    {
        if (Kind == MaskItemKind.Stroke)
        {
            var mapped = ImmutableArray.CreateBuilder<float>(Points.Length);
            for (var i = 0; i + 1 < Points.Length; i += 2)
            {
                var p = m.MapPoint(Points[i], Points[i + 1]);
                mapped.Add(p.X);
                mapped.Add(p.Y);
            }

            return this with { Points = mapped.MoveToImmutable() };
        }

        var r = m.MapRect(new SKRect((float)X, (float)Y, (float)(X + Width), (float)(Y + Height)));
        return this with { X = r.Left, Y = r.Top, Width = r.Width, Height = r.Height };
    }
}

/// <summary>
/// The subject (e.g. the car) that stays sharp – everything else is "background" for <see cref="LocalAdjust"/>.
/// Items are applied in order (add / erase). Empty = no subject: the whole picture is background.
/// </summary>
public sealed record SubjectMask
{
    public static readonly SubjectMask Empty = new();

    public ImmutableArray<MaskItem> Items { get; init; } = ImmutableArray<MaskItem>.Empty;

    /// <summary>Soft edge 0 … 100 (relative to the image size).</summary>
    public int Feather { get; init; } = 15;

    /// <summary>The marked area is the background instead of the subject.</summary>
    public bool Invert { get; init; }

    public bool HasItems => !Items.IsDefaultOrEmpty;
}

public enum BackgroundBlurKind
{
    /// <summary>Lens blur: soft background, bright lights become discs (bokeh).</summary>
    Lens,

    /// <summary>Panning: motion blur along <see cref="LocalAdjust.MotionAngle"/>, the subject stays sharp.</summary>
    Motion
}

/// <summary>Background effects around the subject mask (vehicle photography: lens blur, panning, darker background).</summary>
public sealed record LocalAdjust
{
    public static readonly LocalAdjust None = new();

    public BackgroundBlurKind Kind { get; init; } = BackgroundBlurKind.Lens;

    /// <summary>0 … 100: lens radius up to 2.8 % of the longer side (curve, fine at low values), motion length up to 12 %.</summary>
    public int Blur { get; init; }

    /// <summary>0 … 100: bright lights in the background become discs (lens only).</summary>
    public int Bokeh { get; init; } = 40;

    /// <summary>Direction of the motion blur in degrees (0 = horizontal).</summary>
    public int MotionAngle { get; init; }

    /// <summary>Brightness of the background, −100 … 100 (±1.5 stops).</summary>
    public int Exposure { get; init; }

    /// <summary>Saturation of the background, −100 … 100.</summary>
    public int Saturation { get; init; }

    /// <summary>Depth gradient: full effect at the start point, none at the end point (fractions of the upright image).</summary>
    public bool Gradient { get; init; }

    public double GradientX1 { get; init; } = 0.5;
    public double GradientY1 { get; init; } = 0.15;
    public double GradientX2 { get; init; } = 0.5;
    public double GradientY2 { get; init; } = 0.75;

    /// <summary>Depth gradient grows the blur radius (like a real focus plane) instead of fading the blur in.</summary>
    public bool ProgressiveDepth { get; init; } = true;

    public bool IsNeutral => Blur == 0 && Exposure == 0 && Saturation == 0;

    /// <summary>Gradient points in coordinates of the oriented image.</summary>
    public (SKPoint Start, SKPoint End) OrientedGradient(Orientation orientation)
    {
        var m = orientation.Matrix(1, 1);
        return (m.MapPoint((float)GradientX1, (float)GradientY1), m.MapPoint((float)GradientX2, (float)GradientY2));
    }

    public LocalAdjust WithOrientedGradient(Orientation orientation, SKPoint start, SKPoint end)
    {
        if (!orientation.Matrix(1, 1).TryInvert(out var inverse))
        {
            return this;
        }

        var a = inverse.MapPoint(start);
        var b = inverse.MapPoint(end);
        return this with { GradientX1 = a.X, GradientY1 = a.Y, GradientX2 = b.X, GradientY2 = b.Y };
    }
}

/// <summary>
/// Blur painted with a brush (Local → Paint blur): the grey value of the strokes is the amount of blur at that spot, from
/// sharp to <see cref="Strength"/>. Strokes use <see cref="MaskItem"/> (size, hardness, flow, erase).
/// </summary>
public sealed record BlurPaint
{
    public static readonly BlurPaint Empty = new();

    public ImmutableArray<MaskItem> Items { get; init; } = ImmutableArray<MaskItem>.Empty;

    /// <summary>Blur at full paint, 0 … 100 (up to 3.5 % of the longer side).</summary>
    public int Strength { get; init; } = 60;

    /// <summary>Lens look: bright points become discs.</summary>
    public bool LensBokeh { get; init; }

    public int Bokeh { get; init; } = 40;

    /// <summary>Soft edge of the painted area 0 … 100.</summary>
    public int Feather { get; init; } = 10;

    public bool HasItems => !Items.IsDefaultOrEmpty;

    public bool IsNeutral => !HasItems || Strength <= 0;
}
