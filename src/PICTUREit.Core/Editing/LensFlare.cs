namespace PICTUREit.Core.Editing;

public enum RayStyle { Needles, Wedges, Star }

public enum StreakStyle { Single, Double, Lines }

public enum StreakColor { Light, Blue, Warm }

public enum GhostShape { Mixed, Circle, Oval, Hexagon, Octagon, Ring }

public enum GhostFill { Filled, Edge, Hollow }

public enum GhostColor { Colorful, Tinted, Mono }

public enum DirtKind { Smudges, Dust, Fingerprint, Scratches }

/// <summary>
/// Lens flare built from parts: light (glow and core), iris ring, rays, streak, reflections (ghosts), lens dirt and rain
/// drops. Positions in fractions of the (cropped) picture; sizes relative to its longer side. Every part has an intensity –
/// 0 switches it off.
/// </summary>
public sealed record LensFlare
{
    /// <summary>Preset id; null = no flare.</summary>
    public string? PresetId { get; init; }

    /// <summary>Layer name (null = preset name).</summary>
    public string? Name { get; init; }

    /// <summary>Layer shown; hidden layers stay in the state but are not drawn.</summary>
    public bool Visible { get; init; } = true;

    public double X { get; init; } = 0.25;
    public double Y { get; init; } = 0.25;

    /// <summary>Pattern of rays, ghosts, dirt and drops (another seed = another lens).</summary>
    public int Seed { get; init; } = 7;

    /// <summary>The subject mask (Areas tab) covers the flare: light behind the car.</summary>
    public bool BehindSubject { get; init; }

    // ------------------------------------------------------------------ light
    /// <summary>Overall brightness 0 … 100.</summary>
    public int Intensity { get; init; } = 80;

    /// <summary>Size of the whole flare 10 … 200 (%).</summary>
    public int Size { get; init; } = 100;

    /// <summary>Colour temperature −100 (blue) … 100 (orange).</summary>
    public int Warmth { get; init; }

    /// <summary>Tint hue 0 … 359 and its strength 0 … 100.</summary>
    public int TintHue { get; init; } = 300;
    public int TintAmount { get; init; }

    /// <summary>Glow around the source 0 … 100 and the bright core size 10 … 300 (%).</summary>
    public int Glow { get; init; } = 100;
    public int CoreSize { get; init; } = 100;

    // ------------------------------------------------------------------ iris ring
    public int Ring { get; init; } = 40;
    public int RingRadius { get; init; } = 100;
    public int RingWidth { get; init; } = 20;
    public int RingRainbow { get; init; } = 60;
    public int RingBlur { get; init; } = 30;

    // ------------------------------------------------------------------ rays
    public int Rays { get; init; } = 50;
    public int RayCount { get; init; } = 14;
    public int RayLength { get; init; } = 100;
    public int RayThickness { get; init; } = 100;
    public int RayRandom { get; init; } = 50;
    public int RayBlur { get; init; } = 10;
    public RayStyle RayStyle { get; init; } = RayStyle.Wedges;

    /// <summary>Turn of the rays in degrees.</summary>
    public double Rotation { get; init; }

    // ------------------------------------------------------------------ streak
    public int Streak { get; init; }
    public int StreakLength { get; init; } = 100;
    public int StreakThickness { get; init; } = 100;
    public int StreakBlur { get; init; } = 20;

    /// <summary>Direction of the streak in degrees (0 = horizontal), independent of the rays.</summary>
    public double StreakAngle { get; init; }
    public StreakStyle StreakStyle { get; init; } = StreakStyle.Single;
    public StreakColor StreakColor { get; init; } = StreakColor.Light;

    // ------------------------------------------------------------------ reflections
    public int Ghosts { get; init; } = 6;
    public int GhostIntensity { get; init; } = 50;
    public int GhostSizeMin { get; init; } = 15;
    public int GhostSizeMax { get; init; } = 70;

