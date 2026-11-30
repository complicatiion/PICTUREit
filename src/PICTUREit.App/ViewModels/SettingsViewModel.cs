using System.Reflection;
using PICTUREit.Core.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Files;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Settings;
using PICTUREit.Platform.Windows.Shell;

namespace PICTUREit.App.ViewModels;

public sealed record LicenseLink(string Name, string License, string File);

public sealed record LocationItem(string Label, string Path);

public sealed partial class FormatItem : ObservableObject
{
    public required ImageFormatInfo Format { get; init; }

    public string Name => Format.Name;

    public string Extensions => string.Join("  ", Format.Extensions);

    public bool IsAvailable => SupportedFormats.IsAvailable(Format);

    [ObservableProperty]
    private bool _isSelected;
}

public sealed class FormatGroupItem
{
    public required string Title { get; init; }

    public required IReadOnlyList<FormatItem> Items { get; init; }
}

/// <summary>Settings page. Every change is saved at once; settings fixed by a policy are shown locked.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private bool _loading;

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        Refresh();
        Loc.LanguageChanged += () =>
        {
            OnPropertyChanged(nameof(CopySuffixPreview));
            OnPropertyChanged(nameof(CopySuffixError));
            OnPropertyChanged(nameof(SessionText));
            OnPropertyChanged(nameof(DataLocation));
            OnPropertyChanged(nameof(PolicyText));
            OnPropertyChanged(nameof(VersionText));
            OnPropertyChanged(nameof(PolicyShort));
            OnPropertyChanged(nameof(PolicyStateText));
            BuildFormats();
            BuildLocations();
        };
        BuildFormats();
        BuildLocations();
    }

    private static AppSettings S => AppServices.Settings;

    /// <summary>"Auto" (Windows display language) first, then the languages with their flags.</summary>
    public IReadOnlyList<LocChoice<string>> LanguageChoices { get; } =
        [new LocChoice<string>(AutoLanguage, "Auto", localized: false),
         .. Loc.Languages.Select(l => new LocChoice<string>(l.Code, l.Name, localized: false))];

    private const string AutoLanguage = "auto";

    public bool Animations
    {
        get => S.Animations;
        set
        {
            S.Animations = value;
            Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Hint cards closed with X exist.</summary>
    public bool HasDismissedHints => !string.IsNullOrWhiteSpace(S.DismissedHints);

    [RelayCommand]
    private void ShowHintsAgain()
    {
        S.DismissedHints = "";
        Save();
        OnPropertyChanged(nameof(HasDismissedHints));
    }

    public bool ShowHints
    {
        get => S.ShowHints;
        set
        {
            S.ShowHints = value;
            Save();
            OnPropertyChanged();
        }
    }

    public bool AdvancedTools
    {
        get => S.AdvancedTools;
        set
        {
            S.AdvancedTools = value;
            Save();
            OnPropertyChanged();
        }
    }

    public bool IsRemote => AppServices.IsRemoteSession;

    public string PolicyShort => Loc.F("PolicyCount", S.Locked.Count);

    public IReadOnlyList<LocChoice<string>> ThemeChoices { get; } =
    [
        new(ThemeModes.Dark, "ThemeDark"),
        new(ThemeModes.Light, "ThemeLight"),
        new(ThemeModes.System, "ThemeSystem"),
        new(ThemeModes.MicaDark, "ThemeMicaDark"),
        new(ThemeModes.MicaLight, "ThemeMicaLight")
    ];

    /// <summary>Keyboard card: all shortcuts, grouped (built in the current language).</summary>
    public IReadOnlyList<ShortcutGroup> ShortcutGroups => Shortcuts.Build();

    public IReadOnlyList<LocChoice<string>> WheelChoices { get; } =
    [
        new(WheelModes.Navigate, "WheelNavigate"),
        new(WheelModes.Zoom, "WheelZoom")
    ];

    /// <summary>Interface elements card: one switch per button group of the viewer.</summary>
    public IReadOnlyList<UiElementSwitch> UiElements => _uiElements ??= AppSettings.UiElements.Select(n => new UiElementSwitch(n, _main.RefreshUiElements)).ToList();

    private IReadOnlyList<UiElementSwitch>? _uiElements;

    // ------------------------------------------------------------------------------------------------ default picture folder

    private const string CustomFolder = "Custom";

    public IReadOnlyList<LocChoice<string>> GalleryFolderChoices { get; } =
    [
        new(GalleryFolders.Current, "GalFolderCurrent"),
        new(GalleryFolders.Library, "GalFolderLibrary"),
        new(CustomFolder, "GalFolderCustom")
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomGalleryFolder))]
    private LocChoice<string>? _galleryFolderChoice;

    public bool IsCustomGalleryFolder => GalleryFolderChoice?.Value == CustomFolder;

    /// <summary>Own folder (shown as a pill), empty until one is chosen.</summary>
    public string GalleryFolderPath => S.GalleryFolder is GalleryFolders.Current or GalleryFolders.Library ? "" : S.GalleryFolder;

    partial void OnGalleryFolderChoiceChanged(LocChoice<string>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        if (value.Value != CustomFolder)
        {
            S.GalleryFolder = value.Value;
            Save();
            OnPropertyChanged(nameof(GalleryFolderPath));
        }
        else if (GalleryFolderPath.Length == 0)
        {
            ChooseGalleryFolderCommand.Execute(null);
        }
    }

    [RelayCommand]
    private async Task ChooseGalleryFolder()
    {
        var path = await Dialogs.OpenFolderAsync(_main.Host.Window, Loc.T("DlgGalleryFolderTitle"), GalleryFolderPath.Length > 0 ? GalleryFolderPath : null);
        if (path is not null)
        {
            S.GalleryFolder = path;
            Save();
        }

        _loading = true;
        GalleryFolderChoice = GalleryFolderChoices.First(c => c.Value == (S.GalleryFolder switch
        {
            GalleryFolders.Current => GalleryFolders.Current,
            GalleryFolders.Library => GalleryFolders.Library,
            _ => CustomFolder
        }));
        _loading = false;
        OnPropertyChanged(nameof(GalleryFolderPath));
    }

    public IReadOnlyList<LocChoice<string>> HardwareChoices { get; } =
    [
        new(HardwareModes.Auto, "HardwareAuto"),
        new(HardwareModes.Off, "HardwareOff")
    ];

    public IReadOnlyList<LocChoice<int>> PixelChoices { get; } =
    [
        new(0, "PixelNever"),
        new(100, "100 %", localized: false),
        new(200, "200 %", localized: false),
        new(400, "400 %", localized: false)
    ];

    public void Refresh()
    {
        _loading = true;
        Language = S.Language is null
            ? LanguageChoices[0]
            : LanguageChoices.FirstOrDefault(c => c.Value == S.Language) ?? LanguageChoices[0];
        Theme = ThemeChoices.FirstOrDefault(c => c.Value == S.Theme) ?? ThemeChoices[0];
        Wheel = WheelChoices.FirstOrDefault(c => c.Value == S.MouseWheel) ?? WheelChoices[0];
        Hardware = HardwareChoices.FirstOrDefault(c => c.Value == S.HardwareAcceleration) ?? HardwareChoices[0];
        Pixelated = PixelChoices.FirstOrDefault(c => c.Value == S.PixelatedZoomThreshold) ?? PixelChoices[2];
        GalleryFolderChoice = GalleryFolderChoices.First(c => c.Value == (S.GalleryFolder switch
        {
            GalleryFolders.Current => GalleryFolders.Current,
            GalleryFolders.Library => GalleryFolders.Library,
            _ => CustomFolder
        }));
        CopySuffix = S.CopySuffix;
        _loading = false;
        LoadRegistration();
        RefreshPolicyState();
        OnPropertyChanged(string.Empty);
    }

    private void Save()
    {
        if (!_loading)
        {
            AppServices.SaveSettings();
        }
    }

    public bool Locked(string name) => S.IsLocked(name);

    /// <summary>Enabled[SettingName] is false when a policy fixes the setting.</summary>
    public IReadOnlyDictionary<string, bool> Enabled =>
        SettingsStore.Names.ToDictionary(n => n, n => !S.IsLocked(n), StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------------------------------------------ general

    [ObservableProperty]
    private LocChoice<string>? _language;

    partial void OnLanguageChanged(LocChoice<string>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        var stored = value.Value == AutoLanguage ? null : value.Value;
        if (stored == S.Language)
        {
            return;
        }

        S.Language = stored;
        Save();
        var effective = stored ?? Loc.Detect();
        if (effective != Loc.Language)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => Loc.Apply(effective));
        }
    }

    [ObservableProperty]
    private LocChoice<string>? _theme;

    partial void OnThemeChanged(LocChoice<string>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        S.Theme = value.Value;
        Save();
        ThemeService.Apply();
    }

    public bool UseWindowsAccent
    {
        get => S.UseWindowsAccent;
        set
        {
            S.UseWindowsAccent = value;
            Save();
            ThemeService.Apply();
            OnPropertyChanged();
        }
    }

    public bool TransparencyEffects
    {
        get => S.TransparencyEffects;
        set
        {
            S.TransparencyEffects = value;
            Save();
            ThemeService.Apply();
            OnPropertyChanged();
        }
    }

    public bool TransparencyEnabled => !Locked(nameof(AppSettings.TransparencyEffects));

    public bool LanguageEnabled => !Locked(nameof(AppSettings.Language));
    public bool ThemeEnabled => !Locked(nameof(AppSettings.Theme));
    public bool AccentEnabled => !Locked(nameof(AppSettings.UseWindowsAccent));

    // ------------------------------------------------------------------------------------------------ viewer

    [ObservableProperty]
    private LocChoice<string>? _wheel;

    partial void OnWheelChanged(LocChoice<string>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        S.MouseWheel = value.Value;
        Save();
    }

    [ObservableProperty]
    private LocChoice<int>? _pixelated;

    partial void OnPixelatedChanged(LocChoice<int>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        S.PixelatedZoomThreshold = value.Value;
        Save();
    }

    public bool EnlargeSmallImages { get => S.EnlargeSmallImages; set { S.EnlargeSmallImages = value; Save(); OnPropertyChanged(); } }
    public bool LoopNavigation { get => S.LoopNavigation; set { S.LoopNavigation = value; Save(); OnPropertyChanged(); } }
    public bool PreloadNeighbors { get => S.PreloadNeighbors; set { S.PreloadNeighbors = value; Save(); OnPropertyChanged(); } }
    public bool ConfirmDelete { get => S.ConfirmDelete; set { S.ConfirmDelete = value; Save(); OnPropertyChanged(); } }
    public bool SaveRotationImmediately { get => S.SaveRotationImmediately; set { S.SaveRotationImmediately = value; Save(); OnPropertyChanged(); } }

    public bool ShowCheckerboard
    {
        get => S.ShowCheckerboard;
        set
        {
            _main.ShowCheckerboard = value;
            OnPropertyChanged();
        }
    }

    public int CheckerSize { get => S.CheckerSize; set { S.CheckerSize = Math.Clamp(value, 4, 64); Save(); OnPropertyChanged(); } }

    // ------------------------------------------------------------------------------------------------ slideshow

    public double SlideDuration
    {
        get => S.SlideDuration;
        set { S.SlideDuration = Math.Clamp(double.IsFinite(value) ? value : 4, PICTUREit.Core.Slideshow.SlideshowOptions.MinDuration, PICTUREit.Core.Slideshow.SlideshowOptions.MaxDuration); Save(); OnPropertyChanged(); }
    }

    public bool SlideTransitions { get => S.SlideTransitions; set { S.SlideTransitions = value; Save(); OnPropertyChanged(); } }

    public IReadOnlyList<LocChoice<PICTUREit.Core.Slideshow.SlideTransition>> SlideTransitionChoices { get; } = SlideshowExportViewModel.TransitionChoices();

    public LocChoice<PICTUREit.Core.Slideshow.SlideTransition>? SlideTransitionChoice
    {
        get => SlideTransitionChoices.FirstOrDefault(c => string.Equals(c.Value.ToString(), S.SlideTransition, StringComparison.OrdinalIgnoreCase));
        set
        {
            if (value is not null)
            {
                S.SlideTransition = value.Value.ToString();
                Save();
                OnPropertyChanged();
            }
        }
    }

    public double SlideTransitionDuration
    {
        get => S.SlideTransitionDuration;
        set { S.SlideTransitionDuration = Math.Clamp(double.IsFinite(value) ? value : 0.8, PICTUREit.Core.Slideshow.SlideshowOptions.MinTransition, PICTUREit.Core.Slideshow.SlideshowOptions.MaxTransition); Save(); OnPropertyChanged(); }
    }

    public bool SlideShuffle { get => S.SlideShuffle; set { S.SlideShuffle = value; Save(); OnPropertyChanged(); } }
    public bool SlideLoop { get => S.SlideLoop; set { S.SlideLoop = value; Save(); OnPropertyChanged(); } }
    public bool SlideKenBurns { get => S.SlideKenBurns; set { S.SlideKenBurns = value; Save(); OnPropertyChanged(); } }
    public bool SlideSubfolders { get => S.SlideSubfolders; set { S.SlideSubfolders = value; Save(); OnPropertyChanged(); } }
    public bool SlideShowName { get => S.SlideShowName; set { S.SlideShowName = value; Save(); OnPropertyChanged(); } }

    public IReadOnlyList<LocChoice<string>> SlideBackgroundChoices { get; } = [new("Black", "SlideBgBlack"), new("Blurred", "SlideBgBlurred")];

    public LocChoice<string>? SlideBackgroundChoice
    {
        get => SlideBackgroundChoices.FirstOrDefault(c => string.Equals(c.Value, S.SlideBackground, StringComparison.OrdinalIgnoreCase)) ?? SlideBackgroundChoices[0];
        set
        {
            if (value is not null)
            {
                S.SlideBackground = value.Value;
                Save();
                OnPropertyChanged();
            }
        }
    }

    // ------------------------------------------------------------------------------------------------ saving

    public bool ConfirmOverwrite { get => S.ConfirmOverwrite; set { S.ConfirmOverwrite = value; Save(); OnPropertyChanged(); } }
    public bool KeepFileDate { get => S.KeepFileDate; set { S.KeepFileDate = value; Save(); OnPropertyChanged(); } }
    public bool ExplorerContextMenu { get => S.ExplorerContextMenu; set { S.ExplorerContextMenu = value; Save(); OnPropertyChanged(); } }

    /// <summary>The setup registered the menu for all users: switching it off here only affects the user's own entries.</summary>
    public bool ContextMenuByMachine => OperatingSystem.IsWindows() && ShellMenu.State().Machine;

    public bool LosslessJpegRotation { get => S.LosslessJpegRotation; set { S.LosslessJpegRotation = value; Save(); OnPropertyChanged(); } }
    public int JpegQuality { get => S.JpegQuality; set { S.JpegQuality = Math.Clamp(value, 1, 100); Save(); OnPropertyChanged(); } }
    public int WebpQuality { get => S.WebpQuality; set { S.WebpQuality = Math.Clamp(value, 1, 100); Save(); OnPropertyChanged(); } }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopySuffixPreview), nameof(CopySuffixError), nameof(HasCopySuffixError))]
    private string _copySuffix = "_copy";

    partial void OnCopySuffixChanged(string value)
    {
        if (_loading)
        {
            return;
        }

        // Only valid suffixes are stored – an empty one would overwrite the original.
        if (CopyNaming.Validate(value) == SuffixProblem.None)
        {
            S.CopySuffix = value;
            Save();
        }
    }

    /// <summary>Live example with the name of the open image (or a neutral name).</summary>
    public string CopySuffixPreview => CopyNaming.Validate(CopySuffix) == SuffixProblem.None
        ? CopyNaming.Preview(CopySuffix, DateTime.Now, _main.CurrentPath is { } p ? Path.GetFileName(p) : Loc.T("SetCopyExample"))
        : "";

    public string? CopySuffixError => CopyNaming.Validate(CopySuffix) switch
    {
        SuffixProblem.None => null,
        SuffixProblem.Empty => Loc.T("SuffixEmpty"),
        SuffixProblem.InvalidCharacters => Loc.T("SuffixInvalid"),
        SuffixProblem.TooLong => Loc.T("SuffixTooLong"),
        SuffixProblem.TrailingDotOrSpace => Loc.T("SuffixTrailing"),
        _ => Loc.T("SuffixPlaceholder")
    };

    public bool HasCopySuffixError => CopySuffixError is not null;

    [RelayCommand]
    private void InsertPlaceholder(string? placeholder)
    {
        if (placeholder is not null)
        {
            CopySuffix += placeholder;
        }
    }

    // ------------------------------------------------------------------------------------------------ performance

    [ObservableProperty]
    private LocChoice<string>? _hardware;

    [ObservableProperty]
    private bool _restartHint;

    partial void OnHardwareChanged(LocChoice<string>? value)
    {
        if (_loading || value is null)
        {
            return;
        }

        S.HardwareAcceleration = value.Value;
        Save();
        RestartHint = true;
    }

    public int CacheLimitMB { get => S.CacheLimitMB; set { S.CacheLimitMB = Math.Clamp(value, 0, 100_000); Save(); OnPropertyChanged(); } }
    public bool ReduceEffectsInRemoteSession { get => S.ReduceEffectsInRemoteSession; set { S.ReduceEffectsInRemoteSession = value; Save(); OnPropertyChanged(); } }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCacheSize))]
    private string _cacheSizeText = "";

    public bool HasCacheSize => CacheSizeText.Length > 0;

    [RelayCommand]
    private async Task MeasureCache() => CacheSizeText = Loc.Size(await Task.Run(() => AppServices.Thumbs.SizeBytes()));

    [RelayCommand]
    private async Task ClearCache()
    {
        await Task.Run(() => AppServices.Thumbs.Clear());
        CacheSizeText = Loc.Size(0);
        _main.ShowToast(Loc.T("ToastCacheCleared"));
    }

    public string SessionText => AppServices.IsRemoteSession ? Loc.T("SessionRemote") : Loc.T("SessionLocal");

    public string DataLocation => AppServices.Paths.Portable
        ? Loc.F("DataPortable", AppServices.Paths.UserData)
        : Loc.F("DataInstalled", AppServices.Paths.UserData, AppServices.Paths.Cache);

    public bool HasPolicies => S.Locked.Count > 0;

    public string PolicyText => Loc.F("PolicyActive", string.Join(", ", S.Locked.OrderBy(n => n)));

    [RelayCommand]
    private void OpenDefaultApps() => ShellActions.OpenDefaultAppsSettings();

    // ------------------------------------------------------------------------------------------------ file types

    public IReadOnlyList<FormatGroupItem> FormatGroups { get; private set; } = [];

    private List<FormatItem> _formatItems = [];

    private void BuildFormats()
    {
        var selected = _formatItems.Where(f => f.IsSelected).Select(f => f.Format.Id).ToHashSet();
        var keep = _formatItems.Count > 0;
        _formatItems = SupportedFormats.All.Select(f => new FormatItem { Format = f, IsSelected = keep && selected.Contains(f.Id) }).ToList();
        FormatGroups = _formatItems.GroupBy(f => f.Format.Group).OrderBy(g => g.Key).Select(g => new FormatGroupItem
        {
            Title = Loc.T("FmtGroup" + g.Key),
            Items = g.ToList()
        }).ToList();
        OnPropertyChanged(nameof(FormatGroups));
    }

    private void LoadRegistration()
    {
        var registered = OperatingSystem.IsWindows() ? FileAssociations.Registered() : [];
        foreach (var item in _formatItems)
        {
            item.IsSelected = item.Format.Extensions.Any(registered.Contains);
        }
    }

    [RelayCommand]
    private void SelectFormats(string? which)
    {
        foreach (var item in _formatItems)
        {
            item.IsSelected = item.IsAvailable && which switch
            {
                "all" => true,
                "recommended" => item.Format.Recommended,
                "alternative" => item.Format.Group is FormatGroup.Alternative or FormatGroup.Hdr or FormatGroup.Design,
                // The rest: camera RAW and other uncommon formats that are neither recommended nor alternative.
                "more" => !item.Format.Recommended && item.Format.Group is not (FormatGroup.Alternative or FormatGroup.Hdr or FormatGroup.Design),
                _ => false
            };
        }
    }

    private IReadOnlyList<string> SelectedExtensions() =>
        _formatItems.Where(f => f.IsSelected).SelectMany(f => f.Format.Extensions).ToList();

    [RelayCommand]
    private void ApplyFormats()
    {
        // Installed for all users: always the installed exe (never a copy in a build folder that may move or vanish).
        var exe = FileAssociations.MachineExe() is { } machine && File.Exists(machine)
            ? machine
            : Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PICTUREit.exe");
        var ok = FileAssociations.ApplyForUser(exe, SelectedExtensions(), SupportedFormats.AllExtensions, Loc.T("AppDescription"));
        ok &= ShellMenu.ApplyForUser(exe, ExplorerContextMenu, SelectedExtensions().ToList(), SupportedFormats.AllExtensions, MenuTexts());
        _main.ShowToast(ok ? Loc.T("ToastFormatsApplied") : Loc.T("ErrFormats"), !ok);
    }

    internal static ShellMenuTexts MenuTexts() => new(
        "PICTUREit", Loc.T("MenuOpen"), Loc.T("MenuEdit"), Loc.F("MenuConvertTo", "JPG"), Loc.F("MenuConvertTo", "PNG"),
        Loc.F("MenuConvertTo", "WebP"), Loc.F("MenuCompress", Loc.T("ConvPreset_web")), Loc.F("MenuCompress", Loc.T("ConvPreset_mail")),
        Loc.F("MenuCompress", Loc.T("ConvPreset_original")), Loc.T("MenuConvertDialog"), Loc.T("MenuBatch"), Loc.T("MenuCollage"), Loc.T("MenuSlideshowFolder"));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PolicyForeign), nameof(PolicyStateText))]
    private bool _policyOurs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PolicyForeign), nameof(PolicyStateText))]
    private bool _policyActive;

    public bool PolicyForeign => PolicyActive && !PolicyOurs;

    public string PolicyStateText => PolicyOurs ? Loc.T("PolicyStateOurs") : PolicyActive ? Loc.T("PolicyStateForeign") : Loc.T("PolicyStateNone");

    private void RefreshPolicyState()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var (active, ours, _) = FileAssociations.PolicyState();
        PolicyActive = active;
        PolicyOurs = ours;
    }

    [RelayCommand]
    private async Task SetDefaultPolicy()
    {
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PICTUREit.exe");
        var extensions = SelectedExtensions();
        if (extensions.Count == 0)
        {
            _main.ShowToast(Loc.T("ErrNoFormats"), true);
            return;
        }

        ApplyFormats();
        var ok = await FileAssociations.RunElevatedAsync(exe, $"--set-default-policy {string.Join(',', extensions)}");
        RefreshPolicyState();
        _main.ShowToast(ok ? Loc.T("ToastPolicySet") : Loc.T("ErrPolicy"), !ok);
    }

    [RelayCommand]
    private async Task RemoveDefaultPolicy()
    {
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PICTUREit.exe");
        var ok = await FileAssociations.RunElevatedAsync(exe, "--clear-default-policy");
        RefreshPolicyState();
        _main.ShowToast(ok ? Loc.T("ToastPolicyRemoved") : Loc.T("ErrPolicy"), !ok);
    }

    // ------------------------------------------------------------------------------------------------ locations

    public IReadOnlyList<LocationItem> Locations { get; private set; } = [];

    private void BuildLocations()
    {
        var p = AppServices.Paths;
        Locations =
        [
            new(Loc.T("LocSettings"), p.UserData),
            new(Loc.T("LocLuts"), p.UserLuts),
            new(Loc.T("LocSharedLuts"), p.MachineLuts),
            new(Loc.T("LocCache"), p.Cache),
            new(Loc.T("LocLogs"), p.Logs),
            new(Loc.T("LocProgram"), AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))
        ];
        OnPropertyChanged(nameof(Locations));
    }

    [RelayCommand]
    private void OpenLocation(string? path)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("SettingsViewModel:537", caught);
        }

        ShellActions.OpenFolder(path);
    }

    [RelayCommand]
    private async Task CopyLocation(string? path)
    {
        if (path is null || _main.Host.Window.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(path);
        _main.ShowToast(Loc.T("ToastPathCopied"));
    }

    [RelayCommand]
    private void OpenDataFolder()
    {
        Directory.CreateDirectory(AppServices.Paths.UserData);
        ShellActions.OpenFolder(AppServices.Paths.UserData);
    }

    // ------------------------------------------------------------------------------------------------ about

    public string Version => typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.9";

    public string VersionText => Loc.F("AboutVersion", Version);

    /// <summary>MIT first (PICTUREit on top), then the other licenses by the width of their label – the widest at the bottom.</summary>
    public IReadOnlyList<LicenseLink> Licenses { get; } = SortLicenses(
    [
        new("PICTUREit", "MIT", "LICENSE.md"),
        new(".NET", "MIT", "third-party/DOTNET.md"),
        new("Avalonia UI", "MIT", "third-party/AVALONIA.md"),
        new("SkiaSharp · Skia · HarfBuzz", "MIT · BSD-3-Clause", "third-party/SKIASHARP.md"),
        new("CommunityToolkit.Mvvm", "MIT", "third-party/COMMUNITYTOOLKIT-MVVM.md"),
        new("Material Design Icons", "Apache-2.0", "third-party/MATERIAL-DESIGN-ICONS.md"),
        new("Inter", "SIL OFL 1.1", "third-party/INTER-FONT.md"),
        new("Magick.NET · ImageMagick", "Apache-2.0 · ImageMagick", "third-party/MAGICK-NET.md"),
        new("ZstdSharp", "MIT", "third-party/ZSTDSHARP.md")
    ]);

    private static IReadOnlyList<LicenseLink> SortLicenses(IEnumerable<LicenseLink> links)
    {
        var all = links.ToList();
        var mit = all.Where(l => l.License == "MIT")
            .OrderBy(l => l.Name == "PICTUREit" ? 0 : 1)
            .ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase);
        var other = all.Where(l => l.License != "MIT")
            .OrderBy(l => LabelWidth(l.License))
            .ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase);
        return [.. mit, .. other];
    }

    /// <summary>Rendered width of a pill label (falls back to the character count without a text layout).</summary>
    private static double LabelWidth(string text)
    {
        try
        {
            var typeface = new Avalonia.Media.Typeface(Avalonia.Media.FontFamily.Default);
            var formatted = new Avalonia.Media.FormattedText(text, System.Globalization.CultureInfo.InvariantCulture,
                Avalonia.Media.FlowDirection.LeftToRight, typeface, 12, null);
            return formatted.Width;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("SettingsViewModel:606", caught);
            return text.Length * 7;
        }
    }

    [RelayCommand]
    private void OpenLicense(LicenseLink? link)
    {
        if (link is null)
        {
            return;
        }

        var path = Path.Combine(AppContext.BaseDirectory, "licenses", link.File.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(path))
        {
            ShellActions.OpenUri(path);
        }
    }

    [RelayCommand]
    private void OpenUrl(string? url)
    {
        if (url is not null)
        {
            ShellActions.OpenUri(url);
        }
    }

    // ------------------------------------------------------------------------------------------------ error analysis

    public bool LogEnabled
    {
        get => S.LogEnabled;
        set
        {
            S.LogEnabled = value;
            Save();
            if (value)
            {
                PICTUREit.Core.Diagnostics.Log.Info($"Log switched on (PICTUREit {AppServices.Version}, {Environment.OSVersion}, remote session {AppServices.IsRemoteSession}, safe mode {AppServices.SafeMode})");
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(LogVerboseEnabled));
        }
    }

    /// <summary>Verbose only makes sense with the log switched on.</summary>
    public bool LogVerboseEnabled => S.LogEnabled && !S.IsLocked(nameof(AppSettings.LogVerbose));

    public bool LogVerbose { get => S.LogVerbose; set { S.LogVerbose = value; Save(); OnPropertyChanged(); } }

    public bool CrashReports { get => S.CrashReports; set { S.CrashReports = value; Save(); OnPropertyChanged(); } }

    [ObservableProperty]
    private string _logDeleteText = "";

    /// <summary>Deletes the logs and crash reports (files of running windows stay).</summary>
    [RelayCommand]
    private void DeleteLogs()
    {
        var count = PICTUREit.Core.Diagnostics.Log.DeleteAll(AppServices.Paths.Logs);
        LogDeleteText = Loc.F("LogDeleted", count);
    }

    // ------------------------------------------------------------------------------------------------ updates (opt-in)

    /// <summary>Switching on asks first (connection to GitHub); switching off withdraws the consent.</summary>
    public bool UpdateCheck
    {
        // A policy that switches it on is the administrator's consent for the users of the machine.
        get => S.UpdateCheck && (S.UpdateConsent.Length > 0 || S.IsLocked(nameof(AppSettings.UpdateCheck)));
        set
        {
            if (value == UpdateCheck)
            {
                return;
            }

            if (!value)
            {
                S.UpdateCheck = false;
                S.UpdateConsent = "";
                UpdateText = "";
                Save();
                OnPropertyChanged();
                CheckUpdatesCommand.NotifyCanExecuteChanged();
                return;
            }

            AskUpdateConsentAsync().Forget("update consent");
            // The switch stays off until the answer.
            Avalonia.Threading.Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(UpdateCheck)));
        }
    }

    private async Task AskUpdateConsentAsync()
    {
        if (await Dialogs.YesNoAsync(_main.Host.Window, Loc.T("DlgUpdateConsentTitle"), Loc.F("DlgUpdateConsentText", PICTUREit.Core.Updates.UpdateCheck.ReleasesPage)))
        {
            S.UpdateCheck = true;
            S.UpdateConsent = DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            Save();
        }

        OnPropertyChanged(nameof(UpdateCheck));
        CheckUpdatesCommand.NotifyCanExecuteChanged();
    }

    [ObservableProperty]
    private string _updateText = "";

    [ObservableProperty]
    private string? _updateUrl;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckUpdatesCommand))]
    private bool _isCheckingUpdates;

    private bool CanCheckUpdates() => UpdateCheck && !IsCheckingUpdates;

    /// <summary>Asks GitHub for the latest release – only with consent.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckUpdates))]
    private async Task CheckUpdates()
    {
        IsCheckingUpdates = true;
        UpdateUrl = null;
        UpdateText = Loc.T("UpdateChecking");
        try
        {
            var r = await PICTUREit.Core.Updates.UpdateCheck.CheckAsync(AppServices.Version);
            switch (r.State)
            {
                case PICTUREit.Core.Updates.UpdateState.Available:
                    UpdateText = Loc.F("UpdateAvailable", r.Version);
                    UpdateUrl = r.Url;
                    break;
                case PICTUREit.Core.Updates.UpdateState.UpToDate:
                    UpdateText = Loc.F("UpdateCurrent", AppServices.Version);
                    break;
                default:
                    UpdateText = Loc.T("UpdateFailed");
                    PICTUREit.Core.Diagnostics.Log.Info("Update check: " + r.Error);
                    break;
            }
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    public bool UpdateCheckEnabled => !S.IsLocked(nameof(AppSettings.UpdateCheck));
}
