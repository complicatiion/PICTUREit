using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using PICTUREit.Core.Storage;

namespace PICTUREit.Core.Settings;

/// <summary>Source of administrator policies (registry on Windows).</summary>
public interface IPolicySource
{
    /// <summary>Setting name → value (string, int, bool). Unknown names are ignored.</summary>
    IReadOnlyDictionary<string, object> Read();
}

/// <summary>
/// Settings in layers, each later layer wins:
/// built-in defaults → machine defaults.json (%ProgramData%, setup "for all users") → user defaults.json (setup "just for me")
/// → settings.json of the user → policies (locked, cannot be changed in the app).
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly Dictionary<string, PropertyInfo> Properties = typeof(AppSettings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() is null)
        .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    private readonly AppPaths _paths;
    private readonly IPolicySource? _policies;

    public SettingsStore(AppPaths paths, IPolicySource? policies = null)
    {
        _paths = paths;
        _policies = policies;
    }

    /// <summary>Names of all settings (= policy value names).</summary>
    public static IReadOnlyCollection<string> Names => Properties.Keys;

    /// <summary>
    /// Converts a settings file of an older layout to the current one. Files without "SchemaVersion" come from
    /// 0.0.1 – 0.0.3 (schema 0): "Language": "System" meant automatic and becomes null (= Auto).
    /// </summary>
    private static JsonObject? Migrate(JsonObject? user)
    {
        if (user is null)
        {
            return null;
        }

        var schema = user.TryGetPropertyValue("SchemaVersion", out var v) && v is JsonValue value && value.TryGetValue<int>(out var n) ? n : 0;
        // Schema 2 (0.1.1): hints are off by default – the old default "on" of earlier files is moved once.
        if (schema < 2 && user.TryGetPropertyValue("ShowHints", out var hints) && hints is JsonValue hv && hv.TryGetValue<bool>(out var on) && on)
        {
            user["ShowHints"] = false;
        }

        if (schema < 1 && user.TryGetPropertyValue("Language", out var language) &&
            language?.GetValueKind() == JsonValueKind.String && language.GetValue<string>() is "System" or "system" or "auto")
        {
            user["Language"] = null;
        }

        user["SchemaVersion"] = AppSettings.CurrentSchema;
        return user;
    }

    public AppSettings Load()
    {
        var merged = JsonSerializer.SerializeToNode(new AppSettings(), Json)!.AsObject();
        Merge(merged, ReadObject(_paths.MachineDefaultsFile));
        Merge(merged, ReadObject(_paths.UserDefaultsFile));
        Merge(merged, Migrate(ReadObject(_paths.UserSettingsFile)));

        var locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_policies is not null)
        {
            IReadOnlyDictionary<string, object> policy;
            try
            {
                policy = _policies.Read();
            }
            catch (Exception caught)
            {
                PICTUREit.Core.Diagnostics.Log.Debug("SettingsStore:90", caught);
                policy = new Dictionary<string, object>();
            }

            foreach (var (name, value) in policy)
            {
                if (!Properties.TryGetValue(name, out var property) || ToNode(value, property.PropertyType) is not { } node)
                {
                    continue;
                }

                merged[property.Name] = node;
                locked.Add(property.Name);
            }
        }

        AppSettings settings;
        try
        {
            settings = merged.Deserialize<AppSettings>(Json) ?? new AppSettings();
        }
        catch (JsonException)
        {
            settings = new AppSettings();
        }

        Sanitize(settings);
        settings.Locked = locked;
        return settings;
    }

    /// <summary>Writes the user's settings (locked values are left out so a lifted policy restores the user's choice).</summary>
    public void Save(AppSettings settings)
    {
        // A second window (own process, "new window") may save at the same time: one read-merge-write at a time.
        Directory.CreateDirectory(_paths.UserData);
        using var fileLock = Files.FileLock.Acquire(_paths.UserSettingsFile);
        var node = JsonSerializer.SerializeToNode(settings, Json)!.AsObject();
        var previous = ReadObject(_paths.UserSettingsFile);
        foreach (var name in settings.Locked)
        {
            if (Properties.TryGetValue(name, out var property))
            {
                if (previous?[property.Name] is { } kept)
                {
                    node[property.Name] = kept.DeepClone();
                }
                else
                {
                    node.Remove(property.Name);
                }
            }
        }

        Directory.CreateDirectory(_paths.UserData);
        var text = node.ToJsonString(Json);
        var temp = _paths.UserSettingsFile + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, _paths.UserSettingsFile, overwrite: true);
    }

    /// <summary>Clamps values that came from files or policies into their valid range.</summary>
    internal static void Sanitize(AppSettings s)
    {
        s.Theme = s.Theme switch
        {
            _ when string.Equals(s.Theme, ThemeModes.Light, StringComparison.OrdinalIgnoreCase) => ThemeModes.Light,
            _ when string.Equals(s.Theme, ThemeModes.System, StringComparison.OrdinalIgnoreCase) => ThemeModes.System,
            _ when string.Equals(s.Theme, ThemeModes.MicaDark, StringComparison.OrdinalIgnoreCase) => ThemeModes.MicaDark,
            _ when string.Equals(s.Theme, ThemeModes.MicaLight, StringComparison.OrdinalIgnoreCase) => ThemeModes.MicaLight,
            _ => ThemeModes.Dark
        };
        s.MouseWheel = string.Equals(s.MouseWheel, WheelModes.Zoom, StringComparison.OrdinalIgnoreCase) ? WheelModes.Zoom : WheelModes.Navigate;
        s.HardwareAcceleration = string.Equals(s.HardwareAcceleration, HardwareModes.Off, StringComparison.OrdinalIgnoreCase)
            ? HardwareModes.Off
            : HardwareModes.Auto;
        s.SortMode = s.SortMode switch
        {
            _ when string.Equals(s.SortMode, SortModes.Date, StringComparison.OrdinalIgnoreCase) => SortModes.Date,
            _ when string.Equals(s.SortMode, SortModes.Size, StringComparison.OrdinalIgnoreCase) => SortModes.Size,
            _ when string.Equals(s.SortMode, SortModes.Type, StringComparison.OrdinalIgnoreCase) => SortModes.Type,
            _ => SortModes.Name
        };
        if (string.Equals(s.Language, "auto", StringComparison.OrdinalIgnoreCase) || string.Equals(s.Language, "system", StringComparison.OrdinalIgnoreCase))
        {
            s.Language = null; // automatic = Windows display language
        }
        else if (s.Language is not null && s.Language is not ("en" or "de"))
        {
            s.Language = s.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? "de" : "en";
        }

        s.CheckerSize = Math.Clamp(s.CheckerSize, 4, 64);
        s.PixelatedZoomThreshold = Math.Clamp(s.PixelatedZoomThreshold, 0, 3200);
        s.GalleryTileSize = Math.Clamp(s.GalleryTileSize, 96, 320);
        s.JpegQuality = Math.Clamp(s.JpegQuality, 1, 100);
        s.WebpQuality = Math.Clamp(s.WebpQuality, 1, 100);
        s.CacheLimitMB = Math.Clamp(s.CacheLimitMB, 0, 100_000);
        s.LastFilterStrength = Math.Clamp(s.LastFilterStrength, 0, 100);
        s.WindowWidth = double.IsFinite(s.WindowWidth) && s.WindowWidth >= 640 ? Math.Min(s.WindowWidth, 20000) : 0;
        s.WindowHeight = double.IsFinite(s.WindowHeight) && s.WindowHeight >= 420 ? Math.Min(s.WindowHeight, 20000) : 0;
        s.HdrExposure = double.IsFinite(s.HdrExposure) ? Math.Clamp(s.HdrExposure, -10, 10) : 0;
        s.SlideDuration = double.IsFinite(s.SlideDuration) ? Math.Clamp(s.SlideDuration, Slideshow.SlideshowOptions.MinDuration, Slideshow.SlideshowOptions.MaxDuration) : 4;
        s.SlideTransitionDuration = double.IsFinite(s.SlideTransitionDuration)
            ? Math.Clamp(s.SlideTransitionDuration, Slideshow.SlideshowOptions.MinTransition, Slideshow.SlideshowOptions.MaxTransition) : 0.8;
        if (!Enum.TryParse<Slideshow.SlideTransition>(s.SlideTransition, true, out _))
        {
            s.SlideTransition = nameof(Slideshow.SlideTransition.Crossfade);
        }

        s.SlideBackground = string.Equals(s.SlideBackground, "Blurred", StringComparison.OrdinalIgnoreCase) ? "Blurred" : "Black";
        if (Files.CopyNaming.Validate(s.CopySuffix) != Files.SuffixProblem.None)
        {
            s.CopySuffix = "_copy";
        }
    }

    private static void Merge(JsonObject target, JsonObject? layer)
    {
        if (layer is null)
        {
            return;
        }

        foreach (var (key, value) in layer)
        {
            if (Properties.TryGetValue(key, out var property) && value is not null)
            {
                target[property.Name] = value.DeepClone();
            }
        }
    }

    private static JsonObject? ReadObject(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            return JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            }) as JsonObject;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("SettingsStore:230", caught);
            // A broken file must never stop the app: that layer is skipped.
            return null;
        }
    }

    /// <summary>Converts a registry value (REG_SZ / REG_DWORD) into the JSON type of the setting.</summary>
    internal static JsonNode? ToNode(object value, Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        try
        {
            if (type == typeof(bool))
            {
                return value switch
                {
                    bool b => JsonValue.Create(b),
                    int i => JsonValue.Create(i != 0),
                    long l => JsonValue.Create(l != 0),
                    string s when bool.TryParse(s, out var b) => JsonValue.Create(b),
                    string s when int.TryParse(s, out var i) => JsonValue.Create(i != 0),
                    _ => null
                };
            }

            if (type == typeof(int))
            {
                return value switch
                {
                    int i => JsonValue.Create(i),
                    long l => JsonValue.Create((int)Math.Clamp(l, int.MinValue, int.MaxValue)),
                    string s when int.TryParse(s, out var i) => JsonValue.Create(i),
                    _ => null
                };
            }

            if (type == typeof(double))
            {
                return value switch
                {
                    int i => JsonValue.Create((double)i),
                    long l => JsonValue.Create((double)l),
                    string s when double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) => JsonValue.Create(d),
                    _ => null
                };
            }

            if (type == typeof(string))
            {
                return JsonValue.Create(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("SettingsStore:283", caught);
        }

        return null;
    }
}
