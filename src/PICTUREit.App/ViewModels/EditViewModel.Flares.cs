using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Diagnostics;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.App.ViewModels;

/// <summary>Flare tile (preset) of the Looks tab.</summary>
public sealed partial class FlareItem : ObservableObject
{
    public required FlarePreset? Preset { get; init; }

    public required string Label { get; init; }

    [ObservableProperty]
    private Bitmap? _preview;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Saved recipe as a tile of the Looks tab.</summary>
public sealed partial class RecipeItem : ObservableObject
{
    public required EditRecipe Recipe { get; init; }

    public string Label => Recipe.Name;

    [ObservableProperty]
    private Bitmap? _preview;

    [ObservableProperty]
    private bool _isFavorite;

    public string FavoriteKey => "recipe:" + Recipe.Name;
}

public sealed partial class EditViewModel
{
    // ------------------------------------------------------------------------------------------------ flares

    public ObservableCollection<FlareItem> FlareItems { get; } = [];

    private void LoadFlares()
    {
        FlareItems.Clear();
        FlareItems.Add(new FlareItem { Preset = null, Label = Loc.T("FilterNone"), IsSelected = SelFlare.IsNeutral });
        if (SelectedFlare < 0 && State.FlareLayers.Length > 0)
        {
            SelectedFlare = State.FlareLayers.Length - 1;
        }

        foreach (var preset in FlarePresets.All)
        {
            FlareItems.Add(new FlareItem { Preset = preset, Label = Loc.T("FlarePreset." + preset.Id), IsSelected = SelFlare.PresetId == preset.Id });
        }

        RenderFlarePreviewsAsync().Forget("RenderFlarePreviewsAsync");
    }

    private async Task RenderFlarePreviewsAsync()
    {
        if (_proxy is not { } proxy)
        {
            return;
        }

        var items = FlareItems.ToList();
        var orientation = State.Orientation;
        await Task.Run(() =>
        {
            using var small = BitmapOps.ResizeToFit(proxy, 112);
            using var oriented = orientation.ApplyTo(small);
            foreach (var item in items)
            {
                if (_disposed)
                {
                    return;
                }

                using var copy = oriented.Copy();
                if (item.Preset is { } p)
                {
                    FlareRenderer.Apply(copy, p.Values with { X = 0.3, Y = 0.3 });
                }

                var bitmap = BitmapConvert.ToAvalonia(copy);
                Dispatcher.UIThread.Post(() =>
                {
                    if (_disposed)
                    {
                        bitmap.Dispose();
                        return;
                    }

                    var old = item.Preview;
                    item.Preview = bitmap;
                    old?.Dispose();
                });
            }
        });
    }

    /// <summary>Tile click: the preset for the selected layer (position, name and visibility stay); a new layer when there is none; "None" removes the selected layer.</summary>
    public void SelectFlare(FlareItem item)
    {
        foreach (var f in FlareItems)
        {
            f.IsSelected = ReferenceEquals(f, item);
        }

        if (item.Preset is not { } p)
        {
            DeleteFlareAt(SelectedFlare);
            return;
        }

        if (!HasFlare)
        {
            AddFlareAt(0.25, 0.25, p.Values);
            return;
        }

        var s = SelFlare;
        ReplaceFlare(SelectedFlare, p.Values with { X = s.X, Y = s.Y, Name = s.Name, Visible = s.Visible, BehindSubject = s.BehindSubject }, null);
    }

    private void Flare(Func<LensFlare, LensFlare> change, string key)
    {
        if (!SelFlare.IsNeutral)
        {
            ReplaceFlare(SelectedFlare, change(SelFlare), key);
        }
    }

    public bool HasFlare => !SelFlare.IsNeutral;

