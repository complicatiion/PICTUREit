using System.Text.Json.Serialization;

namespace PICTUREit.Core.Settings;

public static class ThemeModes
{
    public const string Dark = "Dark";
    public const string Light = "Light";
    public const string System = "System";

    /// <summary>Windows 11 Mica backdrop with the dark / light palette (falls back to Dark / Light elsewhere).</summary>
    public const string MicaDark = "MicaDark";

    public const string MicaLight = "MicaLight";
}

/// <summary>Special values of <see cref="AppSettings.GalleryFolder"/>.</summary>
public static class GalleryFolders
{
    public const string Current = "";
    public const string Library = "Library";
}

public static class WheelModes
{
    public const string Navigate = "Navigate";
    public const string Zoom = "Zoom";
}

public static class HardwareModes
{
    public const string Auto = "Auto";
    public const string Off = "Off";
}

public static class SortModes
{
    public const string Name = "Name";
    public const string Date = "Date";
    public const string Size = "Size";
    public const string Type = "Type";
}

/// <summary>
/// All user settings. The property names are also the value names of the policy keys
/// (HKLM/HKCU\Software\Policies\PICTUREit) and of defaults.json – see docs/nfo/INSTALL.md.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Version of the settings file layout; older files are converted on load (<see cref="SettingsStore"/>).</summary>
    public const int CurrentSchema = 2;

    public int SchemaVersion { get; set; } = CurrentSchema;

    // ---------------------------------------------------------------- General
    /// <summary>"en" or "de"; null = detect from Windows on first start.</summary>
    public string? Language { get; set; }

    /// <summary>Dark (default), Light or System.</summary>
    public string Theme { get; set; } = ThemeModes.Dark;

    /// <summary>Use the Windows accent color instead of the PICTUREit blue.</summary>
    public bool UseWindowsAccent { get; set; }

    /// <summary>Windows transparency (Mica material behind the Mica designs). Off = solid colours, also with Mica.</summary>
    public bool TransparencyEffects { get; set; }

    /// <summary>Editor: histogram section open (Adjust tab).</summary>
    public bool ShowHistogram { get; set; }

    // ---------------------------------------------------------------- Interface elements (all shown by default)
    public bool ShowEditButton { get; set; } = true;
    public bool ShowConvertButton { get; set; } = true;
    public bool ShowRotateButtons { get; set; } = true;
    public bool ShowDeleteButton { get; set; } = true;
    public bool ShowCopyButton { get; set; } = true;
    public bool ShowGalleryButton { get; set; } = true;
    public bool ShowInfoButton { get; set; } = true;
    public bool ShowFilmstripButton { get; set; } = true;
    public bool ShowCheckerButton { get; set; } = true;
    public bool ShowZoomControls { get; set; } = true;

    /// <summary>Names of the interface element switches, in the order of the settings card and the setup page.</summary>
    public static readonly string[] UiElements =
    [
        nameof(ShowEditButton), nameof(ShowConvertButton), nameof(ShowRotateButtons), nameof(ShowDeleteButton), nameof(ShowCopyButton),
        nameof(ShowGalleryButton), nameof(ShowInfoButton), nameof(ShowFilmstripButton), nameof(ShowCheckerButton), nameof(ShowZoomControls)
    ];

    // ---------------------------------------------------------------- Viewer
    public string MouseWheel { get; set; } = WheelModes.Navigate;

    public bool ShowCheckerboard { get; set; } = true;

    public int CheckerSize { get; set; } = 8;

    /// <summary>From this zoom (percent) pixels are drawn sharp (nearest neighbor); 0 = always smooth.</summary>
    public int PixelatedZoomThreshold { get; set; } = 200;

    /// <summary>Small images are enlarged to the window size (fit), otherwise shown at 100 %.</summary>
    public bool EnlargeSmallImages { get; set; }

    public bool LoopNavigation { get; set; } = true;

    public bool ShowFilmstrip { get; set; }

    public bool ShowInfoPanel { get; set; }

    /// <summary>Decode the previous and next image in the background.</summary>
    public bool PreloadNeighbors { get; set; } = true;

    public string SortMode { get; set; } = SortModes.Name;

    public bool SortDescending { get; set; }

    public int GalleryTileSize { get; set; } = 160;

    public bool ConfirmDelete { get; set; } = true;

    /// <summary>Rotating in the viewer saves at once (JPEG: lossless via EXIF orientation).</summary>
    public bool SaveRotationImmediately { get; set; } = true;

    // ---------------------------------------------------------------- Saving
    /// <summary>Ask before "Save" overwrites the original.</summary>
    public bool ConfirmOverwrite { get; set; } = true;

    /// <summary>Keep the modification date of overwritten files.</summary>
    public bool KeepFileDate { get; set; }

    /// <summary>Suffix of "Save as copy"; placeholders {date} and {time}.</summary>
    public string CopySuffix { get; set; } = "_copy";

    /// <summary>"PICTUREit ▸" in the Explorer context menu (open, edit, convert, compress) – written with the file types.</summary>
    public bool ExplorerContextMenu { get; set; } = true;

    /// <summary>JPEG rotation without re-encoding (EXIF orientation only).</summary>
    public bool LosslessJpegRotation { get; set; } = true;

    public int JpegQuality { get; set; } = 92;

    public int WebpQuality { get; set; } = 90;

    // ---------------------------------------------------------------- Performance
    /// <summary>Auto or Off (software rendering; takes effect after a restart).</summary>
    public string HardwareAcceleration { get; set; } = HardwareModes.Auto;

    /// <summary>Size limit of the thumbnail cache in MB (0 = no disk cache).</summary>
    public int CacheLimitMB { get; set; } = 512;

    /// <summary>In RDP/ICA sessions: no animations, smaller edit preview, no preloading.</summary>
    public bool ReduceEffectsInRemoteSession { get; set; } = true;

    /// <summary>Users may import, delete and export their own LUTs.</summary>
    public bool AllowUserLuts { get; set; } = true;

    /// <summary>Smooth transitions (menus, panels, page changes). Reduced automatically in remote sessions.</summary>
    public bool Animations { get; set; } = true;

    /// <summary>Show the round (i) hint icons (off by default since 0.1.1).</summary>
    public bool ShowHints { get; set; }

    /// <summary>Hint cards the user closed with X (comma-separated ids); "Show hints again" clears the list.</summary>
    public string DismissedHints { get; set; } = "";

    /// <summary>Favourite looks, comma-separated: "lut:&lt;id&gt;" (basic) and "style:&lt;id&gt;" (extended).</summary>
    public string FavoriteLooks { get; set; } = "";

    // Slideshow (0.1.5): player and video export.

    /// <summary>Seconds per picture (recommended 2 … 5, free input 1 … 60).</summary>
    public double SlideDuration { get; set; } = 4;

    public bool SlideTransitions { get; set; } = true;

    /// <summary>Name of a <see cref="Slideshow.SlideTransition"/> value.</summary>
    public string SlideTransition { get; set; } = "Crossfade";

    /// <summary>Seconds per transition (0.3 … 2).</summary>
    public double SlideTransitionDuration { get; set; } = 0.8;

    public bool SlideShuffle { get; set; }

    public bool SlideLoop { get; set; } = true;

    public bool SlideKenBurns { get; set; }

    public bool SlideSubfolders { get; set; }

    public bool SlideShowName { get; set; }

    /// <summary>"Black" or "Blurred".</summary>
    public string SlideBackground { get; set; } = "Black";

    /// <summary>Slideshow options from these settings.</summary>
    public Slideshow.SlideshowOptions SlideshowOptions() => new Slideshow.SlideshowOptions
    {
        Duration = SlideDuration,
        TransitionsEnabled = SlideTransitions,
        Transition = Enum.TryParse<Slideshow.SlideTransition>(SlideTransition, true, out var t) ? t : Slideshow.SlideTransition.Crossfade,
        TransitionDuration = SlideTransitionDuration,
        Shuffle = SlideShuffle,
        Loop = SlideLoop,
        KenBurns = SlideKenBurns,
        IncludeSubfolders = SlideSubfolders,
        ShowFileName = SlideShowName,
        Background = string.Equals(SlideBackground, "Blurred", StringComparison.OrdinalIgnoreCase) ? Slideshow.SlideBackground.Blurred : Slideshow.SlideBackground.Black
    }.Normalize();

    /// <summary>Extended image analysis: channels, mip levels, pixel values, tiling, thumbnail cache viewer.</summary>
    public bool AdvancedTools { get; set; }

    // ---------------------------------------------------------------- Error analysis
    /// <summary>Writes a log file (off by default – switched on for error analysis).</summary>
    public bool LogEnabled { get; set; }

    /// <summary>Verbose log: also info and debug lines (decoder choice, cancelled loads, timings).</summary>
    public bool LogVerbose { get; set; }

    /// <summary>Crash reports (local file after a crash or unexpected error; on by default, independent of the log).</summary>
    public bool CrashReports { get; set; } = true;

    /// <summary>HDR images: exposure in EV for the display.</summary>
    public double HdrExposure { get; set; }

    // ---------------------------------------------------------------- Window
    /// <summary>Restored window size in DIP; 0 = derived from the screen (80 % of the work area).</summary>
    public double WindowWidth { get; set; }

    public double WindowHeight { get; set; }

    /// <summary>The window starts maximized (default).</summary>
    public bool WindowMaximized { get; set; } = true;

    /// <summary>Last folder of open/save dialogs.</summary>
    public string? LastFolder { get; set; }

    /// <summary>Default picture folder of the gallery: empty = folder of the current picture, "Library" = Windows library
    /// "Pictures", otherwise a folder (also a network path).</summary>
    public string GalleryFolder { get; set; } = "";

    /// <summary>Opt-in update check (GitHub latest release); off by default, needs the consent below.</summary>
    public bool UpdateCheck { get; set; }

    /// <summary>When the user allowed the connection to GitHub (ISO time); empty = no consent.</summary>
    public string UpdateConsent { get; set; } = "";

    /// <summary>Last selected filter tab LUT strength (percent).</summary>
    public int LastFilterStrength { get; set; } = 100;

    /// <summary>Names of settings fixed by a policy (filled when loading, never saved).</summary>
    [JsonIgnore]
    public IReadOnlySet<string> Locked { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public bool IsLocked(string name) => Locked.Contains(name);

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.Locked = new HashSet<string>(Locked, StringComparer.OrdinalIgnoreCase);
        return copy;
    }
}
