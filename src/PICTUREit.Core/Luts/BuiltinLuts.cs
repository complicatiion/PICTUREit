using PICTUREit.Core.Editing;

namespace PICTUREit.Core.Luts;

/// <summary>
/// Built-in filters, computed at runtime (own work, MIT – no third-party LUT files). Keys are localized in the app ("Filter.Vivid").
/// </summary>
public static class BuiltinLuts
{
    public sealed record Preset(string Key, Func<float, float, float, (float, float, float)> Function)
    {
        /// <summary>Group in the looks list: Natural, Film, Cinema, Mono, Mood, Creative.</summary>
        public string Category { get; init; } = "Natural";
    }

    private static readonly Dictionary<string, string> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Faded"] = "Film", ["Film"] = "Film", ["CrossProcess"] = "Film", ["Vintage"] = "Film", ["Matte"] = "Film", ["Chrome"] = "Film",
        ["Portrait400"] = "Film", ["Slide50"] = "Film", ["Tungsten"] = "Film", ["Expired"] = "Film", ["MonoFilm"] = "Mono",
        ["TealOrange"] = "Cinema", ["BleachBypass"] = "Cinema", ["Cinematic"] = "Cinema", ["Moody"] = "Cinema", ["Night"] = "Cinema",
        ["Blockbuster"] = "Cinema", ["Bleak"] = "Cinema", ["Western"] = "Cinema", ["NightCity"] = "Cinema",
        ["Mono"] = "Mono", ["MonoContrast"] = "Mono", ["MonoCool"] = "Mono", ["MonoWarm"] = "Mono", ["Sepia"] = "Mono", ["Noir"] = "Mono",
        ["Selenium"] = "Mono", ["MonoSoft"] = "Mono",
        ["GoldenHour"] = "Mood", ["Arctic"] = "Mood", ["Pastel"] = "Mood", ["Autumn"] = "Mood", ["Winter"] = "Mood", ["Spring"] = "Mood",
        ["Summer"] = "Mood", ["Dusk"] = "Mood", ["Fog"] = "Mood",
        ["Neon"] = "Creative", ["Infrared"] = "Creative", ["Cyber"] = "Creative", ["Lomo"] = "Creative", ["Bronze"] = "Creative",
        ["Emerald"] = "Creative", ["RosyFade"] = "Creative",
        ["AutoShowroom"] = "Automotive", ["AutoTrack"] = "Automotive", ["AutoMidnight"] = "Automotive", ["AutoShine"] = "Automotive",
        ["AutoPaintPop"] = "Automotive", ["AutoAsphalt"] = "Automotive", ["AutoClassic"] = "Automotive", ["AutoSupercar"] = "Automotive",
        ["AutoDealer"] = "Automotive", ["AutoDesert"] = "Automotive",
        ["SocSunlit"] = "Social", ["SocCoast"] = "Social", ["SocBrunch"] = "Social", ["SocCitylight"] = "Social", ["SocMellow"] = "Social",
        ["SocPeach"] = "Social", ["SocLagoon"] = "Social", ["SocSeventies"] = "Social", ["SocPolar"] = "Social", ["SocBloom"] = "Social",
        ["SocEmber"] = "Social", ["SocHaze"] = "Social", ["SocGritty"] = "Social", ["SocCrisp"] = "Social"
    };

    /// <summary>The category order of the looks list.</summary>
    public static IReadOnlyList<string> CategoryOrder { get; } = ["Natural", "Social", "Automotive", "Film", "Cinema", "Mono", "Mood", "Creative"];

    public static string CategoryOf(string key) => Categories.GetValueOrDefault(key, "Natural");

    public static IReadOnlyList<Preset> All { get; } =
    [
        new("Vivid", (r, g, b) => Saturate(Contrast(r, g, b, 1.12f), 1.35f)),
        new("Warm", (r, g, b) => (C(r * 1.06f + 0.02f), C(g * 1.01f + 0.005f), C(b * 0.90f))),
        new("Cool", (r, g, b) => (C(r * 0.92f), C(g * 1.0f + 0.005f), C(b * 1.07f + 0.02f))),
        new("Calm", (r, g, b) => Saturate(Lift(Contrast(r, g, b, 0.88f), 0.04f), 0.72f)),
        new("Punch", (r, g, b) => Saturate(Contrast(r, g, b, 1.35f), 1.1f)),
        new("Faded", (r, g, b) => Saturate(Lift(Compress(r, g, b, 0.94f), 0.09f), 0.82f)),
        new("Film", Film),
        new("TealOrange", TealOrange),
        new("BleachBypass", Bleach),
        new("CrossProcess", (r, g, b) => (C(SCurve(r, 1.25f)), C(SCurve(g, 1.1f) * 0.97f + 0.02f), C(b * 0.82f + 0.1f))),
        new("Night", (r, g, b) => Saturate((C(r * 0.82f), C(g * 0.9f), C(b * 1.05f + 0.03f)), 0.8f)),
        new("Mono", (r, g, b) => Grey(ColorPipeline.Luma(r, g, b))),
        new("MonoContrast", (r, g, b) => Grey(SCurve(ColorPipeline.Luma(r, g, b), 1.6f))),
        new("MonoCool", (r, g, b) => Tone(ColorPipeline.Luma(r, g, b), 0.94f, 0.98f, 1.06f)),
        new("MonoWarm", (r, g, b) => Tone(ColorPipeline.Luma(r, g, b), 1.06f, 1.0f, 0.9f)),
        new("Sepia", Sepia),
        new("Chrome", (r, g, b) => Saturate(Split((C(SCurve(r, 1.12f)), C(SCurve(g, 1.08f)), C(SCurve(b, 1.04f))), 0.02f, -0.01f, -0.02f, -0.02f, 0.0f, 0.02f), 0.85f)),
        new("Portrait", (r, g, b) => Saturate(Lift(Split((r, g, b), 0.035f, 0.015f, -0.02f, 0.0f, 0.005f, 0.015f), 0.025f), 0.92f)),
        new("Velvet", (r, g, b) => Saturate(Contrast(r, g, b, 1.18f), 1.55f)),
        new("Cinematic", (r, g, b) => Saturate(Split(Lift(Contrast(r, g, b, 1.15f), 0.03f), 0.06f, 0.02f, -0.05f, -0.04f, 0.02f, 0.06f), 0.9f)),
        new("Matte", (r, g, b) => Saturate(Compress3(Lift((r, g, b), 0.08f), 0.93f), 0.9f)),
        new("Vintage", (r, g, b) => Saturate(Lift(Split((C(SCurve(r, 0.9f)), C(SCurve(g, 0.95f)), C(b * 0.9f + 0.05f)), 0.05f, 0.03f, -0.04f, 0.02f, 0.03f, 0.02f), 0.06f), 0.75f)),
        new("GoldenHour", (r, g, b) => Saturate((C(r * 1.1f + 0.03f), C(g * 1.03f + 0.015f), C(b * 0.82f)), 1.12f)),
        new("Arctic", (r, g, b) => Saturate(Lift((C(r * 0.9f), C(g * 0.98f + 0.01f), C(b * 1.1f + 0.03f)), 0.03f), 0.8f)),
        new("Neon", (r, g, b) => Saturate(Split(Contrast(r, g, b, 1.2f), 0.06f, -0.04f, 0.08f, -0.03f, 0.04f, 0.1f), 1.45f)),
        new("Moody", (r, g, b) => Saturate(Split(Compress3(Contrast(r, g, b, 1.1f), 0.9f), 0.0f, 0.01f, 0.03f, 0.02f, 0.0f, -0.03f), 0.7f)),
        new("Pastel", (r, g, b) => Saturate(Lift(Contrast(r, g, b, 0.8f), 0.12f), 0.7f)),
        new("Infrared", (r, g, b) => Saturate((C(g * 0.9f + r * 0.2f), C(r * 0.8f + 0.1f), C(b * 0.9f)), 1.1f)),
        new("Noir", (r, g, b) => Grey(SCurve(Math.Max(0, ColorPipeline.Luma(r, g, b) * 1.05f - 0.03f), 2.1f))),
        new("Selenium", (r, g, b) => Tone(SCurve(ColorPipeline.Luma(r, g, b), 1.3f), 1.02f, 0.97f, 1.04f)),

        // 0.0.6: more looks (own formulas; film names are descriptive, no brands).
        new("Natural", (r, g, b) => Saturate(Contrast(r, g, b, 1.06f), 1.06f)),
        new("Bright", (r, g, b) => Saturate(Lift((C(MathF.Pow(r, 0.85f)), C(MathF.Pow(g, 0.85f)), C(MathF.Pow(b, 0.85f))), 0.02f), 1.04f)),
        new("Soft", (r, g, b) => Saturate(Lift(Contrast(r, g, b, 0.9f), 0.03f), 0.95f)),
        new("Clean", (r, g, b) => Saturate((C(SCurve(r, 1.08f) * 0.98f), C(SCurve(g, 1.08f)), C(SCurve(b, 1.08f) * 1.02f + 0.01f)), 1.02f)),
        new("Portrait400", (r, g, b) => Saturate(Lift(Split((C(SCurve(r, 0.95f)), C(SCurve(g, 0.95f)), C(SCurve(b, 0.92f))), 0.04f, 0.02f, -0.02f, -0.01f, 0.01f, 0.02f), 0.04f), 0.85f)),
        new("Slide50", (r, g, b) => Saturate(Split((C(SCurve(r, 1.3f)), C(SCurve(g, 1.28f)), C(SCurve(b, 1.25f))), 0.0f, 0.0f, -0.01f, -0.02f, 0.0f, 0.04f), 1.4f)),
        new("Tungsten", (r, g, b) => Saturate(Split((C(r * 0.9f), C(g * 0.97f + 0.01f), C(b * 1.08f + 0.04f)), 0.03f, 0.01f, 0.0f, -0.02f, 0.01f, 0.04f), 0.85f)),
        new("Expired", (r, g, b) => Saturate(Lift(Split((C(SCurve(r, 0.85f)), C(SCurve(g, 0.9f) + 0.02f), C(b * 0.85f + 0.06f)), 0.04f, 0.04f, -0.03f, 0.0f, 0.03f, 0.0f), 0.07f), 0.7f)),
        new("MonoFilm", (r, g, b) => Grey(Lift((SCurve(ColorPipeline.Luma(r, g, b), 1.25f), 0f, 0f), 0.04f).Item1)),
        new("MonoSoft", (r, g, b) => Grey(0.06f + SCurve(ColorPipeline.Luma(r, g, b), 0.8f) * 0.9f)),
        new("Blockbuster", (r, g, b) => Saturate(Split(Contrast(r, g, b, 1.2f), 0.09f, 0.03f, -0.08f, -0.06f, 0.03f, 0.09f), 1.05f)),
        new("Bleak", (r, g, b) => Saturate(Split(Contrast(r, g, b, 1.1f), -0.01f, 0.01f, 0.0f, -0.02f, 0.02f, 0.01f), 0.5f)),
        new("Western", (r, g, b) => Saturate(Lift(Split((C(r * 1.05f + 0.03f), C(g * 1.0f + 0.02f), C(b * 0.82f)), 0.03f, 0.02f, -0.03f, 0.03f, 0.01f, -0.02f), 0.05f), 0.75f)),
        new("NightCity", (r, g, b) => Saturate(Split(Contrast(r, g, b, 1.15f), 0.07f, 0.03f, -0.03f, -0.04f, 0.0f, 0.08f), 1.1f)),
        new("Autumn", Autumn),
        new("Winter", (r, g, b) => Saturate(Lift((C(r * 0.95f + 0.02f), C(g * 0.98f + 0.03f), C(b * 1.04f + 0.05f)), 0.04f), 0.65f)),
        new("Spring", (r, g, b) => Saturate(Lift((C(r * 1.0f + 0.01f), C(g * 1.05f + 0.02f), C(b * 0.98f + 0.02f)), 0.03f), 1.15f)),
        new("Summer", (r, g, b) => Saturate((C(SCurve(r, 1.1f) * 1.04f + 0.02f), C(SCurve(g, 1.08f) * 1.01f + 0.01f), C(SCurve(b, 1.05f) * 0.94f)), 1.2f)),
        new("Dusk", (r, g, b) => Saturate(Split((r, g, b), 0.06f, 0.02f, -0.03f, 0.02f, -0.02f, 0.06f), 1.0f)),
        new("Fog", (r, g, b) => Saturate(Lift(Contrast(r, g, b, 0.75f), 0.12f), 0.6f)),
        new("Cyber", (r, g, b) => Saturate(Split(Contrast(r, g, b, 1.15f), 0.08f, -0.05f, 0.1f, -0.06f, 0.05f, 0.1f), 1.3f)),
        new("Lomo", (r, g, b) => Saturate((C(SCurve(r, 1.6f)), C(SCurve(g, 1.5f)), C(SCurve(b, 1.3f) * 0.9f + 0.05f)), 1.35f)),
        new("Bronze", (r, g, b) => Saturate(Tone(SCurve(ColorPipeline.Luma(r, g, b), 1.2f), 1.1f, 0.96f, 0.78f), 1.0f)),
        new("Emerald", (r, g, b) => Saturate(Split((r, g, b), -0.03f, 0.04f, 0.01f, -0.04f, 0.05f, 0.03f), 1.1f)),
        new("RosyFade", (r, g, b) => Saturate(Lift(Split((r, g, b), 0.05f, 0.0f, 0.03f, 0.04f, 0.0f, 0.03f), 0.08f), 0.8f)),

        // 0.0.7: automotive (paint, chrome, asphalt).
        new("AutoShowroom", (r, g, b) => Saturate(Split((C(SCurve(r, 1.2f)), C(SCurve(g, 1.2f)), C(SCurve(b, 1.2f))), -0.01f, 0.0f, 0.02f, -0.01f, 0.0f, 0.01f), 0.95f)),
        new("AutoTrack", (r, g, b) => Saturate((C(SCurve(r, 1.25f) * 1.03f), C(SCurve(g, 1.2f)), C(SCurve(b, 1.15f) * 0.97f)), 1.25f)),
        new("AutoMidnight", (r, g, b) => Saturate(Split(Compress3(Contrast(r, g, b, 1.15f), 0.92f), 0.02f, 0.02f, 0.05f, -0.04f, 0.02f, 0.07f), 0.9f)),
        new("AutoShine", (r, g, b) => Saturate((C(SCurve(r, 1.35f)), C(SCurve(g, 1.35f)), C(SCurve(b, 1.35f))), 1.05f)),
        new("AutoPaintPop", AutoPaintPop),
        new("AutoAsphalt", (r, g, b) => Saturate(Split((C(SCurve(r, 1.3f) * 0.97f), C(SCurve(g, 1.3f) * 0.98f), C(SCurve(b, 1.3f))), 0.0f, 0.0f, 0.0f, -0.03f, -0.02f, 0.0f), 0.8f)),
        new("AutoClassic", (r, g, b) => Saturate(Lift(Split((C(SCurve(r, 0.95f)), C(SCurve(g, 0.95f)), C(b * 0.9f + 0.03f)), 0.05f, 0.03f, -0.03f, 0.01f, 0.01f, 0.0f), 0.05f), 0.8f)),
        new("AutoSupercar", (r, g, b) => Saturate(Split(Contrast(r, g, b, 1.3f), 0.04f, 0.0f, -0.03f, -0.03f, 0.01f, 0.05f), 1.35f)),
        new("AutoDealer", (r, g, b) => Saturate(Lift((C(MathF.Pow(r, 0.9f)), C(MathF.Pow(g, 0.9f)), C(MathF.Pow(b, 0.88f))), 0.02f), 1.08f)),
        new("AutoDesert", (r, g, b) => Saturate((C(SCurve(r, 1.1f) * 1.06f + 0.03f), C(SCurve(g, 1.1f) * 1.0f + 0.015f), C(SCurve(b, 1.05f) * 0.85f)), 1.1f)),

        // 0.0.8: social-media style looks (own formulas and own names)
        new("SocSunlit", (r, g, b) => Saturate(Lift((C(r * 1.06f + 0.02f), C(g * 1.03f + 0.01f), C(b * 0.94f)), 0.03f), 1.12f)),
        new("SocCoast", (r, g, b) => Saturate(Split(Contrast(r, g, b, 1.08f), -0.02f, 0.01f, 0.04f, 0.02f, 0.01f, -0.01f), 1.1f)),
        new("SocBrunch", (r, g, b) => Saturate(Lift(Split((r, g, b), 0.04f, 0.02f, -0.02f, 0.02f, 0.01f, 0.0f), 0.05f), 0.95f)),
        new("SocCitylight", (r, g, b) => Saturate(Split(Contrast(r, g, b, 1.18f), 0.03f, 0.0f, -0.03f, -0.03f, 0.0f, 0.04f), 1.05f)),
        new("SocMellow", (r, g, b) => Saturate(Lift(Contrast(r, g, b, 0.9f), 0.06f), 0.85f)),
        new("SocPeach", (r, g, b) => Saturate(Lift((C(r * 1.05f + 0.03f), C(g * 1.0f + 0.02f), C(b * 0.97f + 0.02f)), 0.04f), 1.0f)),
        new("SocLagoon", (r, g, b) => Saturate((C(r * 0.94f), C(g * 1.03f + 0.01f), C(b * 1.06f + 0.02f)), 1.15f)),
        new("SocSeventies", (r, g, b) => Saturate(Lift(Split((C(SCurve(r, 0.92f)), C(SCurve(g, 0.95f)), C(b * 0.85f + 0.06f)), 0.06f, 0.03f, -0.05f, 0.03f, 0.02f, -0.02f), 0.07f), 0.8f)),
        new("SocPolar", (r, g, b) => Saturate(Lift((C(r * 0.95f + 0.02f), C(g * 0.99f + 0.02f), C(b * 1.04f + 0.04f)), 0.05f), 0.7f)),
        new("SocBloom", (r, g, b) => Saturate(Lift(Split((r, g, b), 0.05f, 0.0f, 0.03f, 0.03f, 0.0f, 0.03f), 0.06f), 1.05f)),
        new("SocEmber", (r, g, b) => Saturate((C(SCurve(r, 1.15f) * 1.08f + 0.02f), C(SCurve(g, 1.1f) * 0.98f), C(SCurve(b, 1.1f) * 0.85f)), 1.05f)),
        new("SocHaze", (r, g, b) => Saturate(Lift(Compress3(Contrast(r, g, b, 0.85f), 0.95f), 0.1f), 0.8f)),
        new("SocGritty", (r, g, b) => Saturate((C(SCurve(r, 1.45f)), C(SCurve(g, 1.45f)), C(SCurve(b, 1.4f))), 0.55f)),
        new("SocCrisp", (r, g, b) => Saturate(Contrast(r, g, b, 1.15f), 1.18f))
    ];

    private static (float, float, float) AutoPaintPop(float r, float g, float b)
    {
        // Saturated paint gets more saturation, greys (asphalt, sky haze, chrome) stay neutral.
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var sat = max <= 0 ? 0 : (max - min) / max;
        var boost = 1 + 0.6f * Math.Clamp((sat - 0.15f) / 0.5f, 0, 1);
        return Saturate(Contrast(r, g, b, 1.1f), boost);
    }

    private static (float, float, float) Autumn(float r, float g, float b)
    {
        // Greens towards yellow-orange, warmer highlights.
        var gToY = Math.Max(0, g - Math.Max(r, b)) * 0.6f;
        return Saturate((C(r + gToY * 0.8f + 0.02f), C(g - gToY * 0.2f), C(b * 0.9f)), 1.15f);
    }

    public static Preset? Find(string key) => All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    public static Lut3D Build(Preset preset, int size = EditRenderer.LutSize) =>
        Lut3D.FromFunction(size, (r, g, b) => preset.Function(r, g, b));

    private static float C(float v) => ColorPipeline.Clamp(v);

    private static (float, float, float) Grey(float l) => (C(l), C(l), C(l));

    private static (float, float, float) Tone(float l, float r, float g, float b) => (C(l * r), C(l * g), C(l * b));

    private static float SCurve(float v, float strength)
    {
        // Sigmoid around 0.5, normalized so that 0 → 0 and 1 → 1.
        float S(float x) => 1f / (1f + MathF.Exp(-strength * 4f * (x - 0.5f)));
        var lo = S(0);
        var hi = S(1);
        return (S(v) - lo) / (hi - lo);
    }

    private static (float, float, float) Contrast(float r, float g, float b, float k) =>
        (C(0.5f + (r - 0.5f) * k), C(0.5f + (g - 0.5f) * k), C(0.5f + (b - 0.5f) * k));

    private static (float, float, float) Saturate((float R, float G, float B) c, float s)
    {
        var l = ColorPipeline.Luma(c.R, c.G, c.B);
        return (C(l + (c.R - l) * s), C(l + (c.G - l) * s), C(l + (c.B - l) * s));
    }

    private static (float, float, float) Lift((float R, float G, float B) c, float amount) =>
        (C(amount + c.R * (1 - amount)), C(amount + c.G * (1 - amount)), C(amount + c.B * (1 - amount)));

    private static (float, float, float) Compress(float r, float g, float b, float white) => (r * white, g * white, b * white);

    private static (float, float, float) Compress3((float R, float G, float B) c, float white) => (c.R * white, c.G * white, c.B * white);

    /// <summary>Split toning: tint highlights (hr, hg, hb) and shadows (sr, sg, sb) separately.</summary>
    private static (float, float, float) Split((float R, float G, float B) c, float hr, float hg, float hb, float sr, float sg, float sb)
    {
        var l = ColorPipeline.Luma(c.R, c.G, c.B);
        var hi = l * l;
        var lo = (1 - l) * (1 - l);
        return (C(c.R + hr * hi + sr * lo), C(c.G + hg * hi + sg * lo), C(c.B + hb * hi + sb * lo));
    }

    private static (float, float, float) Film(float r, float g, float b)
    {
        // Soft curve, warm highlights, slightly green-cyan shadows, a little less saturation.
        var l = ColorPipeline.Luma(r, g, b);
        r = SCurve(r, 1.15f);
        g = SCurve(g, 1.1f);
        b = SCurve(b, 1.05f);
        var shadow = (1 - l) * (1 - l);
        var highlight = l * l;
        return Saturate((C(r + 0.05f * highlight - 0.02f * shadow), C(g + 0.015f * shadow + 0.02f * highlight), C(b + 0.03f * shadow - 0.04f * highlight)), 0.88f);
    }

    private static (float, float, float) TealOrange(float r, float g, float b)
    {
        var l = ColorPipeline.Luma(r, g, b);
        var shadow = MathF.Pow(1 - l, 2);
        var highlight = MathF.Pow(l, 1.5f);
        return Contrast(
            C(r - 0.06f * shadow + 0.08f * highlight),
            C(g + 0.02f * shadow + 0.02f * highlight),
            C(b + 0.08f * shadow - 0.08f * highlight),
            1.08f);
    }

    private static (float, float, float) Bleach(float r, float g, float b)
    {
        var l = ColorPipeline.Luma(r, g, b);
        // Overlay of the luminance over the color, then desaturate.
        float Overlay(float c) => l < 0.5f ? 2 * c * l : 1 - 2 * (1 - c) * (1 - l);
        return Saturate((C(r * 0.4f + Overlay(r) * 0.6f), C(g * 0.4f + Overlay(g) * 0.6f), C(b * 0.4f + Overlay(b) * 0.6f)), 0.55f);
    }

    private static (float, float, float) Sepia(float r, float g, float b) =>
        (C(0.393f * r + 0.769f * g + 0.189f * b), C(0.349f * r + 0.686f * g + 0.168f * b), C(0.272f * r + 0.534f * g + 0.131f * b));
}