    [ObservableProperty]
    private bool _flareOpenLight = true;
    public int FlareIntensity { get => SelFlare.Intensity; set => Flare(f => f with { Intensity = Math.Clamp(value, 1, 100) }, nameof(FlareIntensity)); }
    public int FlareSize { get => SelFlare.Size; set => Flare(f => f with { Size = Math.Clamp(value, 10, 200) }, nameof(FlareSize)); }
    public int FlareWarmth { get => SelFlare.Warmth; set => Flare(f => f with { Warmth = Math.Clamp(value, -100, 100) }, nameof(FlareWarmth)); }
    public int FlareGlow { get => SelFlare.Glow; set => Flare(f => f with { Glow = Math.Clamp(value, 0, 100) }, nameof(FlareGlow)); }
    public int FlareCoreSize { get => SelFlare.CoreSize; set => Flare(f => f with { CoreSize = Math.Clamp(value, 10, 300) }, nameof(FlareCoreSize)); }
    public int FlareTintAmount { get => SelFlare.TintAmount; set => Flare(f => f with { TintAmount = Math.Clamp(value, 0, 100) }, nameof(FlareTintAmount)); }
    public int FlareTintHue { get => SelFlare.TintHue; set => Flare(f => f with { TintHue = Math.Clamp(value, 0, 359) }, nameof(FlareTintHue)); }
    public bool FlareBehindSubject { get => SelFlare.BehindSubject; set => Flare(f => f with { BehindSubject = value }, nameof(FlareBehindSubject)); }
    [ObservableProperty]
    private bool _flareOpenRing;
    public int FlareRing { get => SelFlare.Ring; set => Flare(f => f with { Ring = Math.Clamp(value, 0, 100) }, nameof(FlareRing)); }
    public int FlareRingRadius { get => SelFlare.RingRadius; set => Flare(f => f with { RingRadius = Math.Clamp(value, 20, 250) }, nameof(FlareRingRadius)); }
    public int FlareRingWidth { get => SelFlare.RingWidth; set => Flare(f => f with { RingWidth = Math.Clamp(value, 5, 100) }, nameof(FlareRingWidth)); }
    public int FlareRingRainbow { get => SelFlare.RingRainbow; set => Flare(f => f with { RingRainbow = Math.Clamp(value, 0, 100) }, nameof(FlareRingRainbow)); }
    public int FlareRingBlur { get => SelFlare.RingBlur; set => Flare(f => f with { RingBlur = Math.Clamp(value, 0, 100) }, nameof(FlareRingBlur)); }
    [ObservableProperty]
    private bool _flareOpenRays;
    public int FlareRays { get => SelFlare.Rays; set => Flare(f => f with { Rays = Math.Clamp(value, 0, 100) }, nameof(FlareRays)); }
    public int FlareRayCount { get => SelFlare.RayCount; set => Flare(f => f with { RayCount = Math.Clamp(value, 2, 64) }, nameof(FlareRayCount)); }
    public int FlareRayLength { get => SelFlare.RayLength; set => Flare(f => f with { RayLength = Math.Clamp(value, 10, 250) }, nameof(FlareRayLength)); }
    public int FlareRayThickness { get => SelFlare.RayThickness; set => Flare(f => f with { RayThickness = Math.Clamp(value, 10, 300) }, nameof(FlareRayThickness)); }
    public int FlareRayRandom { get => SelFlare.RayRandom; set => Flare(f => f with { RayRandom = Math.Clamp(value, 0, 100) }, nameof(FlareRayRandom)); }
    public int FlareRayBlur { get => SelFlare.RayBlur; set => Flare(f => f with { RayBlur = Math.Clamp(value, 0, 100) }, nameof(FlareRayBlur)); }
    public int FlareRotation { get => (int)Math.Round(SelFlare.Rotation); set => Flare(f => f with { Rotation = Math.Clamp(value, -180, 180) }, nameof(FlareRotation)); }
    public IReadOnlyList<LocChoice<RayStyle>> FlareRayStyleChoices { get; } = [new(RayStyle.Needles, "FlareOpt.Needles"), new(RayStyle.Wedges, "FlareOpt.Wedges"), new(RayStyle.Star, "FlareOpt.Star")];
    public LocChoice<RayStyle>? FlareRayStyleChoice { get => FlareRayStyleChoices.FirstOrDefault(c => c.Value == SelFlare.RayStyle); set { if (value is not null && value.Value != SelFlare.RayStyle) Flare(f => f with { RayStyle = value.Value }, null!); } }
    [ObservableProperty]
    private bool _flareOpenStreak;
    public int FlareStreak { get => SelFlare.Streak; set => Flare(f => f with { Streak = Math.Clamp(value, 0, 100) }, nameof(FlareStreak)); }
    public int FlareStreakLength { get => SelFlare.StreakLength; set => Flare(f => f with { StreakLength = Math.Clamp(value, 10, 250) }, nameof(FlareStreakLength)); }
    public int FlareStreakThickness { get => SelFlare.StreakThickness; set => Flare(f => f with { StreakThickness = Math.Clamp(value, 10, 300) }, nameof(FlareStreakThickness)); }
    public int FlareStreakBlur { get => SelFlare.StreakBlur; set => Flare(f => f with { StreakBlur = Math.Clamp(value, 0, 100) }, nameof(FlareStreakBlur)); }
    public int FlareStreakAngle { get => (int)Math.Round(SelFlare.StreakAngle); set => Flare(f => f with { StreakAngle = Math.Clamp(value, -90, 90) }, nameof(FlareStreakAngle)); }
    public IReadOnlyList<LocChoice<StreakStyle>> FlareStreakStyleChoices { get; } = [new(StreakStyle.Single, "FlareOpt.Single"), new(StreakStyle.Double, "FlareOpt.Double"), new(StreakStyle.Lines, "FlareOpt.Lines")];
    public LocChoice<StreakStyle>? FlareStreakStyleChoice { get => FlareStreakStyleChoices.FirstOrDefault(c => c.Value == SelFlare.StreakStyle); set { if (value is not null && value.Value != SelFlare.StreakStyle) Flare(f => f with { StreakStyle = value.Value }, null!); } }
    public IReadOnlyList<LocChoice<StreakColor>> FlareStreakColorChoices { get; } = [new(StreakColor.Light, "FlareOpt.Light"), new(StreakColor.Blue, "FlareOpt.Blue"), new(StreakColor.Warm, "FlareOpt.Warm")];
    public LocChoice<StreakColor>? FlareStreakColorChoice { get => FlareStreakColorChoices.FirstOrDefault(c => c.Value == SelFlare.StreakColor); set { if (value is not null && value.Value != SelFlare.StreakColor) Flare(f => f with { StreakColor = value.Value }, null!); } }
    [ObservableProperty]
    private bool _flareOpenGhosts;
    public int FlareGhosts { get => SelFlare.Ghosts; set => Flare(f => f with { Ghosts = Math.Clamp(value, 0, 16) }, nameof(FlareGhosts)); }
    public int FlareGhostIntensity { get => SelFlare.GhostIntensity; set => Flare(f => f with { GhostIntensity = Math.Clamp(value, 0, 100) }, nameof(FlareGhostIntensity)); }
    public int FlareGhostSizeMin { get => SelFlare.GhostSizeMin; set => Flare(f => f with { GhostSizeMin = Math.Clamp(value, 1, 100) }, nameof(FlareGhostSizeMin)); }
    public int FlareGhostSizeMax { get => SelFlare.GhostSizeMax; set => Flare(f => f with { GhostSizeMax = Math.Clamp(value, 1, 100) }, nameof(FlareGhostSizeMax)); }
    public int FlareGhostSpread { get => SelFlare.GhostSpread; set => Flare(f => f with { GhostSpread = Math.Clamp(value, 20, 200) }, nameof(FlareGhostSpread)); }
    public int FlareGhostAspect { get => SelFlare.GhostAspect; set => Flare(f => f with { GhostAspect = Math.Clamp(value, 20, 100) }, nameof(FlareGhostAspect)); }
    public int FlareGhostBlur { get => SelFlare.GhostBlur; set => Flare(f => f with { GhostBlur = Math.Clamp(value, 0, 100) }, nameof(FlareGhostBlur)); }
    public int FlareGhostFringe { get => SelFlare.GhostFringe; set => Flare(f => f with { GhostFringe = Math.Clamp(value, 0, 100) }, nameof(FlareGhostFringe)); }
    public IReadOnlyList<LocChoice<GhostShape>> FlareGhostShapeChoices { get; } = [new(GhostShape.Mixed, "FlareOpt.Mixed"), new(GhostShape.Circle, "FlareOpt.Circle"), new(GhostShape.Oval, "FlareOpt.Oval"), new(GhostShape.Hexagon, "FlareOpt.Hexagon"), new(GhostShape.Octagon, "FlareOpt.Octagon"), new(GhostShape.Ring, "FlareOpt.Ring")];
    public LocChoice<GhostShape>? FlareGhostShapeChoice { get => FlareGhostShapeChoices.FirstOrDefault(c => c.Value == SelFlare.GhostShape); set { if (value is not null && value.Value != SelFlare.GhostShape) Flare(f => f with { GhostShape = value.Value }, null!); } }
    public IReadOnlyList<LocChoice<GhostFill>> FlareGhostFillChoices { get; } = [new(GhostFill.Filled, "FlareOpt.Filled"), new(GhostFill.Edge, "FlareOpt.Edge"), new(GhostFill.Hollow, "FlareOpt.Hollow")];
    public LocChoice<GhostFill>? FlareGhostFillChoice { get => FlareGhostFillChoices.FirstOrDefault(c => c.Value == SelFlare.GhostFill); set { if (value is not null && value.Value != SelFlare.GhostFill) Flare(f => f with { GhostFill = value.Value }, null!); } }
    public IReadOnlyList<LocChoice<GhostColor>> FlareGhostColorChoices { get; } = [new(GhostColor.Colorful, "FlareOpt.Colorful"), new(GhostColor.Tinted, "FlareOpt.Tinted"), new(GhostColor.Mono, "FlareOpt.Mono")];
    public LocChoice<GhostColor>? FlareGhostColorChoice { get => FlareGhostColorChoices.FirstOrDefault(c => c.Value == SelFlare.GhostColor); set { if (value is not null && value.Value != SelFlare.GhostColor) Flare(f => f with { GhostColor = value.Value }, null!); } }
    public bool FlareUseAxis { get => SelFlare.UseAxis; set => Flare(f => f with { UseAxis = value }, nameof(FlareUseAxis)); }
    [ObservableProperty]
    private bool _flareOpenDirt;
    public int FlareDirt { get => SelFlare.Dirt; set => Flare(f => f with { Dirt = Math.Clamp(value, 0, 100) }, nameof(FlareDirt)); }
    public int FlareDirtBlur { get => SelFlare.DirtBlur; set => Flare(f => f with { DirtBlur = Math.Clamp(value, 0, 100) }, nameof(FlareDirtBlur)); }
    public int FlareDirtGrunge { get => SelFlare.DirtGrunge; set => Flare(f => f with { DirtGrunge = Math.Clamp(value, 0, 100) }, nameof(FlareDirtGrunge)); }
    public int FlareDirtScale { get => SelFlare.DirtScale; set => Flare(f => f with { DirtScale = Math.Clamp(value, 20, 200) }, nameof(FlareDirtScale)); }
    public int FlareDirtDensity { get => SelFlare.DirtDensity; set => Flare(f => f with { DirtDensity = Math.Clamp(value, 20, 200) }, nameof(FlareDirtDensity)); }
    public IReadOnlyList<LocChoice<DirtKind>> FlareDirtKindChoices { get; } = [new(DirtKind.Smudges, "FlareOpt.Smudges"), new(DirtKind.Dust, "FlareOpt.Dust"), new(DirtKind.Fingerprint, "FlareOpt.Fingerprint"), new(DirtKind.Scratches, "FlareOpt.Scratches")];
    public LocChoice<DirtKind>? FlareDirtKindChoice { get => FlareDirtKindChoices.FirstOrDefault(c => c.Value == SelFlare.DirtKind); set { if (value is not null && value.Value != SelFlare.DirtKind) Flare(f => f with { DirtKind = value.Value }, null!); } }
    public bool FlareDirtLightOnly { get => SelFlare.DirtLightOnly; set => Flare(f => f with { DirtLightOnly = value }, nameof(FlareDirtLightOnly)); }
    [ObservableProperty]
    private bool _flareOpenRain;
    public int FlareRain { get => SelFlare.Rain; set => Flare(f => f with { Rain = Math.Clamp(value, 0, 100) }, nameof(FlareRain)); }
    public int FlareRainSize { get => SelFlare.RainSize; set => Flare(f => f with { RainSize = Math.Clamp(value, 30, 300) }, nameof(FlareRainSize)); }
    public int FlareRainVariation { get => SelFlare.RainVariation; set => Flare(f => f with { RainVariation = Math.Clamp(value, 0, 100) }, nameof(FlareRainVariation)); }
    public int FlareRainBlur { get => SelFlare.RainBlur; set => Flare(f => f with { RainBlur = Math.Clamp(value, 0, 100) }, nameof(FlareRainBlur)); }
    public int FlareRainRefraction { get => SelFlare.RainRefraction; set => Flare(f => f with { RainRefraction = Math.Clamp(value, 0, 100) }, nameof(FlareRainRefraction)); }
    public int FlareRainHighlight { get => SelFlare.RainHighlight; set => Flare(f => f with { RainHighlight = Math.Clamp(value, 0, 100) }, nameof(FlareRainHighlight)); }
    public int FlareRainStreaks { get => SelFlare.RainStreaks; set => Flare(f => f with { RainStreaks = Math.Clamp(value, 0, 100) }, nameof(FlareRainStreaks)); }
    public bool FlareRainLightOnly { get => SelFlare.RainLightOnly; set => Flare(f => f with { RainLightOnly = value }, nameof(FlareRainLightOnly)); }

