namespace PICTUREit.Core.Looks;

/// <summary>Extended looks: colour work plus image operations that a LUT cannot do.</summary>
public enum StyleKind
{
    None,

    /// <summary>Split toning, e.g. JDM: teal shadows, pink highlights, a little fade.</summary>
    TwoTone,

    /// <summary>The picture in two colours (dark → light).</summary>
    Duotone,

    /// <summary>One hue stays, everything else becomes grey (e.g. the red car).</summary>
    ColorSplash,

    /// <summary>Moves one hue to another (paint colour), optionally only inside the subject mask.</summary>
    PaintShift,

    /// <summary>Red-orange glow around bright lights (cinema film).</summary>
    Halation,

    /// <summary>Teal/magenta, more saturation and glow.</summary>
    Neon,

    /// <summary>Soft, luminous glow over a sharp picture.</summary>
    Orton,

    /// <summary>Horizontal light streaks at bright points.</summary>
    Anamorphic,

    /// <summary>Colour shift, scan lines and noise.</summary>
    Vhs,

    /// <summary>Warm light leaking in from the edge.</summary>
    LightLeak,

    /// <summary>Printed dot raster.</summary>
    Halftone,

    // ---- automotive

    /// <summary>Clean, cool whites, crisp contrast and clarity (car showroom).</summary>
    Showroom,

    /// <summary>Teal shadows, warm/pink lights and a glow around street lights.</summary>
    NightStreet,

    /// <summary>Warm paint colours pop, the sky gets calmer, more contrast.</summary>
    TrackDay,

    /// <summary>Warm low sun from one side, golden highlights.</summary>
    GoldenHourCar,

    /// <summary>The lower part (road) darker and glossier, as after rain.</summary>
    WetAsphalt,

    /// <summary>Crisper bright, neutral areas: chrome, rims, reflections.</summary>
    ChromeBoost,

    /// <summary>Coloured light under the car (needs the subject mask of the Local tab).</summary>
    Underglow,

    // ---- 0.0.8: JDM, light & gradient, motion, classic

    /// <summary>Edges glow in a neon colour over a darker picture (tuning / night).</summary>
    NeonEdge,

    /// <summary>Light leak placed freely: blob, strip or edge, two colours, size, softness, angle (overlay handles).</summary>
    Leak,

    /// <summary>Colour gradient overlay: linear or radial, two colours, blend mode (overlay handles).</summary>
    Gradient,

    /// <summary>Zoom blur towards a focus point; sharp inside the circle.</summary>
    ZoomBlur,

    /// <summary>Zoom blur of the bright parts only: light rays bursting from the focus point.</summary>
    Burst,

    /// <summary>Zoom blur plus dark edges: tunnel vision.</summary>
    Tunnel,

    /// <summary>Directional blur outside a sharp band (speed).</summary>
    SpeedBlur,

    /// <summary>Bright parts are drawn out into streaks along a direction.</summary>
    MotionStreak,

    /// <summary>Gaussian blur outside a focus circle.</summary>
    FocusBlur,

    /// <summary>Rough, dirty texture: blotches, specks, scratches, burnt edges, less colour.</summary>
    Grunge,

    /// <summary>Strong local contrast, less colour (dramatic sky, HDR-like).</summary>
    Dramatic
}

/// <summary>Shapes of <see cref="StyleKind.Leak"/> and <see cref="StyleKind.Gradient"/>.</summary>
public enum StyleShape
{
    /// <summary>Leak: soft blob (ellipse) · gradient: linear.</summary>
    Blob,

    /// <summary>Leak: strip across the picture · gradient: radial.</summary>
    Strip,

    /// <summary>Leak: light from one side (edge).</summary>
    Edge
}

/// <summary>How a gradient or light is mixed into the picture.</summary>
public enum StyleBlend
{
    Screen,
    Overlay,
    SoftLight,
    Multiply,
    Color
}

/// <summary>
/// The selected extended look and its sliders. What <see cref="HueA"/>, <see cref="HueB"/>, <see cref="ParamA"/> and
/// <see cref="ParamB"/> mean depends on <see cref="Kind"/> (see <see cref="StyleLibrary.Labels"/>).
/// </summary>
public sealed record LookStyle
{
    public static readonly LookStyle None = new();

