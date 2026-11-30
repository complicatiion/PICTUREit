using System.Collections.Immutable;
using PICTUREit.Core.Imaging;

namespace PICTUREit.Core.Editing;

/// <summary>Values of the "Adjust" tab. All sliders −100 … +100 (sharpness 0 … 100), 0 = unchanged.</summary>
public sealed record Adjustments
{
    public int Exposure { get; init; }
    public int Brightness { get; init; }
    public int Contrast { get; init; }
    public int Highlights { get; init; }
    public int Shadows { get; init; }
    public int Saturation { get; init; }
    public int Warmth { get; init; }
    public int Tint { get; init; }
    public int Hue { get; init; }
    public int Vignette { get; init; }
    public int Sharpness { get; init; }

    /// <summary>Radius of the unsharp mask in full-size pixels, 0.5 … 5.</summary>
    public double SharpenRadius { get; init; } = 1.0;

    /// <summary>HSL per colour range (optional section of the Adjust tab).</summary>
    public HslMix Hsl { get; init; } = HslMix.None;

    public static readonly Adjustments None = new();

    /// <summary>Only the color part (everything that a LUT can express).</summary>
    public bool HasColor => Exposure != 0 || Brightness != 0 || Contrast != 0 || Highlights != 0 || Shadows != 0
                            || Saturation != 0 || Warmth != 0 || Tint != 0 || Hue != 0 || !(Hsl ?? HslMix.None).IsNeutral;

    public bool IsNeutral => !HasColor && Vignette == 0 && Sharpness == 0;
}

/// <summary>Blur gallery modes (like Photoshop's field, iris and tilt-shift blur).</summary>
public enum BlurMode
{
    Field,
    Iris,
    TiltShift,

    /// <summary>Focus plane: sharp up to a line, then increasingly blurred towards a second, parallel line (car in front, background behind).</summary>
    FocusPlane,

    /// <summary>Rotational blur inside an ellipse (spinning wheels); outside stays sharp.</summary>
    Spin,

    /// <summary>Zoom blur towards the focus point; sharp inside the circle (like iris).</summary>
    Zoom,

    /// <summary>Directional blur along the angle outside a sharp band (like tilt-shift).</summary>
    Motion
}

/// <summary>Colour pair of the chromatic aberration.</summary>
public enum AberrationColors
{
    /// <summary>Red inside, blue outside (the 0.0.7 look).</summary>
    RedBlue,
    RedCyan,
    BlueYellow,
    GreenMagenta,
    RedGreen
}

/// <summary>An additional focus area of the blur (same units as <see cref="Effects.FocusX"/> …).</summary>
public sealed record FocusSpot(double X, double Y, double Size, double Feather, double Angle, double Aspect);

/// <summary>Values of the "Effects" tab (0 = off). Radii are relative to the image size, so preview and export match.</summary>
public sealed record Effects
{
    /// <summary>Where the blur applies: whole image, outside an ellipse (iris) or outside a band (tilt-shift).</summary>
    public BlurMode BlurMode { get; init; } = BlurMode.Field;

    /// <summary>Blur strength, 0 … 100.</summary>
    public int Blur { get; init; }

    /// <summary>Bokeh: highlights in the blurred parts bloom into soft discs, 0 … 100.</summary>
    public int Bokeh { get; init; }

    /// <summary>Colour fringes towards the edges, 0 … 100.</summary>
    public int ChromaticAberration { get; init; }

    /// <summary>Film grain, 0 … 100.</summary>
    public int Grain { get; init; }

    /// <summary>Highlights glow (bloom), 0 … 100.</summary>
    public int Glow { get; init; }

    /// <summary>Local contrast, −100 … 100.</summary>
    public int Clarity { get; init; }

    /// <summary>Pixelate, 0 … 100.</summary>
    public int Pixelate { get; init; }

    /// <summary>Fewer tonal steps, 0 … 100.</summary>
    public int Posterize { get; init; }