    /// <summary>Spread along the axis 20 … 200 (%).</summary>
    public int GhostSpread { get; init; } = 100;
    public int GhostBlur { get; init; } = 10;

    /// <summary>Colour fringe at the edge of the reflections 0 … 100.</summary>
    public int GhostFringe { get; init; } = 30;
    public GhostShape GhostShape { get; init; } = GhostShape.Mixed;

    /// <summary>Height of oval reflections 20 … 100 (%), turned along the axis.</summary>
    public int GhostAspect { get; init; } = 60;
    public GhostFill GhostFill { get; init; } = GhostFill.Filled;
    public GhostColor GhostColor { get; init; } = GhostColor.Colorful;

    /// <summary>Own axis point (reflections run from the light towards it); off = image centre.</summary>
    public bool UseAxis { get; init; }
    public double AxisX { get; init; } = 0.5;
    public double AxisY { get; init; } = 0.5;

    // ------------------------------------------------------------------ lens dirt
    public int Dirt { get; init; }
    public int DirtBlur { get; init; } = 30;

    /// <summary>Frayed, irregular edges (structure) 0 … 100.</summary>
    public int DirtGrunge { get; init; } = 40;

    /// <summary>Size 20 … 200 (%) and density 20 … 200 (%) of the spots.</summary>
    public int DirtScale { get; init; } = 100;
    public int DirtDensity { get; init; } = 100;
    public DirtKind DirtKind { get; init; } = DirtKind.Smudges;

    /// <summary>Dirt only where the flare light falls (otherwise faintly everywhere).</summary>
    public bool DirtLightOnly { get; init; } = true;

    // ------------------------------------------------------------------ rain drops
    public int Rain { get; init; }
    public int RainSize { get; init; } = 100;
    public int RainVariation { get; init; } = 60;
    public int RainBlur { get; init; } = 20;
    public int RainRefraction { get; init; } = 60;
    public int RainHighlight { get; init; } = 60;

    /// <summary>Running traces below some drops 0 … 100.</summary>
    public int RainStreaks { get; init; } = 30;
    public bool RainLightOnly { get; init; }

    public static readonly LensFlare None = new();

    public bool IsNeutral => PresetId is null || Intensity <= 0;
}

public sealed record FlarePreset(string Id, LensFlare Values);