    /// <summary>The preset the look started from (tile selection).</summary>
    public string? PresetId { get; init; }

    public StyleKind Kind { get; init; }

    /// <summary>0 … 100.</summary>
    public int Strength { get; init; } = 100;

    /// <summary>0 … 359 degrees.</summary>
    public int HueA { get; init; }

    public int HueB { get; init; }

    /// <summary>Meaning per kind; 0 … 100 (balance and contrast: −100 … 100).</summary>
    public int ParamA { get; init; }

    public int ParamB { get; init; }

    /// <summary>Only inside the subject mask of the Local tab (paint colour, colour splash).</summary>
    public bool OnlySubject { get; init; }

    /// <summary>Placed looks (light, gradient, motion): centre, size, softness, angle, aspect – same units as the focus area of the Effects tab.</summary>
    public double X { get; init; } = 0.5;

    public double Y { get; init; } = 0.5;

    public double Size { get; init; } = 0.6;

    public double Feather { get; init; } = 0.6;

    public double Angle { get; init; }

    public double Aspect { get; init; } = 0.6;

    public StyleShape Shape { get; init; }

    public StyleBlend Blend { get; init; }

    public bool IsNeutral => Kind == StyleKind.None || Strength <= 0;

    /// <summary>The look has a position (overlay handles in the picture).</summary>
    public bool IsPlaced => StyleLibrary.Placement(Kind, Shape) is not null;

    /// <summary>The placement as a focus area (mask 0 … 1 via <see cref="Editing.Effects.BlurMask"/>).</summary>
    public Editing.Effects? Geometry => StyleLibrary.Placement(Kind, Shape) is { } mode
        ? new Editing.Effects { Blur = 1, BlurMode = mode, FocusX = X, FocusY = Y, FocusSize = Size, FocusFeather = Feather, FocusAngle = Angle, FocusAspect = Aspect }
        : null;
}

/// <summary>Built-in extended looks (own work, MIT).</summary>
public static class StyleLibrary
{
    public sealed record StylePreset(string Id, LookStyle Style)
    {
        /// <summary>Group in the extended looks: TwoTone, Duotone, Jdm, Automotive, Light, Motion, Retro, Classic, Creative.</summary>
        public string Category { get; init; } = "Creative";
    }

    /// <summary>Order of the groups (filter chips / combo box).</summary>
    public static IReadOnlyList<string> CategoryOrder { get; } = ["TwoTone", "Duotone", "Jdm", "Automotive", "Light", "Motion", "Retro", "Classic", "Creative"];

