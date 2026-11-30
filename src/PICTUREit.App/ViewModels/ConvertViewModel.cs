using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Cli;
using PICTUREit.Core.Conversion;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;

namespace PICTUREit.App.ViewModels;

public enum ConvertItemState
{
    Pending,
    Running,
    Done,
    Skipped,
    Failed
}

/// <summary>One file in the convert window.</summary>
public sealed partial class ConvertItem : ObservableObject
{
    public ConvertItem(string path)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
    }

    public string Path { get; }

    public string Name { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone), nameof(IsSkipped), nameof(IsFailed), nameof(IsPending))]
    private ConvertItemState _state;

    /// <summary>Second line: target name, reason for skipping or error.</summary>
    [ObservableProperty]
    private string _detail = "";

    [ObservableProperty]
    private string _sizeText = "";

    public string? Target { get; set; }

    public bool IsDone => State == ConvertItemState.Done;
    public bool IsSkipped => State == ConvertItemState.Skipped;
    public bool IsFailed => State == ConvertItemState.Failed;
    public bool IsPending => State is ConvertItemState.Pending or ConvertItemState.Running;
}

/// <summary>
/// Quick conversion from the context menu (starts at once) or the convert dialog (options first). Results stay in the
/// list; nothing is overwritten – targets get free names next to the source or in the chosen folder.
/// </summary>
public sealed partial class ConvertViewModel : ObservableObject
{
    private CancellationTokenSource? _cts;

    public ConvertViewModel(CommandLine request)
    {
        IsDialog = request.Action is CliAction.ConvertDialog or CliAction.Batch || request.Preset is null;
        CanSlideshow = request.Action == CliAction.ConvertDialog;
        LoadRecipes(request.Recipe);
        UseRecipe = request.Action == CliAction.Batch || request.Recipe is not null;
        foreach (var file in request.Files.Where(File.Exists))
        {
            Items.Add(new ConvertItem(file));
        }

        Formats =
        [
            new LocChoice<OutputFormat>(OutputFormat.Jpeg, "JPG", false),
            new LocChoice<OutputFormat>(OutputFormat.Png, "PNG", false),
            new LocChoice<OutputFormat>(OutputFormat.Webp, "WebP", false),
            new LocChoice<OutputFormat>(OutputFormat.Bmp, "BMP", false)
        ];
        Sizes =
        [
            new LocChoice<int>(0, "ConvSizeOriginal"),
            new LocChoice<int>(3840, "3840 px", false),
            new LocChoice<int>(2560, "2560 px", false),
            new LocChoice<int>(1920, "1920 px", false),
            new LocChoice<int>(1280, "1280 px", false),
            new LocChoice<int>(800, "800 px", false),
            new LocChoice<int>(CustomSize, "ConvSizeCustom")
        ];
        ResizeKinds =
        [
            new LocChoice<ResizeKind>(ResizeKind.LongestSide, "ConvResizeLongest"),
            new LocChoice<ResizeKind>(ResizeKind.Width, "ConvResizeWidth"),
            new LocChoice<ResizeKind>(ResizeKind.Height, "ConvResizeHeight"),
            new LocChoice<ResizeKind>(ResizeKind.Percent, "ConvResizePercent")
        ];
        _resizeBy = ResizeKinds[0];

        var preset = request.Preset ?? ConversionPreset.ToJpeg with { SkipSameFormat = false };
        ApplyPreset(preset);
        _presetId = preset.Id;
        Quiet = request.Quiet;
        Title = request.Action switch
        {
            CliAction.Compress => Loc.F("ConvTitleCompress", Loc.T("ConvPreset_" + preset.Id)),
            CliAction.Convert => Loc.F("ConvTitleConvert", SupportedFormats.Extension(preset.Format).TrimStart('.').ToUpperInvariant()),
            CliAction.Batch => Loc.T("ConvTitleBatch"),
            _ => Loc.T("ConvTitleDialog")
        };
    }

    private string _presetId;

    public ObservableCollection<ConvertItem> Items { get; } = [];

    public string Title { get; }

    public bool IsDialog { get; }

    /// <summary>The convert dialog offers the "Slideshow video" part (not the batch dialog or quick actions).</summary>
    public bool CanSlideshow { get; }

    /// <summary>"Slideshow video" part instead of converting pictures.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPicturesTab))]
    private bool _isSlideshowTab;

    public bool IsPicturesTab { get => !IsSlideshowTab; set { if (value) IsSlideshowTab = false; } }