    /// <summary>Vignette size (−100 small … 100 large) and softness (0 … 100); the amount is in <see cref="Adjustments.Vignette"/>.</summary>
    public int VignetteSize { get; init; }

    public int VignetteFeather { get; init; } = 50;

    /// <summary>Focus centre (0 … 1 of width and height).</summary>
    public double FocusX { get; init; } = 0.5;

    public double FocusY { get; init; } = 0.5;

    /// <summary>Outer radius (iris) or half band width (tilt-shift) where the blur is complete,
    /// as a fraction of half the longer image side (0.05 … 1.5).</summary>
    public double FocusSize { get; init; } = 0.5;

    /// <summary>Softness of the transition (0 = hard edge … 1 = from the centre on); the sharp area ends at
    /// <c>FocusSize · (1 − 0.9 · FocusFeather)</c>.</summary>
    public double FocusFeather { get; init; } = 0.5;

    /// <summary>Tilt-shift: angle of the sharp band in degrees (0 = horizontal).</summary>
    public double FocusAngle { get; init; }

    /// <summary>Vignette and chromatic aberration follow the lens focus (<see cref="LensFocus"/>) instead of the image centre.</summary>
    public bool CenterOnFocus { get; init; }

    /// <summary>Lens focus of aberration and vignette: centre, outer radius, softness, angle and ellipse height
    /// (same meaning as a focus area). Inside the inner edge no colour fringes.</summary>
    public FocusSpot LensFocus { get; init; } = DefaultLens;

    public static readonly FocusSpot DefaultLens = new(0.5, 0.5, 1.0, 0.8, 0, 1);