    public static IReadOnlyList<StylePreset> All { get; } =
    [
        // Two-tone (split toning): shadows / highlights
        P("jdm", StyleKind.TwoTone, 85, 185, 330, 0, 25, "TwoTone"),
        P("tokyonight", StyleKind.TwoTone, 90, 225, 295, -20, 10, "TwoTone"),
        P("sunsetdrive", StyleKind.TwoTone, 80, 265, 28, 10, 15, "TwoTone"),
        P("twotonepink", StyleKind.TwoTone, 85, 280, 335, 5, 15, "TwoTone"),
        P("twotonepurple", StyleKind.TwoTone, 85, 250, 290, 0, 15, "TwoTone"),
        P("twotoneblue", StyleKind.TwoTone, 85, 215, 195, -10, 10, "TwoTone"),
        P("twotoneyellow", StyleKind.TwoTone, 80, 220, 50, 10, 10, "TwoTone"),
        P("twotonegreen", StyleKind.TwoTone, 80, 160, 95, 0, 15, "TwoTone"),
        P("twotoneorange", StyleKind.TwoTone, 85, 190, 28, 0, 10, "TwoTone"),
        // Duotone: dark → light
        P("duotoneblue", StyleKind.Duotone, 100, 225, 48, 20, 0, "Duotone"),
        P("duotonepink", StyleKind.Duotone, 100, 275, 340, 10, 0, "Duotone"),
        P("duotonepurple", StyleKind.Duotone, 100, 260, 300, 15, 0, "Duotone"),
        P("duotoneyellow", StyleKind.Duotone, 100, 230, 55, 15, 0, "Duotone"),
        P("duotonegreen", StyleKind.Duotone, 100, 200, 110, 15, 0, "Duotone"),
        P("duotonered", StyleKind.Duotone, 100, 250, 5, 20, 0, "Duotone"),
        // JDM tuning
        P("jdmwangan", StyleKind.NightStreet, 90, 200, 30, -10, 55, "Jdm"),
        P("jdmshutoko", StyleKind.NightStreet, 90, 255, 320, -20, 50, "Jdm"),
        P("jdmtouge", StyleKind.TwoTone, 80, 210, 38, 15, 20, "Jdm"),
        P("jdmkanjo", StyleKind.TwoTone, 85, 165, 75, -5, 15, "Jdm"),
        P("jdmdrift", StyleKind.TwoTone, 75, 20, 45, 10, 35, "Jdm"),
        P("jdmneonedge", StyleKind.NeonEdge, 80, 300, 0, 35, 55, "Jdm"),
        P("jdmneoncyan", StyleKind.NeonEdge, 80, 185, 0, 35, 55, "Jdm"),
        // Automotive
        P("showroom", StyleKind.Showroom, 80, 210, 0, 40, 45, "Automotive"),
        P("nightstreet", StyleKind.NightStreet, 85, 190, 320, 0, 45, "Automotive"),
        P("trackday", StyleKind.TrackDay, 80, 0, 0, 55, 45, "Automotive"),
        P("goldenhourcar", StyleKind.GoldenHourCar, 75, 32, 0, 20, 60, "Automotive"),
        P("wetasphalt", StyleKind.WetAsphalt, 80, 0, 0, 40, 50, "Automotive"),
        P("chromeboost", StyleKind.ChromeBoost, 80, 0, 0, 55, 30, "Automotive"),
        P("underglow", StyleKind.Underglow, 85, 285, 0, 45, 40, "Automotive"),
        // Light & gradient (placed in the picture)
        Placed("leakwarm", StyleKind.Leak, 75, 25, 345, x: 0.08, y: 0.25, size: 0.7, feather: 0.8, angle: 30, aspect: 0.55),
        Placed("leakpink", StyleKind.Leak, 75, 330, 280, x: 0.92, y: 0.2, size: 0.65, feather: 0.85, angle: -35, aspect: 0.5),
        Placed("leakstrip", StyleKind.Leak, 65, 40, 10, x: 0.5, y: 0.35, size: 0.18, feather: 0.9, angle: -20, shape: StyleShape.Strip),
        Placed("leakedge", StyleKind.Leak, 70, 18, 50, x: 0.03, y: 0.5, size: 0.7, feather: 1, angle: 90, shape: StyleShape.Edge),
        P("lightleak", StyleKind.LightLeak, 70, 25, 0, 30, 55, "Light"),
        Placed("gradsunset", StyleKind.Gradient, 55, 285, 30, x: 0.5, y: 0.75, size: 0.9, feather: 1, angle: 0),
        Placed("gradocean", StyleKind.Gradient, 50, 190, 240, x: 0.5, y: 0.7, size: 0.9, feather: 1, angle: 0, blend: StyleBlend.SoftLight),
        Placed("gradpeach", StyleKind.Gradient, 50, 20, 330, x: 0.2, y: 0.8, size: 1.1, feather: 1, angle: 40),
        Placed("gradradial", StyleKind.Gradient, 55, 45, 270, x: 0.5, y: 0.45, size: 0.9, feather: 1, shape: StyleShape.Strip, blend: StyleBlend.Overlay),
        // Motion (placed)
        Placed("zoomblur", StyleKind.ZoomBlur, 60, 0, 0, x: 0.5, y: 0.5, size: 0.35, feather: 0.6),
        Placed("focuszoom", StyleKind.ZoomBlur, 45, 0, 0, x: 0.5, y: 0.5, size: 0.7, feather: 0.4),
        Placed("burst", StyleKind.Burst, 70, 0, 0, 60, 55, x: 0.5, y: 0.45, size: 0.25, feather: 0.6),
        Placed("tunnel", StyleKind.Tunnel, 60, 0, 0, 60, 0, x: 0.5, y: 0.5, size: 0.45, feather: 0.7),
        Placed("speedblur", StyleKind.SpeedBlur, 60, 0, 0, x: 0.5, y: 0.6, size: 0.3, feather: 0.5),
        Placed("motionstreak", StyleKind.MotionStreak, 75, 0, 0, 50, 60, x: 0.5, y: 0.5, size: 0.25, feather: 0.6),
        Placed("focusblur", StyleKind.FocusBlur, 60, 0, 0, x: 0.5, y: 0.5, size: 0.5, feather: 0.6),
        // Retro & film
        P("halation", StyleKind.Halation, 80, 8, 0, 70, 40, "Retro"),
        P("vhs", StyleKind.Vhs, 70, 0, 0, 50, 50, "Retro"),
        P("halftone", StyleKind.Halftone, 100, 0, 0, 0, 30, "Retro"),
        P("anamorphic", StyleKind.Anamorphic, 80, 205, 0, 78, 60, "Retro"),
        // Classic
        P("grunge", StyleKind.Grunge, 80, 0, 0, 55, 45, "Classic"),
        P("grungewarm", StyleKind.Grunge, 70, 30, 0, 40, 60, "Classic"),
        P("dramatic", StyleKind.Dramatic, 75, 0, 0, 60, 45, "Classic"),
        P("orton", StyleKind.Orton, 55, 0, 0, 0, 40, "Classic"),
        // Creative
        P("splashred", StyleKind.ColorSplash, 100, 0, 0, 25, 35, "Creative"),
        P("splashyellow", StyleKind.ColorSplash, 100, 50, 0, 25, 35, "Creative"),
        P("paintshift", StyleKind.PaintShift, 100, 0, 215, 25, 40, "Creative", onlySubject: true),
        P("neon", StyleKind.Neon, 80, 0, 0, 0, 50, "Creative")
    ];