    /// <summary>Another lens: new pattern of rays, ghosts and dirt.</summary>
    [RelayCommand]
    private void NewFlareSeed() => Flare(f => f with { Seed = Random.Shared.Next(1, 100000) }, "FlareSeed");

    /// <summary>Axis overlay: moves the point the reflections run to.</summary>
    public void SetFlareAxis(double x, double y)
    {
        if (IsFlareLooks && HasFlare && SelFlare.UseAxis)
        {
            Flare(f => f with { AxisX = Math.Clamp(x, -0.2, 1.2), AxisY = Math.Clamp(y, -0.2, 1.2) }, "FlareAxis");
        }
    }

    /// <summary>Puts the light on the brightest point of the picture (geometry of the result, smoothed).</summary>
    [RelayCommand]
    private async Task PlaceFlareOnBrightest()
    {
        if (_proxy is not { } proxy || !HasFlare)
        {
            return;
        }

        var geometry = EditState.Initial with { Orientation = State.Orientation, Straighten = State.Straighten, Crop = State.Crop };
        var spot = await Task.Run(() =>
        {
            using var small = BitmapOps.ResizeToFit(proxy, 160);
            using var shaped = EditRenderer.TryRender(small, geometry, (double)small.Width / proxy.Width * _proxyScale, null);
            return shaped is null ? ((double, double)?)null : FlareSpot.Brightest(shaped);
        });
        if (spot is { } s)
        {
            Flare(f => f with { X = s.Item1, Y = s.Item2 }, "FlarePosition");
        }
    }

