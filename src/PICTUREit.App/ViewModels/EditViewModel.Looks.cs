using System.Collections.ObjectModel;
using PICTUREit.Core.Diagnostics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PICTUREit.App.Localization;
using PICTUREit.App.Services;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Files;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Looks;
using PICTUREit.Core.Luts;
using Avalonia.Media;
using PICTUREit.Core.Settings;
using PICTUREit.Platform.Windows.Shell;
using SkiaSharp;

namespace PICTUREit.App.ViewModels;

public sealed partial class EditViewModel
{
    // ------------------------------------------------------------------------------------------------ looks: categories

    /// <summary>"All" plus the built-in groups and "Own" (own and shared LUTs).</summary>
    public IReadOnlyList<LocChoice<string>> LookCategories { get; } =
        new[] { "All", "Favorites", "Recipes" }.Concat(BuiltinLuts.CategoryOrder).Append("Own").Select(c => new LocChoice<string>(c, "LookCat" + c)).ToList();

    [ObservableProperty]
    private LocChoice<string>? _lookCategory;

    partial void OnLookCategoryChanged(LocChoice<string>? value)
    {
        UpdateVisibleFilters();
        UpdateVisibleRecipes();
    }

    /// <summary>The tiles of the selected category ("None" always first).</summary>
    public ObservableCollection<FilterItem> VisibleFilters { get; } = [];

    private void UpdateVisibleFilters()
    {
        var category = LookCategory?.Value ?? "All";
        VisibleFilters.Clear();
        foreach (var f in Filters.Where(f => f.Entry is null || category == "All" || (category == "Favorites" ? f.IsFavorite : f.Entry.Category == category)))
        {
            VisibleFilters.Add(f);
        }
    }

    // ------------------------------------------------------------------------------------------------ looks: extended

    public ObservableCollection<StyleItem> Styles { get; } = [];

    /// <summary>"All", "Favorites" and the groups of the extended looks.</summary>
    public IReadOnlyList<LocChoice<string>> StyleCategories { get; } =
        new[] { "All", "Favorites" }.Concat(StyleLibrary.CategoryOrder).Select(c => new LocChoice<string>(c, "StyleCat" + c)).ToList();

    [ObservableProperty]
    private LocChoice<string>? _styleCategory;

    partial void OnStyleCategoryChanged(LocChoice<string>? value) => UpdateVisibleStyles();

    /// <summary>The tiles of the chosen group ("None" always first).</summary>
    public ObservableCollection<StyleItem> VisibleStyles { get; } = [];

    /// <summary>The selected look needs a subject mask (Local tab) but none is drawn yet.</summary>
    public bool StyleNeedsMask => StyleLibrary.NeedsMask(State.Style.Kind) && !State.Mask.HasItems;

    private void LoadStyles()
    {
        Styles.Clear();
        Styles.Add(new StyleItem { Preset = null, Label = Loc.T("FilterNone"), IsSelected = State.Style.IsNeutral });
        foreach (var preset in StyleLibrary.All)
        {
            Styles.Add(new StyleItem
            {
                Preset = preset, Label = Loc.T("Style." + preset.Id), IsSelected = State.Style.PresetId == preset.Id,
                IsFavorite = Favorites.Has(Favorites.StyleKey(preset.Id))
            });
        }

        StyleCategory ??= StyleCategories[0];
        UpdateVisibleStyles();
        RenderStylePreviewsAsync().Forget("RenderStylePreviewsAsync");
    }

    private void UpdateVisibleStyles()
    {
        var category = StyleCategory?.Value ?? "All";
        VisibleStyles.Clear();
        foreach (var item in Styles.Where(i => i.Preset is null || category == "All"
                                               || (category == "Favorites" ? i.IsFavorite : i.Preset.Category == category)))
        {
            VisibleStyles.Add(item);
        }
    }

    /// <summary>Heart on a basic or extended look tile.</summary>
    [RelayCommand]
    private void ToggleFavorite(object? item)
    {
        switch (item)
        {
            case FilterItem { FavoriteKey: { } key } f:
                f.IsFavorite = Favorites.Toggle(key);
                if (LookCategory?.Value == "Favorites")
                {
                    UpdateVisibleFilters();
                }

                break;
            case StyleItem { FavoriteKey: { } key } st:
                st.IsFavorite = Favorites.Toggle(key);
                if (StyleCategory?.Value == "Favorites")
                {
                    UpdateVisibleStyles();
                }

                break;
        }
    }