/// <summary>Built-in flare presets (own designs, no external textures).</summary>
public static class FlarePresets
{
    public static readonly IReadOnlyList<FlarePreset> All =
    [
        new("sun", new LensFlare
        {
            PresetId = "sun", Intensity = 85, Size = 110, Warmth = 45, Ring = 40, Rays = 70, RayCount = 16, RayStyle = RayStyle.Wedges,
            Streak = 15, StreakLength = 60, Ghosts = 7, GhostShape = GhostShape.Mixed, Dirt = 25, Seed = 7
        }),
        new("anamorphic", new LensFlare
        {
            PresetId = "anamorphic", Intensity = 80, Size = 90, Warmth = -70, Ring = 0, Rays = 0, Streak = 95, StreakLength = 180,
            StreakThickness = 70, StreakBlur = 30, StreakColor = StreakColor.Blue, Ghosts = 4, GhostShape = GhostShape.Oval, GhostAspect = 45,
            GhostColor = GhostColor.Tinted, Seed = 3
        }),
        new("headlight", new LensFlare
        {
            PresetId = "headlight", Intensity = 80, Size = 60, Warmth = -20, Glow = 90, CoreSize = 140, Ring = 15, RingRainbow = 20,
            Rays = 0, Streak = 85, StreakLength = 55, StreakThickness = 160, StreakBlur = 35, Ghosts = 3, GhostShape = GhostShape.Oval,
            GhostAspect = 55, GhostIntensity = 40, Seed = 11
        }),
        new("soft", new LensFlare
        {
            PresetId = "soft", Intensity = 65, Size = 160, Warmth = 60, Glow = 100, Ring = 30, RingBlur = 70, Rays = 0, Ghosts = 5,
            GhostBlur = 60, GhostShape = GhostShape.Circle, Dirt = 35, DirtBlur = 60, Seed = 5
        }),
        new("spark", new LensFlare
        {
            // Glint: four long thin arms, short diagonals, rainbow tinted – no ring, no streak, hardly any reflections.
            PresetId = "spark", Intensity = 95, Size = 70, Warmth = -5, Glow = 35, CoreSize = 60, Ring = 0, Rays = 100, RayCount = 8,
            RayStyle = RayStyle.Star, RayLength = 170, RayThickness = 35, RayRandom = 0, RayBlur = 5, Rotation = 45, Streak = 0, Ghosts = 1,
            GhostIntensity = 25, Seed = 17
        }),
        new("sunset", new LensFlare
        {
            PresetId = "sunset", Intensity = 80, Size = 170, Warmth = 85, TintHue = 20, TintAmount = 30, Glow = 100, Ring = 70, RingRadius = 120,
            RingRainbow = 40, Rays = 20, RayCount = 24, RayBlur = 50, Ghosts = 10, GhostIntensity = 30, GhostBlur = 30, GhostSpread = 140,
            Dirt = 20, Seed = 23
        }),
        new("cinema", new LensFlare
        {
            PresetId = "cinema", Intensity = 85, Size = 80, Warmth = -80, Ring = 10, Rays = 0, Streak = 100, StreakLength = 200,
            StreakThickness = 50, StreakBlur = 15, StreakStyle = StreakStyle.Lines, StreakColor = StreakColor.Blue, Ghosts = 5,
            GhostShape = GhostShape.Oval, GhostAspect = 35, GhostColor = GhostColor.Tinted, GhostFill = GhostFill.Edge, Seed = 29
        }),
        new("vintage", new LensFlare
        {
            PresetId = "vintage", Intensity = 75, Size = 120, Warmth = 25, Ring = 80, RingRainbow = 100, RingWidth = 35, Rays = 25,
            RayStyle = RayStyle.Needles, RayCount = 30, Ghosts = 8, GhostShape = GhostShape.Octagon, GhostFringe = 80, GhostColor = GhostColor.Colorful,
            Dirt = 60, DirtGrunge = 80, DirtKind = DirtKind.Fingerprint, Seed = 31
        }),
        new("star6", new LensFlare
        {
            PresetId = "star6", Intensity = 85, Size = 90, Warmth = 0, Glow = 60, Ring = 20, Rays = 90, RayCount = 6, RayStyle = RayStyle.Star,
            RayLength = 150, RayThickness = 60, RayRandom = 0, RayBlur = 15, Ghosts = 2, GhostIntensity = 30, Seed = 37
        }),
        new("neon", new LensFlare
        {
            PresetId = "neon", Intensity = 85, Size = 100, Warmth = 0, TintHue = 310, TintAmount = 70, Ring = 50, RingRainbow = 0,
            Rays = 40, RayCount = 12, Streak = 60, StreakLength = 120, StreakColor = StreakColor.Blue, Ghosts = 7, GhostColor = GhostColor.Tinted,
            GhostShape = GhostShape.Hexagon, GhostFill = GhostFill.Edge, Seed = 41
        }),
        new("rain", new LensFlare
        {
            PresetId = "rain", Intensity = 75, Size = 80, Warmth = -10, Ring = 20, Rays = 30, RayCount = 10, Streak = 40, StreakLength = 80,
            StreakBlur = 50, Ghosts = 3, GhostIntensity = 30, Rain = 75, RainSize = 150, RainBlur = 15, RainHighlight = 80, RainStreaks = 50, Seed = 43
        })
    ];

    public static LensFlare? Get(string? id) => All.FirstOrDefault(p => p.Id == id)?.Values;
}