    /// <summary>Flare overlay or click in the picture: moves the light source.</summary>
    public void SetFlarePosition(double x, double y)
    {
        if (IsFlareLooks && HasFlare)
        {
            Flare(f => f with { X = Math.Clamp(x, -0.2, 1.2), Y = Math.Clamp(y, -0.2, 1.2) }, "FlarePosition");
        }
    }

    // ------------------------------------------------------------------------------------------------ recipes in the Looks tab

    public ObservableCollection<RecipeItem> RecipeItems { get; } = [];

    public ObservableCollection<RecipeItem> VisibleRecipes { get; } = [];

    /// <summary>Recipes section under the looks (all, favourites or "Recipes" chosen).</summary>
    public bool ShowRecipes => LookCategory?.Value is "All" or "Favorites" or "Recipes" && (VisibleRecipes.Count > 0 || LookCategory?.Value == "Recipes");

    /// <summary>"Recipes" chosen: no look tiles above the recipes.</summary>
    public bool ShowLookTiles => LookCategory?.Value != "Recipes";

    public bool HasNoRecipes => RecipeItems.Count == 0;

    private void LoadRecipes()
    {
        RecipeItems.Clear();
        foreach (var recipe in RecipeService.Store.List())
        {
            var item = new RecipeItem { Recipe = recipe };
            item.IsFavorite = Favorites.Has(item.FavoriteKey);
            RecipeItems.Add(item);
        }

        UpdateVisibleRecipes();
        RenderRecipePreviewsAsync().Forget("RenderRecipePreviewsAsync");
    }