    /// <summary>Lens focus weight: 0 inside the inner edge … 1 from the outer edge on (elliptical, turned by the angle).</summary>
    public float LensMask(float x, float y, int w, int h)
    {
        var f = LensFocus;
        var unit = Math.Max(w, h) / 2f;
        var outer = (float)Math.Max(0.01, f.Size) * unit;
        var inner = outer * (1 - 0.9f * (float)Math.Clamp(f.Feather, 0, 1));
        var d = SpinRadius(x - (float)f.X * w, y - (float)f.Y * h, (float)(f.Angle * Math.PI / 180), f.Aspect);
        if (d <= inner)
        {
            return 0;
        }

        if (d >= outer)
        {
            return 1;
        }

        var t = (d - inner) / Math.Max(0.5f, outer - inner);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Spin: height of the ellipse relative to its width (0.2 … 1; wheels seen at an angle).</summary>
    public double FocusAspect { get; init; } = 1;

    /// <summary>Lens look: bright points in the blurred parts become discs (like a fast lens); otherwise a soft Gaussian.</summary>
    public bool LensBokeh { get; init; }

    /// <summary>The subject mask of the Local tab stays sharp; it is filled with background before blurring (no halo).</summary>
    public bool ProtectSubject { get; init; }

    /// <summary>Colour pair of the chromatic aberration.</summary>
    public AberrationColors AberrationColors { get; init; }

    /// <summary>More focus areas (up to 4 in total): sharp where any of them is sharp; spin: every wheel spins.</summary>
    public ImmutableArray<FocusSpot> MoreFoci { get; init; } = ImmutableArray<FocusSpot>.Empty;

    public static readonly Effects None = new();

    public FocusSpot PrimaryFocus => new(FocusX, FocusY, FocusSize, FocusFeather, FocusAngle, FocusAspect);

    public Effects WithFocus(FocusSpot f) =>
        this with { FocusX = f.X, FocusY = f.Y, FocusSize = f.Size, FocusFeather = f.Feather, FocusAngle = f.Angle, FocusAspect = f.Aspect };

    public bool IsNeutral => Blur == 0 && ChromaticAberration == 0 && Grain == 0 && Glow == 0 && Clarity == 0
                             && Pixelate == 0 && Posterize == 0;

    /// <summary>The focus area is shown and used (all modes except the whole image).</summary>
    public bool UsesFocus => Blur > 0 && BlurMode != BlurMode.Field;

    /// <summary>Blur mask: 0 = sharp, 1 = fully blurred, for a pixel of a w × h image (all focus areas).</summary>
    public float BlurMask(float x, float y, int w, int h)
    {
        var m = SingleMask(x, y, w, h);
        if (MoreFoci.IsDefaultOrEmpty)
        {
            return m;
        }

        foreach (var f in MoreFoci)
        {
            var o = Mask(BlurMode, x, y, w, h, f.X, f.Y, f.Size, f.Feather, f.Angle, f.Aspect);
            m = BlurMode == BlurMode.Spin ? Math.Max(m, o) : Math.Min(m, o);
        }

        return m;
    }

    private float SingleMask(float x, float y, int w, int h) =>
        Mask(BlurMode, x, y, w, h, FocusX, FocusY, FocusSize, FocusFeather, FocusAngle, FocusAspect);

    private static float Mask(BlurMode mode, float x, float y, int w, int h, double fx, double fy, double size, double feather, double angle, double aspect)
    {
        var unit = Math.Max(w, h) / 2f;
        var outer = (float)Math.Max(0.01, size) * unit;
        var inner = outer * (1 - 0.9f * (float)Math.Clamp(feather, 0, 1));
        var dx = x - (float)fx * w;
        var dy = y - (float)fy * h;
        var a = (float)(angle * Math.PI / 180);
        float d;
        switch (mode)
        {
            case BlurMode.TiltShift or BlurMode.Motion:
                d = MathF.Abs(-dx * MathF.Sin(a) + dy * MathF.Cos(a));
                break;
            case BlurMode.FocusPlane:
            {
                // Signed distance "up" from the sharp line; the blur is complete at the second line.
                var s = dx * MathF.Sin(a) - dy * MathF.Cos(a);
                if (s <= 0)
                {
                    return 0;
                }

                var t = Math.Min(1, s / outer);
                return t * t * (3 - 2 * t);
            }
            case BlurMode.Spin:
            {
                // Inverse iris in ellipse space: full spin inside, fading out towards the edge.
                var r = SpinRadius(dx, dy, a, aspect) / outer;
                if (r >= 1)
                {
                    return 0;
                }

                var ri = inner / outer;
                if (r <= ri)
                {
                    return 1;
                }

                var t = (r - ri) / Math.Max(0.01f, 1 - ri);
                return 1 - t * t * (3 - 2 * t);
            }
            default:
                d = MathF.Sqrt(dx * dx + dy * dy);
                break;
        }

        if (d <= inner)
        {
            return 0;
        }

        if (d >= outer)
        {
            return 1;
        }

        var tt = (d - inner) / Math.Max(0.5f, outer - inner);
        return tt * tt * (3 - 2 * tt);
    }

    /// <summary>Spin: distance in pixels in the ellipse's own (circular) space.</summary>
    internal float SpinRadius(float dx, float dy, float angle) => SpinRadius(dx, dy, angle, FocusAspect);

    internal static float SpinRadius(float dx, float dy, float angle, double aspect)
    {
        var c = MathF.Cos(angle);
        var s = MathF.Sin(angle);
        var u = dx * c + dy * s;
        var v = (-dx * s + dy * c) / (float)Math.Clamp(aspect, 0.2, 1);
        return MathF.Sqrt(u * u + v * v);
    }
}

/// <summary>Crop rectangle in pixels of the oriented (rotated/mirrored) full-size image.</summary>
public readonly record struct CropRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width / 2;
    public double CenterY => Y + Height / 2;

    public static CropRect Full(int width, int height) => new(0, 0, width, height);

    public CropRect Scale(double factor) => new(X * factor, Y * factor, Width * factor, Height * factor);
}

/// <summary>
/// Everything the user changed in the editor – only parameters, never pixels. Undo/redo is a stack of these records,
/// the preview and the export run the same pipeline on different resolutions.
/// </summary>
public sealed record EditState
{
    /// <summary>90° rotations and mirroring, relative to the upright image as shown.</summary>
    public Orientation Orientation { get; init; } = Orientation.Identity;

