using PICTUREit.Core.Imaging;
using PICTUREit.Core.Luts;
using PICTUREit.Core.Settings;
using PICTUREit.Core.Storage;
using PICTUREit.Platform.Windows.Imaging;
using PICTUREit.Platform.Windows.Native;

namespace PICTUREit.App.Services;

/// <summary>Process-wide services (created once before the window opens).</summary>
public static class AppServices
{
    public static AppPaths Paths { get; private set; } = AppPaths.Detect();

    public static SettingsStore Store { get; private set; } = null!;

    public static AppSettings Settings { get; private set; } = new();

    public static LutLibrary Luts { get; private set; } = null!;

    public static ThumbnailCache Thumbs { get; private set; } = null!;

    /// <summary>RDP/ICA session: fewer effects, smaller preview, no preloading (when the setting allows).</summary>
    public static bool IsRemoteSession { get; private set; }

    public static bool ReduceEffects => IsRemoteSession && Settings.ReduceEffectsInRemoteSession || SafeMode;

    public static event Action? SettingsChanged;

    public static string Version { get; private set; } = "?";

    /// <summary>Session marker and crash reports (switch "crash reports").</summary>
    public static PICTUREit.Core.Diagnostics.CrashReport? Crash { get; private set; }

    /// <summary>Reports of earlier sessions that ended without closing (shown once after the start).</summary>
    public static IReadOnlyList<string> AbandonedReports { get; private set; } = [];

    /// <summary>Started with --safe or Shift: software rendering, no animations, no preloading – settings stay untouched.</summary>
    public static bool SafeMode { get; set; }

    public static void Initialize()
    {
        Paths = AppPaths.Detect();
        Version = typeof(AppServices).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "?";
        PICTUREit.Core.Diagnostics.Log.Initialize(Paths.Logs, Version);
        Store = new SettingsStore(Paths, OperatingSystem.IsWindows() ? new RegistryPolicySource() : null);
        Settings = Store.Load();
        ApplyDiagnostics();
        Luts = new LutLibrary(Paths);
        Thumbs = new ThumbnailCache(Paths.ThumbnailCache, Settings.CacheLimitMB);
        IsRemoteSession = SessionInfo.IsRemoteSession;
        if (OperatingSystem.IsWindows())
        {
            ImageDecoder.External = new WicDecoder();
            PICTUREit.Core.Files.PicturesLibrary.KnownFolderResolver = PICTUREit.Platform.Windows.Shell.KnownFolders.GetPath;
            // Per-user registry copies that hide the setup's registration (stale path, quoted icons) are cleaned in the background.
            _ = Task.Run(() => PICTUREit.Platform.Windows.Shell.FileAssociations.RepairUserShadows(Environment.ProcessPath));
        }

#if MAGICK
        // ImageMagick last in the chain: PSD, XCF, SVG, JPEG 2000, EXR … and HEIC/AVIF/RAW without Windows codecs.
        try
        {
            ImageDecoder.Fallback = new PICTUREit.Codecs.Magick.MagickDecoder();
        }
        catch (Exception e)
        {
            // Native library missing or blocked (AppLocker): the other decoders keep working.
            PICTUREit.Core.Diagnostics.Log.Warn("ImageMagick not available", e);
        }
#endif

        // Trim the cache once in the background (terminal servers: many profiles, keep it small).
        PICTUREit.Core.Diagnostics.TaskExtensions.Forget(Task.Run(() => Thumbs.Trim()), "cache trim");
    }

    /// <summary>Log and crash report switches → the static switches of the diagnostics (start and settings page).</summary>
    public static void ApplyDiagnostics()
    {
        PICTUREit.Core.Diagnostics.Log.Enabled = Settings.LogEnabled;
        PICTUREit.Core.Diagnostics.Log.Verbose = Settings.LogVerbose;
        var crash = Settings.CrashReports;
        if (crash == PICTUREit.Core.Diagnostics.CrashReport.Enabled)
        {
            return;
        }

        PICTUREit.Core.Diagnostics.CrashReport.Enabled = crash;
        if (Crash is null)
        {
            return;
        }

        if (crash && !System.Diagnostics.Debugger.IsAttached)
        {
            Crash.Begin(Version);
        }
        else if (!crash)
        {
            Crash.End();
        }
    }

    /// <summary>Session marker: a session that ends without closing (native crash in a codec or driver) becomes a report at the next start.</summary>
    public static void BeginSession()
    {
        Crash = new PICTUREit.Core.Diagnostics.CrashReport(Paths.Logs);
        AbandonedReports = PICTUREit.Core.Diagnostics.CrashReport.CollectAbandoned(Paths.Logs, Environment.ProcessId);
        if (!System.Diagnostics.Debugger.IsAttached)
        {
            Crash.Begin(Version);
        }
    }

    public static void EndSession() => Crash?.End();

    public static void SaveSettings()
    {
        try
        {
            Store.Save(Settings);
        }
        catch (Exception caught)
        {
            // Read-only profile or full disk: keep working with the values in memory.
            PICTUREit.Core.Diagnostics.Log.Debug("AppServices:122", caught);
        }

        Thumbs.LimitMb = Settings.CacheLimitMB;
        ApplyDiagnostics();
        SettingsChanged?.Invoke();
    }
}