    private void UpdateVisibleRecipes()
    {
        var category = LookCategory?.Value ?? "All";
        VisibleRecipes.Clear();
        foreach (var r in RecipeItems.Where(r => category is "All" or "Recipes" || (category == "Favorites" && r.IsFavorite)))
        {
            VisibleRecipes.Add(r);
        }

        OnPropertyChanged(nameof(ShowRecipes));
        OnPropertyChanged(nameof(ShowLookTiles));
        OnPropertyChanged(nameof(HasNoRecipes));
    }

    private async Task RenderRecipePreviewsAsync()
    {
        if (_proxy is not { } proxy)
        {
            return;
        }

        var items = RecipeItems.ToList();
        var orientation = State.Orientation;
        await Task.Run(() =>
        {
            using var small = BitmapOps.ResizeToFit(proxy, 112);
            foreach (var item in items)
            {
                if (_disposed)
                {
                    return;
                }

                try
                {
                    var state = item.Recipe.ApplyTo(EditState.Initial with { Orientation = orientation });
                    var filter = state.FilterId is { } id ? AppServices.Luts.Find(id)?.Load() : null;
                    using var rendered = EditRenderer.TryRender(small, state, (double)small.Width / proxy.Width * _proxyScale, filter);
                    if (rendered is null)
                    {
                        continue;
                    }

                    var bitmap = BitmapConvert.ToAvalonia(rendered);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (_disposed)
                        {
                            bitmap.Dispose();
                            return;
                        }

                        var old = item.Preview;
                        item.Preview = bitmap;
                        old?.Dispose();
                    });
                }
                catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException)
                {
                    Log.Debug("Recipe preview", e);
                }
            }
        });
    }

    /// <summary>Tile click: applies the recipe (colour, looks, effects; crop and masks stay).</summary>
    public void ApplyRecipe(RecipeItem item)
    {
        Change(item.Recipe.ApplyTo(State));
        SyncSelectionWithState();
        _main.ShowToast(Loc.F("ToastRecipeApplied", item.Recipe.Name));
    }

    [RelayCommand]
    private void ToggleRecipeFavorite(RecipeItem? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsFavorite = Favorites.Toggle(item.FavoriteKey);
        if (LookCategory?.Value == "Favorites")
        {
            UpdateVisibleRecipes();
        }
    }

    [RelayCommand]
    private async Task RenameRecipe(RecipeItem? item)
    {
        if (item is null)
        {
            return;
        }

        var name = await Dialogs.InputAsync(_main.Host.Window, Loc.T("DlgRecipeRename"), "", item.Recipe.Name, Loc.T("BtnRename"), "IconPencilOutline");
        if (name is null || name == item.Recipe.Name)
        {
            return;
        }

        try
        {
            var favorite = item.IsFavorite;
            if (!RecipeService.Store.Rename(item.Recipe, name))
            {
                _main.ShowToast(Loc.F("ErrRecipeExists", name), true);
                return;
            }

            if (favorite)
            {
                Favorites.Toggle(item.FavoriteKey);
                Favorites.Toggle("recipe:" + name);
            }

            LoadRecipes();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _main.ShowToast(Loc.F("ErrSave", e.Message), true);
        }
    }

    [RelayCommand]
    private async Task DeleteRecipe(RecipeItem? item)
    {
        if (item is null)
        {
            return;
        }

        var (ok, _) = await Dialogs.ConfirmAsync(_main.Host.Window, Loc.T("DlgRecipeDelete"), Loc.F("DlgRecipeDeleteText", item.Recipe.Name),
            Loc.T("BtnDelete"), "IconDeleteOutline", danger: true);
        if (!ok)
        {
            return;
        }

        try
        {
            RecipeService.Store.Delete(item.Recipe.Name);
            if (item.IsFavorite)
            {
                Favorites.Toggle(item.FavoriteKey);
            }

            LoadRecipes();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _main.ShowToast(Loc.F("ErrSave", e.Message), true);
        }
    }

    [RelayCommand]
    private async Task ExportRecipe(RecipeItem? item)
    {
        if (item is null)
        {
            return;
        }

        var file = await _main.Host.Window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T("DlgRecipeExport"),
            SuggestedFileName = item.Recipe.Name + RecipeStore.Extension,
            DefaultExtension = RecipeStore.Extension.TrimStart('.'),
            FileTypeChoices = [new FilePickerFileType(Loc.T("FileTypeRecipe")) { Patterns = ["*" + RecipeStore.Extension] }]
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            RecipeStore.Export(item.Recipe, path);
            _main.ShowToast(Loc.F("ToastRecipeExported", item.Recipe.Name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _main.ShowToast(Loc.F("ErrSave", e.Message), true);
        }
    }

    [RelayCommand]
    private async Task ImportRecipes()
    {
        var files = await _main.Host.Window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T("DlgRecipeImport"),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(Loc.T("FileTypeRecipe")) { Patterns = ["*" + RecipeStore.Extension] }]
        });
        var count = 0;
        foreach (var f in files)
        {
            if (f.TryGetLocalPath() is not { } path)
            {
                continue;
            }

            try
            {
                if (RecipeService.Store.Import(path) is not null)
                {
                    count++;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Warn("Recipe import: " + e.Message);
            }
        }

        if (files.Count > 0)
        {
            LoadRecipes();
            _main.ShowToast(count > 0 ? Loc.F("ToastRecipesImported", count) : Loc.T("ErrRecipeImport"), count == 0);
        }
    }
}