    /// <summary>Fine rotation in degrees (−45 … +45).</summary>
    public double Straighten { get; init; }

    /// <summary>Null = whole image.</summary>
    public CropRect? Crop { get; init; }

    public Adjustments Adjust { get; init; } = Adjustments.None;

    public Effects Fx { get; init; } = Effects.None;

    /// <summary>LUT of the "Filter" tab (library id), null = none.</summary>
    public string? FilterId { get; init; }

    /// <summary>Filter strength 0 … 1.</summary>
    public double FilterStrength { get; init; } = 1;

    /// <summary>Areas made unrecognisable (licence plates, faces …), applied before straighten/crop.</summary>
    public ImmutableArray<Redaction> Redactions { get; init; } = ImmutableArray<Redaction>.Empty;

    public bool HasRedactions => !Redactions.IsDefaultOrEmpty;

    /// <summary>The subject that stays sharp; everything else gets <see cref="Local"/> (lens blur, panning …).</summary>
    public SubjectMask Mask { get; init; } = SubjectMask.Empty;

    public LocalAdjust Local { get; init; } = LocalAdjust.None;

    /// <summary>Blur painted with the brush (Local → Paint blur).</summary>
    public BlurPaint Paint { get; init; } = BlurPaint.Empty;

    /// <summary>Extended look (two-tone, colour splash, halation …), applied after the colour LUT.</summary>
    public PICTUREit.Core.Looks.LookStyle Style { get; init; } = PICTUREit.Core.Looks.LookStyle.None;

    /// <summary>Lens flare of the Looks tab (light source, ghosts, streak, dirt).</summary>
    public LensFlare Flare { get; init; } = LensFlare.None;

    /// <summary>Flare layers, drawn in order (0.1.5). Older states only have <see cref="Flare"/>.</summary>
    public ImmutableArray<LensFlare> Flares { get; init; } = ImmutableArray<LensFlare>.Empty;

    /// <summary>All flare layers, including a single flare of an older state.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ImmutableArray<LensFlare> FlareLayers => !Flares.IsDefaultOrEmpty ? Flares
        : Flare.IsNeutral ? ImmutableArray<LensFlare>.Empty : [Flare];

    /// <summary>At least one visible flare is drawn.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasVisibleFlares => FlareLayers.Any(f => f.Visible && !f.IsNeutral);

    /// <summary>Replaces all flare layers (the legacy single flare is dropped).</summary>
    public EditState WithFlares(ImmutableArray<LensFlare> layers) => this with { Flares = layers, Flare = LensFlare.None };

    public static readonly EditState Initial = new();

    public bool HasGeometry => !Orientation.IsIdentity || Math.Abs(Straighten) > 0.001 || Crop is not null;

    /// <summary>Only 90° rotations or mirroring – a JPEG can then be saved losslessly via EXIF.</summary>
    public bool IsOrientationOnly => Math.Abs(Straighten) <= 0.001 && Crop is null && Adjust.IsNeutral && Fx.IsNeutral && FilterId is null && !HasRedactions && Local.IsNeutral && Style.IsNeutral && Paint.IsNeutral && !HasVisibleFlares;

    public bool IsUnchanged => Orientation.IsIdentity && IsOrientationOnly;

    public bool HasColorStage => Adjust.HasColor || FilterId is not null;

    /// <summary>Size of the oriented image (before straighten/crop).</summary>
    public (int Width, int Height) OrientedSize(int uprightWidth, int uprightHeight) => Orientation.Apply(uprightWidth, uprightHeight);

    /// <summary>Size of the result in pixels.</summary>
    public (int Width, int Height) OutputSize(int uprightWidth, int uprightHeight)
    {
        if (Crop is { } c)
        {
            return (Math.Max(1, (int)Math.Round(c.Width)), Math.Max(1, (int)Math.Round(c.Height)));
        }

        return OrientedSize(uprightWidth, uprightHeight);
    }
}
