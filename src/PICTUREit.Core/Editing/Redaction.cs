using System.Collections.Immutable;
using SkiaSharp;
using PICTUREit.Core.Imaging;

namespace PICTUREit.Core.Editing;

/// <summary>How a redaction hides its area.</summary>
public enum RedactionMode
{
    /// <summary>Strong Gaussian blur.</summary>
    Blur,

    /// <summary>Coarse mosaic.</summary>
    Pixelate,

    /// <summary>Solid black – the only mode that is guaranteed irreversible.</summary>
    Fill
}

public enum RedactionShape
{
    Rectangle,
    Ellipse
}

/// <summary>
/// One area to make unrecognisable. Coordinates are fractions (0 … 1) of the upright image (as shown in the viewer,
/// before rotate/flip), so later rotations, mirroring and the preview scale do not move it.
/// </summary>
public sealed record Redaction(double X, double Y, double Width, double Height)
{
    public RedactionShape Shape { get; init; } = RedactionShape.Rectangle;

    public RedactionMode Mode { get; init; } = RedactionMode.Blur;

    /// <summary>10 … 100. Relative to the area size, so a small plate and a large face are hidden alike.</summary>
    public int Strength { get; init; } = 70;

    /// <summary>Blur only: soft edge 0 … 100. The area itself stays fully hidden; the blur fades out around it
    /// (up to 25 % of the area size), so there is no hard border.</summary>
    public int Feather { get; init; }

    /// <summary>Not rendered (eye in the area list) – kept for later.</summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// Perspective: the four corners (x/y pairs: top left, top right, bottom right, bottom left of the original rectangle).
    /// Empty = the axis-aligned rectangle <see cref="X"/>/<see cref="Y"/>/<see cref="Width"/>/<see cref="Height"/>
    /// (which is always kept as the bounding box).
    /// </summary>
    public ImmutableArray<float> Corners { get; init; } = ImmutableArray<float>.Empty;

    public bool IsQuad => Corners.Length == 8;

    public const double MinSize = 0.004;

    public SKRect Rect => new((float)X, (float)Y, (float)(X + Width), (float)(Y + Height));

    /// <summary>The four corners (rectangle corners when not distorted).</summary>
    public SKPoint[] Quad => IsQuad
        ? [new(Corners[0], Corners[1]), new(Corners[2], Corners[3]), new(Corners[4], Corners[5]), new(Corners[6], Corners[7])]
        : [new((float)X, (float)Y), new((float)(X + Width), (float)Y), new((float)(X + Width), (float)(Y + Height)), new((float)X, (float)(Y + Height))];

    /// <summary>Distorted area through four corners; the bounding box follows.</summary>
    public Redaction WithQuad(IReadOnlyList<SKPoint> quad)
    {
        var minX = quad.Min(p => p.X);
        var minY = quad.Min(p => p.Y);
        var maxX = quad.Max(p => p.X);
        var maxY = quad.Max(p => p.Y);
        return this with
        {
            Corners = [.. quad.SelectMany(p => new[] { p.X, p.Y })],
            X = minX, Y = minY, Width = maxX - minX, Height = maxY - minY
        };
    }

    /// <summary>Back to the plain rectangle (the bounding box of the corners).</summary>
    public Redaction ToRectangle() => this with { Corners = ImmutableArray<float>.Empty };

    /// <summary>Clamped into the image with a minimal size.</summary>
    public Redaction Normalize()
    {
        if (IsQuad)
        {
            var q = Quad.Select(p => new SKPoint(Math.Clamp(p.X, 0, 1), Math.Clamp(p.Y, 0, 1))).ToArray();
            return WithQuad(q) with { Strength = Math.Clamp(Strength, 10, 100), Feather = Math.Clamp(Feather, 0, 100) };
        }

        var w = Math.Clamp(Width, MinSize, 1);
        var h = Math.Clamp(Height, MinSize, 1);
        return this with
        {
            Feather = Math.Clamp(Feather, 0, 100),
            X = Math.Clamp(X, 0, 1 - w),
            Y = Math.Clamp(Y, 0, 1 - h),
            Width = w,
            Height = h,
            Strength = Math.Clamp(Strength, 10, 100)
        };
    }

    /// <summary>Same area in the coordinates of the image after <paramref name="orientation"/>.</summary>
    public Redaction ToOriented(Orientation orientation) => Map(orientation.Matrix(1, 1));

    /// <summary>From oriented coordinates back to upright ones.</summary>
    public Redaction FromOriented(Orientation orientation)
        => orientation.Matrix(1, 1).TryInvert(out var inverse) ? Map(inverse) : this;

    private Redaction Map(SKMatrix m)
    {
        if (IsQuad)
        {
            return WithQuad(Quad.Select(p => m.MapPoint(p)).ToArray());
        }

        var r = m.MapRect(Rect);
        return this with { X = r.Left, Y = r.Top, Width = r.Width, Height = r.Height };
    }

    /// <summary>
    /// Projective map of the unit square onto the quad (corner order as in <see cref="Quad"/>), as a 3×3 Skia matrix
    /// (Heckbert's square-to-quad). Pixel coordinates: pass the quad already scaled.
    /// </summary>
    public static SKMatrix SquareToQuad(IReadOnlyList<SKPoint> q)
    {
        float x0 = q[0].X, y0 = q[0].Y, x1 = q[1].X, y1 = q[1].Y, x2 = q[2].X, y2 = q[2].Y, x3 = q[3].X, y3 = q[3].Y;
        var dx3 = x0 - x1 + x2 - x3;
        var dy3 = y0 - y1 + y2 - y3;
        float a, b, c, d, e, f, g = 0, h = 0;
        if (Math.Abs(dx3) < 1e-6f && Math.Abs(dy3) < 1e-6f)
        {
            a = x1 - x0; b = x3 - x0; c = x0;
            d = y1 - y0; e = y3 - y0; f = y0;
        }
        else
        {
            var dx1 = x1 - x2;
            var dx2 = x3 - x2;
            var dy1 = y1 - y2;
            var dy2 = y3 - y2;
            var det = dx1 * dy2 - dx2 * dy1;
            if (Math.Abs(det) < 1e-12f)
            {
                det = 1e-12f;
            }

            g = (dx3 * dy2 - dx2 * dy3) / det;
            h = (dx1 * dy3 - dx3 * dy1) / det;
            a = x1 - x0 + g * x1; b = x3 - x0 + h * x3; c = x0;
            d = y1 - y0 + g * y1; e = y3 - y0 + h * y3; f = y0;
        }

        return new SKMatrix(a, b, c, d, e, f, g, h, 1);
    }

    /// <summary>Outline of the area in the coordinates of <paramref name="quad"/>: polygon, or the ellipse through the projective map.</summary>
    public static SKPath Outline(IReadOnlyList<SKPoint> quad, RedactionShape shape)
    {
        var path = new SKPath();
        if (shape == RedactionShape.Ellipse)
        {
            var m = SquareToQuad(quad);
            for (var i = 0; i < 96; i++)
            {
                var t = i / 96f * MathF.PI * 2;
                var p = m.MapPoint(0.5f + 0.5f * MathF.Cos(t), 0.5f + 0.5f * MathF.Sin(t));
                if (i == 0)
                {
                    path.MoveTo(p);
                }
                else
                {
                    path.LineTo(p);
                }
            }
        }
        else
        {
            path.MoveTo(quad[0]);
            path.LineTo(quad[1]);
            path.LineTo(quad[2]);
            path.LineTo(quad[3]);
        }

        path.Close();
        return path;
    }
}