    private async Task RenderStylePreviewsAsync()
    {
        if (_proxy is not { } proxy)
        {
            return;
        }

        var items = Styles.ToList();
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
                var styled = item.Preset is null ? copy : StyleRenderer.Apply(copy, item.Preset.Style with { OnlySubject = false });
                var bitmap = BitmapConvert.ToAvalonia(styled);
                if (!ReferenceEquals(styled, copy))
                {
                    styled.Dispose();
                }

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

    /// <summary>Tile click: the preset with its default sliders; "None" removes the extended look.</summary>
    public void SelectStyle(StyleItem item)
    {
        foreach (var s in Styles)
        {
            s.IsSelected = ReferenceEquals(s, item);
        }

        Change(State with { Style = item.Preset?.Style ?? LookStyle.None });
    }

    private void Style(Func<LookStyle, LookStyle> change, string key)
    {
        if (!State.Style.IsNeutral || State.Style.Kind != StyleKind.None)
        {
            Change(State with { Style = change(State.Style) }, key);
        }
    }

    public bool HasStyle => State.Style.Kind != StyleKind.None;

    /// <summary>Height for five sliders plus the subject option (extended looks).</summary>
    public const double StyleSliderAreaHeight = 420;

    private (string? HueA, string? HueB, string? ParamA, string? ParamB, bool Subject) StyleLabels => StyleLibrary.Labels(State.Style.Kind);

    public int StyleStrength { get => State.Style.Strength; set => Style(s => s with { Strength = value }, nameof(StyleStrength)); }
    public int StyleHueA { get => State.Style.HueA; set => Style(s => s with { HueA = value }, nameof(StyleHueA)); }
    public int StyleHueB { get => State.Style.HueB; set => Style(s => s with { HueB = value }, nameof(StyleHueB)); }
    public int StyleParamA { get => State.Style.ParamA; set => Style(s => s with { ParamA = value }, nameof(StyleParamA)); }
    public int StyleParamB { get => State.Style.ParamB; set => Style(s => s with { ParamB = value }, nameof(StyleParamB)); }
    public bool StyleOnlySubject { get => State.Style.OnlySubject; set => Style(s => s with { OnlySubject = value }, nameof(StyleOnlySubject)); }

    public bool HasStyleHueA => StyleLabels.HueA is not null;
    public bool HasStyleHueB => StyleLabels.HueB is not null;
    public bool HasStyleParamA => StyleLabels.ParamA is not null;
    public bool HasStyleParamB => StyleLabels.ParamB is not null;
    public bool HasStyleSubject => StyleLabels.Subject;
    public string StyleHueALabel => StyleLabels.HueA is { } k ? Loc.T(k) : "";
    public string StyleHueBLabel => StyleLabels.HueB is { } k ? Loc.T(k) : "";
    public string StyleParamALabel => StyleLabels.ParamA is { } k ? Loc.T(k) : "";
    public string StyleParamBLabel => StyleLabels.ParamB is { } k ? Loc.T(k) : "";
    public int StyleParamAMinimum => StyleLibrary.SignedParamA(State.Style.Kind) ? -100 : 0;

    // ---- placed looks: position in the picture (overlay), size, softness, angle, shape, blend mode

    public bool HasStyleGeometry => State.Style.IsPlaced;

    public bool HasStyleAngle => StyleLibrary.HasAngle(State.Style.Kind, State.Style.Shape);

    public bool HasStyleShape => StyleLibrary.HasShape(State.Style.Kind);

    public bool HasStyleBlend => StyleLibrary.HasBlend(State.Style.Kind);

    public int StyleSize { get => (int)Math.Round(State.Style.Size * 100); set => Style(s => s with { Size = Math.Clamp(value / 100.0, 0.03, 1.5) }, nameof(StyleSize)); }
    public int StyleFeather { get => (int)Math.Round(State.Style.Feather * 100); set => Style(s => s with { Feather = Math.Clamp(value / 100.0, 0, 1) }, nameof(StyleFeather)); }
    public int StyleAngle { get => (int)Math.Round(State.Style.Angle); set => Style(s => s with { Angle = Math.Clamp(value, -180, 180) }, nameof(StyleAngle)); }

    private static readonly IReadOnlyList<LocChoice<StyleShape>> LeakShapes =
        [new(StyleShape.Blob, "StyleShapeBlob"), new(StyleShape.Strip, "StyleShapeStrip"), new(StyleShape.Edge, "StyleShapeEdge")];

    private static readonly IReadOnlyList<LocChoice<StyleShape>> GradientShapes =
        [new(StyleShape.Blob, "StyleShapeLinear"), new(StyleShape.Strip, "StyleShapeRadial")];

    public IReadOnlyList<LocChoice<StyleShape>> StyleShapes => State.Style.Kind == StyleKind.Gradient ? GradientShapes : LeakShapes;

    public LocChoice<StyleShape>? StyleShapeChoice
    {
        get => StyleShapes.FirstOrDefault(c => c.Value == State.Style.Shape);
        set
        {
            if (value is not null && value.Value != State.Style.Shape)
            {
                Style(s => s with { Shape = value.Value }, null!);
            }
        }
    }

    public IReadOnlyList<LocChoice<StyleBlend>> StyleBlends { get; } =
        Enum.GetValues<StyleBlend>().Select(b => new LocChoice<StyleBlend>(b, "StyleBlend" + b)).ToList();

    public LocChoice<StyleBlend>? StyleBlendChoice
    {
        get => StyleBlends.FirstOrDefault(c => c.Value == State.Style.Blend);
        set
        {
            if (value is not null && value.Value != State.Style.Blend)
            {
                Style(s => s with { Blend = value.Value }, null!);
            }
        }
    }

    /// <summary>Overlay of a placed look: centre, size, softness, angle and aspect at once (one undo step per drag).</summary>
    public void SetStyleGeometry(double x, double y, double size, double feather, double angle, double aspect)
    {
        if (!State.Style.IsPlaced)
        {
            return;
        }

        Style(s => s with
        {
            X = Math.Clamp(x, -0.2, 1.2),
            Y = Math.Clamp(y, -0.2, 1.2),
            Size = Math.Clamp(size, 0.03, 1.5),
            Feather = Math.Clamp(feather, 0, 1),
            Angle = Math.Clamp(angle, -180, 180),
            Aspect = Math.Clamp(aspect, 0.2, 1)
        }, "StyleGeometry");
    }

    /// <summary>Colour swatches next to the hue sliders.</summary>
    public IBrush StyleHueABrush => HueBrush(State.Style.HueA);

    public IBrush StyleHueBBrush => HueBrush(State.Style.HueB);

    private static IBrush HueBrush(int hue)
    {
        var (r, g, b) = StyleRenderer.HueColor(hue);
        return new SolidColorBrush(Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255)));
    }

    [RelayCommand]
    private void ResetStyle()
    {
        foreach (var s in Styles)
        {
            s.IsSelected = s.Preset is null;
        }

        Change(State with { Style = LookStyle.None });
    }

    // ------------------------------------------------------------------------------------------------ filters

    [ObservableProperty]
    private int _filterStrength;

    partial void OnFilterStrengthChanged(int value)
    {
        AppServices.Settings.LastFilterStrength = value;
        if (State.FilterId is not null)
        {
            Change(State with { FilterStrength = value / 100.0 }, "strength");
        }
    }

    public bool HasFilter => State.FilterId is not null;

    public FilterItem? SelectedFilter
    {
        get => Filters.FirstOrDefault(f => f.Id == State.FilterId);
        set
        {
            var id = value?.Id;
            foreach (var f in Filters)
            {
                f.IsSelected = f.Id == id;
            }

            if (id != State.FilterId)
            {
                Change(State with { FilterId = id, FilterStrength = FilterStrength / 100.0 });
            }
        }
    }

    private void LoadFilters()
    {
        var selected = State.FilterId;
        Filters.Clear();
        Filters.Add(new FilterItem { Entry = null, Label = Loc.T("FilterNone"), IsSelected = selected is null });
        foreach (var entry in AppServices.Luts.List())
        {
            Filters.Add(new FilterItem
            {
                Entry = entry,
                Label = entry.Source == LutSource.Builtin ? Loc.T("Filter." + entry.Name) : entry.Name,
                IsSelected = entry.Id == selected,
                IsFavorite = Favorites.Has(Favorites.LutKey(entry.Id))
            });
        }

        UpdateVisibleFilters();
        RenderFilterPreviewsAsync().Forget("RenderFilterPreviewsAsync");
    }

    /// <summary>Small previews of every filter on the current image (computed once in the background).</summary>
    private async Task RenderFilterPreviewsAsync()
    {
        if (_proxy is not { } proxy)
        {
            return;
        }

        var items = Filters.ToList();
        var orientation = State.Orientation;
        // In parallel on a few cores (a LUT library has dozens of entries); one core in remote sessions / safe mode.
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = AppServices.ReduceEffects ? 1 : Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };
        await Task.Run(() =>
        {
            using var small = BitmapOps.ResizeToFit(proxy, 112);
            using var oriented = orientation.ApplyTo(small);
            Parallel.ForEach(items, parallel, (item, loop) =>
            {
                if (_disposed)
                {
                    loop.Stop();
                    return;
                }

                SkiaSharp.SKBitmap? source;
                lock (oriented)
                {
                    source = oriented.Copy();
                }

                using var copy = source;
                try
                {
                    item.Entry?.Load().ApplyInPlace(copy);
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
                catch (Exception caught)
                {
                    // Broken LUT file: no preview, still listed.
                    PICTUREit.Core.Diagnostics.Log.Debug("Filter preview " + item.Label, caught);
                }
            });
        });
    }

    [RelayCommand]
    private async Task ImportLut()
    {
        var path = await Dialogs.OpenFileAsync(_main.Host.Window, Loc.T("DlgImportLutTitle"),
        [
            new FilePickerFileType(Loc.T("FileTypeLuts")) { Patterns = ["*.cube", "*.png"] },
            FilePickerFileTypes.All
        ]);
        if (path is null)
        {
            return;
        }

        try
        {
            var entry = await Task.Run(() => AppServices.Luts.Import(path));
            LoadFilters();
            SelectedFilter = Filters.FirstOrDefault(f => f.Id == entry.Id);
            _main.ShowToast(Loc.F("ToastLutImported", entry.Name));
        }
        catch (Exception e)
        {
            _main.ShowToast(Loc.F("ErrLutImport", e is LutFormatException ? Loc.T("ErrLutFormat") : e.Message), true);
        }
    }

    [RelayCommand]
    private async Task DeleteLut(FilterItem? item)
    {
        if (item?.Entry is not { CanDelete: true } entry)
        {
            return;
        }

        var (ok, _) = await Dialogs.ConfirmAsync(_main.Host.Window, Loc.T("DlgDeleteLutTitle"), Loc.F("DlgDeleteLutText", entry.Name),
            Loc.T("BtnDelete"), "IconDeleteOutline", danger: true);
        if (!ok)
        {
            return;
        }

        try
        {
            AppServices.Luts.Delete(entry);
            if (State.FilterId == entry.Id)
            {
                Change(State with { FilterId = null });
            }

            LoadFilters();
        }
        catch (Exception e)
        {
            _main.ShowToast(e.Message, true);
        }
    }

    [RelayCommand]
    private async Task ExportLibrary()
    {
        var entries = AppServices.Luts.List().Where(e => e.Source == LutSource.User).ToList();
        var includeBuiltins = false;
        if (entries.Count == 0)
        {
            includeBuiltins = true;
        }
        else
        {
            var choice = await Dialogs.ShowAsync(_main.Host.Window, Loc.T("DlgExportLibraryTitle"), Dialogs.Text(Loc.F("DlgExportLibraryText", entries.Count)),
            [
                new DialogButton("cancel", Loc.T("BtnCancel"), IsCancel: true),
                new DialogButton("all", Loc.T("BtnExportAll"), "IconPackageVariant"),
                new DialogButton("own", Loc.T("BtnExportOwn"), "IconExport", Primary: true)
            ]);
            if (choice is null or "cancel")
            {
                return;
            }

            includeBuiltins = choice == "all";
        }

        if (includeBuiltins)
        {
            entries = AppServices.Luts.List();
        }

        var target = await Dialogs.SaveFileAsync(_main.Host.Window, Loc.T("DlgExportLibraryTitle"), "PICTUREit-LUTs",
            [new FilePickerFileType(Loc.T("FileTypeLutLibrary")) { Patterns = ["*" + LutLibrary.PackageExtension] }], null, LutLibrary.PackageExtension.TrimStart('.'));
        if (target is null)
        {
            return;
        }

        try
        {
            await Task.Run(() => AppServices.Luts.Export(entries, target, e => e.Source == LutSource.Builtin ? Loc.T("Filter." + e.Name) : e.Name));
            _main.ShowToast(Loc.F("ToastLibraryExported", entries.Count, Path.GetFileName(target)));
        }
        catch (Exception e)
        {
            _main.ShowToast(Loc.F("ErrSave", e.Message), true);
        }
    }

    [RelayCommand]
    private async Task ImportLibrary()
    {
        var path = await Dialogs.OpenFileAsync(_main.Host.Window, Loc.T("DlgImportLibraryTitle"),
            [new FilePickerFileType(Loc.T("FileTypeLutLibrary")) { Patterns = ["*" + LutLibrary.PackageExtension, "*.zip"] }]);
        if (path is null)
        {
            return;
        }

        try
        {
            var result = await Task.Run(() => AppServices.Luts.ImportPackage(path));
            LoadFilters();
            _main.ShowToast(Loc.F("ToastLibraryImported", result.Imported, result.Renamed, result.Failed), result.Failed > 0);
        }
        catch (Exception e)
        {
            _main.ShowToast(Loc.F("ErrLutImport", e is LutFormatException ? Loc.T("ErrLutLibrary") : e.Message), true);
        }
    }

    /// <summary>Bakes the current color adjustments (and filter) into a LUT: .cube, Hald, Unity or Unreal strip – optionally into the library.</summary>
    [RelayCommand]
    private async Task ExportAdjustmentsLut()
    {
        var lut = EditRenderer.BuildColorLut(State.Adjust, LoadFilterLut(State.FilterId), (float)State.FilterStrength, 65);
        if (lut is null)
        {
            _main.ShowToast(Loc.T("ErrNothingToExport"), true);
            return;
        }

        var vm = new LutExportViewModel(Path.GetFileNameWithoutExtension(_path) + "_look", AllowUserLuts);
        if (!await Views.LutExportDialog.ShowAsync(_main.Host.Window, vm))
        {
            return;
        }

        if (vm.AddToLibrary)
        {
            var entry = AppServices.Luts.Add(lut.Resize(33), vm.Name);
            LoadFilters();
            _main.ShowToast(Loc.F("ToastLutAdded", entry.Name));
            if (!vm.AlsoSaveFile)
            {
                return;
            }
        }

        var format = vm.SelectedFormat.Value;
        var ext = LutFormats.Extension(format.Format);
        var target = await Dialogs.SaveFileAsync(_main.Host.Window, Loc.T("DlgExportLutTitle"), CopyNaming.SafeFileName(vm.Name, "look"),
            [new FilePickerFileType(vm.SelectedFormat.Label) { Patterns = ["*" + ext] }], _path, ext.TrimStart('.'));
        if (target is null)
        {
            return;
        }

        try
        {
            await Task.Run(() => LutFormats.Save(lut, target, format.Format, format.CubeSize));
            _main.ShowToast(Loc.F("ToastSavedAs", Path.GetFileName(target)));
        }
        catch (Exception e)
        {
            _main.ShowToast(Loc.F("ErrSave", e.Message), true);
        }
    }

    [RelayCommand]
    private void OpenLutFolder()
    {
        Directory.CreateDirectory(AppServices.Paths.UserLuts);
        ShellActions.OpenFolder(AppServices.Paths.UserLuts);
    }
}