    /// <summary>The automotive presets (own group in the extended looks).</summary>
    public static bool IsAutomotive(StyleKind kind) => kind is >= StyleKind.Showroom and <= StyleKind.Underglow;

    /// <summary>The focus-area geometry a placed look uses (null = not placed).</summary>
    public static Editing.BlurMode? Placement(StyleKind kind, StyleShape shape) => kind switch
    {
        StyleKind.Leak => shape switch
        {
            StyleShape.Strip => Editing.BlurMode.TiltShift,
            StyleShape.Edge => Editing.BlurMode.FocusPlane,
            _ => Editing.BlurMode.Spin
        },
        StyleKind.Gradient => shape == StyleShape.Strip ? Editing.BlurMode.Iris : Editing.BlurMode.FocusPlane,
        StyleKind.ZoomBlur or StyleKind.Burst or StyleKind.Tunnel or StyleKind.FocusBlur => Editing.BlurMode.Iris,
        StyleKind.SpeedBlur or StyleKind.MotionStreak => Editing.BlurMode.TiltShift,
        _ => null
    };

    /// <summary>The kind offers a shape choice (leak: blob/strip/edge, gradient: linear/radial) and a blend mode (gradient).</summary>
    public static bool HasShape(StyleKind kind) => kind is StyleKind.Leak or StyleKind.Gradient;

    public static bool HasBlend(StyleKind kind) => kind == StyleKind.Gradient;

    /// <summary>The placed look rotates (angle slider and knob).</summary>
    public static bool HasAngle(StyleKind kind, StyleShape shape) =>
        Placement(kind, shape) is Editing.BlurMode.TiltShift or Editing.BlurMode.FocusPlane or Editing.BlurMode.Spin;

    /// <summary>The kind needs the subject mask (Local tab) to do anything.</summary>
    public static bool NeedsMask(StyleKind kind) => kind == StyleKind.Underglow;

