using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Controls;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Editing;

namespace PICTUREit.App.ViewModels;

/// <summary>One colour range of the HSL section (round colour button).</summary>
public sealed partial class HslBandItem : ObservableObject
{
    public required int Index { get; init; }

    public required IBrush Brush { get; init; }

    public string Label => Loc.T("Hsl." + HslMix.Names[Index]);

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isChanged;
}

public sealed partial class EditViewModel
{
    private sealed record RenderResult(Bitmap Bitmap, HistogramData? Histogram, Bitmap? Before);

    // ------------------------------------------------------------------------------------------------ before / after split

    /// <summary>Split view: original left of a line, the edit right of it.</summary>
    [ObservableProperty]
    private bool _showSplit;

    /// <summary>Original in the geometry of the preview (left half of the split).</summary>
    [ObservableProperty]
    private Bitmap? _splitOriginal;

    partial void OnShowSplitChanged(bool value) => Render(immediate: true);

    /// <summary>Split view only where the preview shows the finished geometry.</summary>
    public bool CanSplit => Tab is not (EditTab.Crop or EditTab.Local);

    // ------------------------------------------------------------------------------------------------ histogram

    public bool ShowHistogram
    {
        get => AppServices.Settings.ShowHistogram;
        set
        {
            AppServices.Settings.ShowHistogram = value;
            AppServices.SaveSettings();
            OnPropertyChanged();
            Render(immediate: true);
        }
    }

    [ObservableProperty]
    private HistogramData? _histogram;

    // ------------------------------------------------------------------------------------------------ HSL per colour

    private static readonly Color[] HslColors =
    [
        Color.Parse("#E5484D"), Color.Parse("#F08A24"), Color.Parse("#E8C547"), Color.Parse("#46A758"),
        Color.Parse("#2EB8B8"), Color.Parse("#3B82F6"), Color.Parse("#8E4EC6"), Color.Parse("#D6409F")
    ];

    public ObservableCollection<HslBandItem> HslBands { get; } = new(Enumerable.Range(0, 8).Select(i =>
        new HslBandItem { Index = i, Brush = new SolidColorBrush(HslColors[i]), IsSelected = i == 0 }));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HslHue), nameof(HslSaturation), nameof(HslLuminance), nameof(HslBandName))]
    private int _hslBand;

    partial void OnHslBandChanged(int value)
    {
        foreach (var b in HslBands)
        {
            b.IsSelected = b.Index == value;
        }
    }

    public string HslBandName => Loc.T("Hsl." + HslMix.Names[HslBand]);

    [RelayCommand]
    private void SelectHslBand(HslBandItem? item)
    {
        if (item is not null)
        {
            HslBand = item.Index;
        }
    }

    private HslBand CurrentBand => (State.Adjust.Hsl ?? HslMix.None)[HslBand];

    private void SetBand(Func<HslBand, HslBand> change, string key)
    {
        var mix = State.Adjust.Hsl ?? HslMix.None;
        Adjust(a => a with { Hsl = mix.With(HslBand, change(mix[HslBand])) }, key + HslBand);
        SyncHslMarks();
    }

    public int HslHue { get => CurrentBand.Hue; set => SetBand(b => b with { Hue = Math.Clamp(value, -100, 100) }, nameof(HslHue)); }
    public int HslSaturation { get => CurrentBand.Saturation; set => SetBand(b => b with { Saturation = Math.Clamp(value, -100, 100) }, nameof(HslSaturation)); }
    public int HslLuminance { get => CurrentBand.Luminance; set => SetBand(b => b with { Luminance = Math.Clamp(value, -100, 100) }, nameof(HslLuminance)); }

    public bool HasHsl => !(State.Adjust.Hsl ?? HslMix.None).IsNeutral;

    [RelayCommand]
    private void ResetHsl()
    {
        Adjust(a => a with { Hsl = HslMix.None }, null!);
        SyncHslMarks();
    }

    /// <summary>A dot on the colour buttons that carry a change.</summary>
    private void SyncHslMarks()
    {
        var mix = State.Adjust.Hsl ?? HslMix.None;
        foreach (var b in HslBands)
        {
            b.IsChanged = !mix[b.Index].IsNeutral;
        }
    }

    [ObservableProperty]
    private bool _hslOpen;

    // ------------------------------------------------------------------------------------------------ recipes: parts only

    [RelayCommand]
    private void ApplyRecipeColor(RecipeItem? item) => ApplyRecipeParts(item, RecipeParts.Adjust);

    [RelayCommand]
    private void ApplyRecipeLooks(RecipeItem? item) => ApplyRecipeParts(item, RecipeParts.Look | RecipeParts.Style);

    [RelayCommand]
    private void ApplyRecipeEffects(RecipeItem? item) => ApplyRecipeParts(item, RecipeParts.Effects);

    private void ApplyRecipeParts(RecipeItem? item, RecipeParts parts)
    {
        if (item is null)
        {
            return;
        }

        var recipe = item.Recipe with { Parts = item.Recipe.Parts & parts };
        if (recipe.Parts == RecipeParts.None)
        {
            _main.ShowToast(Loc.F("ToastRecipeNoPart", item.Recipe.Name), true);
            return;
        }

        Change(recipe.ApplyTo(State));
        SyncSelectionWithState();
        _main.ShowToast(Loc.F("ToastRecipeApplied", item.Recipe.Name));
    }
}