    private SlideshowExportViewModel? _slideshow;

    public SlideshowExportViewModel Slideshow => _slideshow ??= new SlideshowExportViewModel(() => Items.Select(i => i.Path).ToList());

    public bool Quiet { get; }

    /// <summary>Options can be changed (dialog mode, before the start).</summary>
    public bool CanEditOptions => IsDialog && !IsRunning && !IsFinished;

    public string CountText => Loc.F("ConvCount", Items.Count);

    // ------------------------------------------------------------------------------------------------ options

    public IReadOnlyList<LocChoice<OutputFormat>> Formats { get; }

    public IReadOnlyList<LocChoice<int>> Sizes { get; }

    /// <summary>"Custom …" in the size list: shows the value field and the kind (longest side, width, height, percent).</summary>
    public const int CustomSize = -1;

    public IReadOnlyList<LocChoice<ResizeKind>> ResizeKinds { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CustomUnit), nameof(CustomMaximum))]
    private LocChoice<ResizeKind> _resizeBy;

    [ObservableProperty]
    private decimal _customValue = 1600;

    public bool IsCustomSize => Size?.Value == CustomSize;

    public string CustomUnit => ResizeBy.Value == ResizeKind.Percent ? "%" : "px";

    public decimal CustomMaximum => ResizeBy.Value == ResizeKind.Percent ? 1000 : 65535;

    partial void OnResizeByChanged(LocChoice<ResizeKind> value)
    {
        if (value.Value == ResizeKind.Percent && CustomValue > 1000)
        {
            CustomValue = 50;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuality))]
    private LocChoice<OutputFormat> _format = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QualityText))]
    private int _quality = 90;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomSize))]
    private LocChoice<int> _size = null!;

    [ObservableProperty]
    private bool _removeMetadata;

    [ObservableProperty]
    private bool _keepDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesOutputFolder), nameof(OutputFolderText))]
    private string? _outputFolder;

    [ObservableProperty]
    private string _namePattern = "{name}";

    public bool HasQuality => Format.Value is OutputFormat.Jpeg or OutputFormat.Webp;

    public string QualityText => Loc.F("ConvQuality", Quality);

    public bool UsesOutputFolder => OutputFolder is not null;

    public string OutputFolderText => OutputFolder ?? Loc.T("ConvNextToOriginal");

    public string NamePreview => Items.Count == 0 ? "" : Loc.F("ConvExample",
        System.IO.Path.GetFileName(Converter.TargetPath(Items[0].Path, BuildPreset(), Format.Value, _ => false)));

    partial void OnFormatChanged(LocChoice<OutputFormat> value) => OnPropertyChanged(nameof(NamePreview));

    partial void OnNamePatternChanged(string value) => OnPropertyChanged(nameof(NamePreview));

    private void ApplyPreset(ConversionPreset preset)
    {
        Format = Formats.First(f => f.Value == preset.Format);
        Quality = preset.Quality;
        Size = Sizes.FirstOrDefault(s => s.Value == preset.MaxSide) ?? Sizes[0];
        RemoveMetadata = preset.Metadata == MetadataMode.Remove;
        KeepDate = preset.KeepFileDate;
        OutputFolder = preset.OutputFolder;
        NamePattern = preset.NamePattern;
        _presetId = preset.Id;
        OnPropertyChanged(nameof(NamePreview));
    }

    [RelayCommand]
    private void UsePreset(string id)
    {
        if (ConversionPreset.Find(id) is { } preset && CanEditOptions)
        {
            ApplyPreset(preset);
        }
    }

    [RelayCommand]
    private void ResetFolder() => OutputFolder = null;

    private ConversionPreset BuildPreset()
    {
        var basis = ConversionPreset.Find(_presetId) ?? ConversionPreset.ToJpeg;
        return basis with
        {
            Format = Format.Value,
            Quality = Quality,
            MaxSide = IsCustomSize ? 0 : Size.Value,
            Resize = ResizeBy.Value,
            Size = IsCustomSize ? (int)CustomValue : 0,
            Metadata = RemoveMetadata ? MetadataMode.Remove : MetadataMode.Keep,
            KeepFileDate = KeepDate,
            OutputFolder = OutputFolder,
            NamePattern = NamePattern,
            // In the dialog the user picked the format on purpose: re-encode also files that already have it.
            SkipSameFormat = !IsDialog && basis.SkipSameFormat,
            Id = Format.Value == basis.Format ? basis.Id : "custom"
        };
    }

    // ------------------------------------------------------------------------------------------------ batch editing

    /// <summary>Apply edits (copied settings or a saved recipe) to every picture before it is written.</summary>
    [ObservableProperty]
    private bool _useRecipe;

    public ObservableCollection<RecipeChoice> Recipes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecipe), nameof(CanDeleteRecipe), nameof(RecipeHasAdjust), nameof(RecipeHasLook), nameof(RecipeHasStyle), nameof(RecipeHasEffects))]
    private RecipeChoice? _selectedRecipe;

    public bool HasRecipe => SelectedRecipe is not null;

    public bool HasRecipes => Recipes.Count > 0;

    public bool CanDeleteRecipe => SelectedRecipe is { IsSaved: true } && CanEditOptions;

    public bool RecipeHasAdjust => SelectedRecipe?.Recipe.Parts.HasFlag(RecipeParts.Adjust) == true;
    public bool RecipeHasLook => SelectedRecipe?.Recipe.Parts.HasFlag(RecipeParts.Look) == true;
    public bool RecipeHasStyle => SelectedRecipe?.Recipe.Parts.HasFlag(RecipeParts.Style) == true;
    public bool RecipeHasEffects => SelectedRecipe?.Recipe.Parts.HasFlag(RecipeParts.Effects) == true;

    [ObservableProperty]
    private bool _applyAdjust = true;

    [ObservableProperty]
    private bool _applyLook = true;

    [ObservableProperty]
    private bool _applyStyle = true;

    [ObservableProperty]
    private bool _applyEffects = true;

    private void LoadRecipes(string? preferred)
    {
        Recipes.Clear();
        if (RecipeService.Copied is { } copied)
        {
            Recipes.Add(new RecipeChoice(copied, Loc.T("ConvRecipeCopied"), false));
        }

        foreach (var r in RecipeService.Store.List())
        {
            Recipes.Add(new RecipeChoice(r, r.Name, true));
        }

        if (preferred is not null && RecipeService.Find(preferred) is { } found
            && Recipes.FirstOrDefault(c => c.IsSaved && string.Equals(c.Recipe.Name, found.Name, StringComparison.CurrentCultureIgnoreCase)) is null)
        {
            Recipes.Add(new RecipeChoice(found, string.IsNullOrWhiteSpace(found.Name) ? System.IO.Path.GetFileNameWithoutExtension(preferred) : found.Name, false));
        }

        SelectedRecipe = preferred is null
            ? Recipes.FirstOrDefault()
            : Recipes.FirstOrDefault(c => string.Equals(c.Recipe.Name, preferred, StringComparison.CurrentCultureIgnoreCase) || c.Label == System.IO.Path.GetFileNameWithoutExtension(preferred))
              ?? Recipes.LastOrDefault();
        OnPropertyChanged(nameof(HasRecipes));
    }

    [RelayCommand]
    private void DeleteRecipe()
    {
        if (SelectedRecipe is not { IsSaved: true } choice)
        {
            return;
        }

        try
        {
            RecipeService.Store.Delete(choice.Recipe.Name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            PICTUREit.Core.Diagnostics.Log.Warn($"Delete recipe: {e.Message}");
        }

        LoadRecipes(null);
    }

    /// <summary>The recipe with only the parts ticked in the dialog (null = no editing).</summary>
    private EditRecipe? ChosenRecipe()
    {
        if (!UseRecipe || SelectedRecipe is not { } choice)
        {
            return null;
        }

        var parts = RecipeParts.None;
        parts |= ApplyAdjust ? RecipeParts.Adjust : 0;
        parts |= ApplyLook ? RecipeParts.Look : 0;
        parts |= ApplyStyle ? RecipeParts.Style : 0;
        parts |= ApplyEffects ? RecipeParts.Effects : 0;
        var recipe = choice.Recipe with { Parts = choice.Recipe.Parts & parts };
        return recipe.Parts == RecipeParts.None ? null : recipe;
    }

    // ------------------------------------------------------------------------------------------------ run

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditOptions), nameof(ShowStart), nameof(ShowCancel), nameof(ShowClose))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private bool _isRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditOptions), nameof(ShowStart), nameof(ShowCancel), nameof(ShowClose))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private bool _isFinished;

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private string _summary = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenFolderCommand))]
    private int _doneCount;

    public bool ShowStart => IsDialog && !IsRunning && !IsFinished;

    public bool ShowCancel => IsRunning;

    public bool ShowClose => !IsRunning && (IsFinished || !IsDialog);

    /// <summary>Raised when the window should close (quiet run without problems, Close button).</summary>
    public event Action? CloseRequested;

    private bool CanStart() => !IsRunning && !IsFinished && Items.Count > 0;

    [RelayCommand(CanExecute = nameof(CanStart))]
    public async Task StartAsync()
    {
        if (!CanStart())
        {
            return;
        }

        IsRunning = true;
        _cts = new CancellationTokenSource();
        var preset = BuildPreset();
        var files = Items.Select(i => i.Path).ToArray();
        var byPath = Items.GroupBy(i => i.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var finished = 0;
        long before = 0, after = 0;
        var progress = new Progress<ConversionResult>(r =>
        {
            // Progress<T> posts to the UI thread (captured context).
            if (byPath.TryGetValue(r.Source, out var item))
            {
                Show(item, r);
            }

            finished++;
            if (r.Status == ConversionStatus.Done)
            {
                before += r.SourceBytes;
                after += r.TargetBytes;
            }

            Progress = (double)finished / files.Length;
            UpdateSummary(before, after);
        });

        foreach (var item in Items)
        {
            item.State = ConvertItemState.Running;
        }

        var recipe = ChosenRecipe();
        var edit = recipe is null ? null : RecipeService.EditStep(recipe);
        var results = await Task.Run(() => BatchConverter.RunAsync(files, preset, progress, _cts.Token, edit: edit));
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background); // let the last progress posts run
        foreach (var r in results)
        {
            if (byPath.TryGetValue(r.Source, out var item) && item.State == ConvertItemState.Running)
            {
                Show(item, r);
            }
        }

        IsRunning = false;
        IsFinished = true;
        Progress = 1;
        UpdateSummary(before, after);
        PICTUREit.Core.Diagnostics.Log.Info($"Convert ({preset.Id}): {DoneCount} of {files.Length} done");
        if (Quiet && Items.All(i => i.State is ConvertItemState.Done or ConvertItemState.Skipped))
        {
            CloseRequested?.Invoke();
        }
    }

    private void Show(ConvertItem item, ConversionResult r)
    {
        item.Target = r.Target;
        item.State = r.Status switch
        {
            ConversionStatus.Done => ConvertItemState.Done,
            ConversionStatus.Skipped => ConvertItemState.Skipped,
            ConversionStatus.Canceled => ConvertItemState.Skipped,
            _ => ConvertItemState.Failed
        };
        var note = r.Note == ConversionNote.None ? null : Loc.T("ConvNote_" + r.Note);
        item.Detail = r.Status switch
        {
            ConversionStatus.Done => "→ " + System.IO.Path.GetFileName(r.Target) + (note is null ? "" : " · " + note),
            ConversionStatus.Canceled => Loc.T("ConvCanceled"),
            _ => note ?? r.Detail ?? ""
        };
        item.SizeText = r.Status == ConversionStatus.Done ? $"{Bytes(r.SourceBytes)} → {Bytes(r.TargetBytes)}" : "";
        DoneCount = Items.Count(i => i.State == ConvertItemState.Done);
    }

    private void UpdateSummary(long before, long after)
    {
        var skipped = Items.Count(i => i.State == ConvertItemState.Skipped);
        var failed = Items.Count(i => i.State == ConvertItemState.Failed);
        Summary = Loc.F("ConvSummary", DoneCount, Items.Count, skipped, failed)
                  + (DoneCount > 0 ? " · " + Bytes(before) + " → " + Bytes(after) : "");
    }

    internal static string Bytes(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes} B"
    };

    [RelayCommand]
    private void Cancel()
    {
        if (IsRunning)
        {
            _cts?.Cancel();
        }
        else
        {
            CloseRequested?.Invoke();
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();

    private bool CanOpenFolder() => DoneCount > 0;

    /// <summary>Shows the first result in Explorer (selected).</summary>
    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private void OpenFolder()
    {
        var target = Items.FirstOrDefault(i => i.Target is not null && i.State == ConvertItemState.Done)?.Target;
        if (target is not null && OperatingSystem.IsWindows())
        {
            PICTUREit.Platform.Windows.Shell.ShellActions.ShowInExplorer(target);
        }
    }
}

/// <summary>Entry of the recipe list: the copied settings or a saved recipe.</summary>
public sealed record RecipeChoice(EditRecipe Recipe, string Label, bool IsSaved);