    public static StylePreset? Find(string? id) => All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Which sliders a kind uses: (hue A, hue B, param A, param B, subject option) as localization keys or null.</summary>
    public static (string? HueA, string? HueB, string? ParamA, string? ParamB, bool Subject) Labels(StyleKind kind) => kind switch
    {
        StyleKind.TwoTone => ("StyleShadows", "StyleHighlights", "StyleBalance", "StyleFade", false),
        StyleKind.Duotone => ("StyleDark", "StyleLight", "StyleContrast", null, false),
        StyleKind.ColorSplash => ("StyleKeepHue", null, "StyleRange", "StyleSoftness", true),
        StyleKind.PaintShift => ("StyleFromHue", "StyleToHue", "StyleRange", "StyleSoftness", true),
        StyleKind.Halation => ("StyleGlowColor", null, "StyleThreshold", "StyleRadius", false),
        StyleKind.Neon => (null, null, null, "StyleGlow", false),
        StyleKind.Orton => (null, null, null, "StyleRadius", false),
        StyleKind.Anamorphic => ("StyleGlowColor", null, "StyleThreshold", "StyleLength", false),
        StyleKind.Vhs => (null, null, "StyleShift", "StyleLines", false),
        StyleKind.LightLeak => ("StyleGlowColor", null, "StylePosition", "StyleSize", false),
        StyleKind.Halftone => (null, null, null, "StyleDotSize", false),
        StyleKind.Showroom => ("StyleTint", null, "StyleCool", "StyleClarity", false),
        StyleKind.NightStreet => ("StyleShadows", "StyleLights", "StyleBalance", "StyleGlow", false),
        StyleKind.TrackDay => (null, null, "StylePaint", "StyleSkyCalm", false),
        StyleKind.GoldenHourCar => ("StyleGlowColor", null, "StylePosition", "StyleSize", false),
        StyleKind.WetAsphalt => (null, null, "StyleRoadHeight", "StyleGloss", false),
        StyleKind.ChromeBoost => (null, null, "StyleThreshold", "StyleRadius", false),
        StyleKind.Underglow => ("StyleGlowColor", null, "StyleSize", "StyleHeight", false),
        StyleKind.NeonEdge => ("StyleGlowColor", null, "StyleThreshold", "StyleGlow", false),
        StyleKind.Leak => ("StyleColorA", "StyleColorB", null, null, false),
        StyleKind.Gradient => ("StyleColorA", "StyleColorB", null, null, false),
        StyleKind.Burst => (null, null, "StyleLength", "StyleThreshold", false),
        StyleKind.Tunnel => (null, null, "StyleDarkness", null, false),
        StyleKind.MotionStreak => (null, null, "StyleLength", "StyleThreshold", false),
        StyleKind.Grunge => ("StyleTint", null, "StyleTexture", "StyleDust", false),
        StyleKind.Dramatic => (null, null, "StyleClarity", "StyleDesaturate", false),
        _ => (null, null, null, null, false)
    };

    /// <summary>ParamA is signed (−100 … 100) for these kinds.</summary>
    public static bool SignedParamA(StyleKind kind) => kind is StyleKind.TwoTone or StyleKind.Duotone or StyleKind.NightStreet;

    private static StylePreset P(string id, StyleKind kind, int strength, int hueA, int hueB, int a, int b, string category, bool onlySubject = false) =>
        new(id, new LookStyle { PresetId = id, Kind = kind, Strength = strength, HueA = hueA, HueB = hueB, ParamA = a, ParamB = b, OnlySubject = onlySubject })
        {
            Category = category
        };

    private static StylePreset Placed(string id, StyleKind kind, int strength, int hueA, int hueB, int a = 0, int b = 0, double x = 0.5, double y = 0.5,
        double size = 0.6, double feather = 0.6, double angle = 0, double aspect = 0.6, StyleShape shape = StyleShape.Blob, StyleBlend blend = StyleBlend.Screen) =>
        new(id, new LookStyle
        {
            PresetId = id, Kind = kind, Strength = strength, HueA = hueA, HueB = hueB, ParamA = a, ParamB = b,
            X = x, Y = y, Size = size, Feather = feather, Angle = angle, Aspect = aspect, Shape = shape, Blend = blend
        })
        {
            Category = kind is StyleKind.Leak or StyleKind.Gradient ? "Light" : "Motion"
        };
}
