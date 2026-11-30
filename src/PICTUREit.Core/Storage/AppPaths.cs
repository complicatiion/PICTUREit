namespace PICTUREit.Core.Storage;

/// <summary>
/// Where PICTUREit keeps its data. Installed: settings and LUTs roam with the user profile (%AppData%), the thumbnail cache stays
/// local (%LocalAppData%, exclude it from UPM/FSLogix sync), machine-wide defaults and shared LUTs come from %ProgramData%
/// (written by the setup or an administrator). Portable (marker file next to the exe): everything in .\data.
/// </summary>
public sealed class AppPaths
{
    public const string AppName = "PICTUREit";
    public const string PortableMarker = "PICTUREit.portable";

    public bool Portable { get; }

    /// <summary>settings.json and the per-user defaults.json of a "just for me" installation.</summary>
    public string UserData { get; }

    /// <summary>The user's own LUT library (*.cube).</summary>
    public string UserLuts { get; }

    /// <summary>Thumbnails and other disposable data (size-limited).</summary>
    public string Cache { get; }

    /// <summary>Machine-wide defaults.json (setup, administrator) and the read-only shared LUT folder.</summary>
    public string MachineData { get; }

    public string MachineLuts => Path.Combine(MachineData, "LUTs");

    public string UserSettingsFile => Path.Combine(UserData, "settings.json");

    /// <summary>Saved batch recipes (one .pirecipe file each).</summary>
    public string Recipes => Path.Combine(UserData, "Recipes");

    public string UserDefaultsFile => Path.Combine(UserData, "defaults.json");

    public string MachineDefaultsFile => Path.Combine(MachineData, "defaults.json");

    public string ThumbnailCache => Path.Combine(Cache, "thumbs");

    public string TempFolder => Path.Combine(Cache, "temp");

    /// <summary>Error log (%LocalAppData%\PICTUREit\Logs, portable: .\data\logs) – local, never roams.</summary>
    public string Logs => Path.Combine(Path.GetDirectoryName(Cache) ?? Cache, Portable ? "logs" : "Logs");

    private AppPaths(bool portable, string userData, string userLuts, string cache, string machineData)
    {
        Portable = portable;
        UserData = userData;
        UserLuts = userLuts;
        Cache = cache;
        MachineData = machineData;
    }

    /// <summary>Paths for the running app (portable when the marker file sits next to the executable).</summary>
    public static AppPaths Detect(string? appDirectory = null)
    {
        appDirectory ??= AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(appDirectory, PortableMarker)))
        {
            var data = Path.Combine(appDirectory, "data");
            return new AppPaths(true, data, Path.Combine(data, "LUTs"), Path.Combine(data, "cache"), Path.Combine(data, "machine"));
        }

        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        // Never relative paths (service accounts or broken profiles can return empty folders).
        var fallback = Path.Combine(Path.GetTempPath(), AppName);
        roaming = string.IsNullOrEmpty(roaming) ? fallback : roaming;
        local = string.IsNullOrEmpty(local) ? fallback : local;
        common = string.IsNullOrEmpty(common) ? fallback : common;
        return new AppPaths(
            false,
            Path.Combine(roaming, AppName),
            Path.Combine(roaming, AppName, "LUTs"),
            Path.Combine(local, AppName, "Cache"),
            Path.Combine(common, AppName));
    }

    /// <summary>Explicit locations (tests).</summary>
    public static AppPaths ForRoot(string root) =>
        new(true, Path.Combine(root, "user"), Path.Combine(root, "user", "LUTs"), Path.Combine(root, "cache"), Path.Combine(root, "machine"));
}
