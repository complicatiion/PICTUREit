namespace PICTUREit.Core.Slideshow;

/// <summary>Classic transitions only (no shape wipes).</summary>
public enum SlideTransition
{
    None,
    Crossfade,
    FadeBlack,
    FadeWhite,
    SlideLeft,
    SlideRight,
    SlideUp,
    SlideDown,
    CoverLeft,
    CoverRight,
    WipeLeft,
    WipeRight,
    WipeUp,
    WipeDown,
    Zoom,
    Random
}

/// <summary>Background behind pictures that do not fill the frame.</summary>
public enum SlideBackground
{
    Black,
    Blurred
}

/// <summary>Slideshow settings (player and video export).</summary>
public sealed record SlideshowOptions
{
    /// <summary>Seconds a picture is shown (without the transition).</summary>
    public double Duration { get; init; } = 4;

    public bool TransitionsEnabled { get; init; } = true;

    public SlideTransition Transition { get; init; } = SlideTransition.Crossfade;

    /// <summary>Seconds of one transition.</summary>
    public double TransitionDuration { get; init; } = 0.8;

    public bool Shuffle { get; init; }

    public bool Loop { get; init; } = true;

    /// <summary>Slow zoom and pan while a picture is shown.</summary>
    public bool KenBurns { get; init; }

    public bool IncludeSubfolders { get; init; }

    public bool ShowFileName { get; init; }

    public SlideBackground Background { get; init; } = SlideBackground.Black;

    public const double MinDuration = 1;
    public const double MaxDuration = 60;
    public const double MinTransition = 0.3;
    public const double MaxTransition = 2;

    public SlideshowOptions Normalize() => this with
    {
        Duration = Math.Clamp(double.IsFinite(Duration) ? Duration : 4, MinDuration, MaxDuration),
        TransitionDuration = Math.Clamp(double.IsFinite(TransitionDuration) ? TransitionDuration : 0.8, MinTransition, MaxTransition)
    };

    /// <summary>Seconds of the transitions in use (0 = hard cut).</summary>
    public double EffectiveTransition => TransitionsEnabled && Transition != SlideTransition.None ? TransitionDuration : 0;
}

/// <summary>How one picture is drawn during a frame: offset and scale in frame fractions, opacity, and an optional wipe edge.</summary>
public readonly record struct SlideLook(double Dx, double Dy, double Scale, double Opacity, WipeMask? Wipe = null)
{
    public static readonly SlideLook Full = new(0, 0, 1, 1);
    public static readonly SlideLook Hidden = new(0, 0, 1, 0);
}

/// <summary>
/// Soft wipe: the picture is visible where the position along <see cref="DirX"/>/<see cref="DirY"/> (0 … 1 across the frame)
/// is below <see cref="Position"/>, fading over <see cref="Softness"/>.
/// </summary>
public readonly record struct WipeMask(double DirX, double DirY, double Position, double Softness);

/// <summary>One moment of a transition: both pictures, which one is on top, and a flash colour (fade through black / white).</summary>
public readonly record struct TransitionFrame(SlideLook From, SlideLook To, bool ToOnTop, double Flash, bool FlashWhite);

/// <summary>Transition maths shared by the player (Avalonia) and the video export (Skia), so both look the same.</summary>
public static class TransitionMath
{
    public static readonly SlideTransition[] Pickable =
    [
        SlideTransition.Crossfade, SlideTransition.FadeBlack, SlideTransition.SlideLeft, SlideTransition.SlideRight, SlideTransition.SlideUp,
        SlideTransition.SlideDown, SlideTransition.CoverLeft, SlideTransition.CoverRight, SlideTransition.WipeLeft, SlideTransition.WipeRight,
        SlideTransition.WipeUp, SlideTransition.WipeDown, SlideTransition.Zoom
    ];

    /// <summary>"Random": a fixed pick per slide index, so preview and export match.</summary>
    public static SlideTransition Resolve(SlideTransition kind, int index) =>
        kind == SlideTransition.Random ? Pickable[(int)((uint)(index * 2654435761u) % (uint)Pickable.Length)] : kind;

    private static double Ease(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;

    /// <summary>Frame of the transition at progress <paramref name="t"/> (0 = old picture, 1 = new picture).</summary>
    public static TransitionFrame At(SlideTransition kind, double t)
    {
        t = Math.Clamp(t, 0, 1);
        var e = Ease(t);
        const double soft = 0.12;
        return kind switch
        {
            SlideTransition.None => new(SlideLook.Hidden, SlideLook.Full, true, 0, false),
            SlideTransition.Crossfade => new(SlideLook.Full, SlideLook.Full with { Opacity = t }, true, 0, false),
            SlideTransition.FadeBlack or SlideTransition.FadeWhite => t < 0.5
                ? new(SlideLook.Full, SlideLook.Hidden, true, t * 2, kind == SlideTransition.FadeWhite)
                : new(SlideLook.Hidden, SlideLook.Full, true, (1 - t) * 2, kind == SlideTransition.FadeWhite),
            SlideTransition.SlideLeft => new(SlideLook.Full with { Dx = -e }, SlideLook.Full with { Dx = 1 - e }, true, 0, false),
            SlideTransition.SlideRight => new(SlideLook.Full with { Dx = e }, SlideLook.Full with { Dx = e - 1 }, true, 0, false),
            SlideTransition.SlideUp => new(SlideLook.Full with { Dy = -e }, SlideLook.Full with { Dy = 1 - e }, true, 0, false),
            SlideTransition.SlideDown => new(SlideLook.Full with { Dy = e }, SlideLook.Full with { Dy = e - 1 }, true, 0, false),
            // Cover: the new picture slides over the old one, which moves back a little and darkens.
            SlideTransition.CoverLeft => new(SlideLook.Full with { Dx = -0.25 * e, Opacity = 1 - 0.4 * e }, SlideLook.Full with { Dx = 1 - e }, true, 0, false),
            SlideTransition.CoverRight => new(SlideLook.Full with { Dx = 0.25 * e, Opacity = 1 - 0.4 * e }, SlideLook.Full with { Dx = e - 1 }, true, 0, false),
            // Wipe: a soft edge runs across; the edge starts and ends outside the frame.
            SlideTransition.WipeLeft => Wipe(-1, 0, e, soft),
            SlideTransition.WipeRight => Wipe(1, 0, e, soft),
            SlideTransition.WipeUp => Wipe(0, -1, e, soft),
            SlideTransition.WipeDown => Wipe(0, 1, e, soft),
            SlideTransition.Zoom => new(SlideLook.Full with { Scale = 1 + 0.08 * e, Opacity = 1 - t }, SlideLook.Full with { Scale = 1.12 - 0.12 * e, Opacity = t }, true, 0, false),
            _ => new(SlideLook.Full, SlideLook.Full with { Opacity = t }, true, 0, false)
        };
    }

    private static TransitionFrame Wipe(double dx, double dy, double e, double soft) =>
        new(SlideLook.Full, SlideLook.Full with { Wipe = new WipeMask(dx, dy, e * (1 + soft), soft) }, true, 0, false);

    /// <summary>Opacity of the wipe mask at <paramref name="u"/>, the position (0 … 1) along the wipe direction.</summary>
    public static double WipeAlpha(WipeMask m, double u) => Math.Clamp((m.Position - u) / Math.Max(1e-6, m.Softness), 0, 1);

    /// <summary>Position (0 … 1) of a frame point along the wipe direction (0 = where the wipe starts).</summary>
    public static double WipeCoordinate(WipeMask m, double x, double y) =>
        m.DirX < 0 ? 1 - x : m.DirX > 0 ? x : m.DirY < 0 ? 1 - y : y;

    /// <summary>
    /// Ken Burns for slide <paramref name="index"/> at <paramref name="u"/> (0 … 1 over its whole visible time):
    /// scale and pan in frame fractions, direction and zoom in / out by index.
    /// </summary>
    public static (double Scale, double Dx, double Dy) KenBurns(int index, double u)
    {
        u = Math.Clamp(u, 0, 1);
        var h = (uint)(index * 2246822519u + 374761393u);
        var zoomIn = (h & 1) == 0;
        var angle = (h >> 3) % 360 * Math.PI / 180;
        var scale = zoomIn ? 1.0 + 0.1 * u : 1.1 - 0.1 * u;
        var pan = (u - 0.5) * 0.04;
        return (scale, Math.Cos(angle) * pan, Math.Sin(angle) * pan);
    }
}
