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

public sealed partial class FilterItem : ObservableObject
{
    public required LutEntry? Entry { get; init; }

    public required string Label { get; init; }

    public string? Id => Entry?.Id;

    public bool CanDelete => Entry?.CanDelete == true;

    public string SourceLabel => Entry?.Source switch
    {
        LutSource.User => Loc.T("LutSourceUser"),
        LutSource.Shared => Loc.T("LutSourceShared"),
        _ => ""
    };

    [ObservableProperty]
    private Bitmap? _preview;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Heart on the tile (not for "None").</summary>
    [ObservableProperty]
    private bool _isFavorite;

    public bool CanFavorite => Entry is not null;

    public string? FavoriteKey => Entry is null ? null : Favorites.LutKey(Entry.Id);
}

/// <summary>Row of the redact area list.</summary>
public sealed partial class RedactionLayer(EditViewModel owner) : ObservableObject
{
    public int Index { get; private set; }

    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    private string _detail = "";

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isVisible = true;

    [ObservableProperty]
    private Geometry? _icon;

    internal void Update(int index, Redaction r, bool selected)
    {
        Index = index;
        Name = Loc.F("RedactLayer", index + 1);
        Detail = Loc.T(r.Mode switch { RedactionMode.Pixelate => "RedactPixelate", RedactionMode.Fill => "RedactFill", _ => "RedactBlur" })
                 + (r.IsQuad ? " · " + Loc.T("RedactPerspective") : "");
        IsSelected = selected;
        IsVisible = !r.Hidden;
        var key = r.Mode switch { RedactionMode.Pixelate => "IconDotsGrid", RedactionMode.Fill => "IconFormatColorFill", _ => "IconBlur" };
        Icon = Avalonia.Application.Current is { } app && Avalonia.Controls.ResourceNodeExtensions.TryFindResource(app, key, out var g) ? g as Geometry : null;
    }

    [RelayCommand]
    private void Select() => owner.SelectRedaction(Index);

    [RelayCommand]
    private void ToggleVisible() => owner.SetRedactionHidden(Index, IsVisible);

    [RelayCommand]
    private void Up() => owner.MoveRedactionOrder(Index, 1);

    [RelayCommand]
    private void Down() => owner.MoveRedactionOrder(Index, -1);

    [RelayCommand]
    private void Delete() => owner.DeleteRedactionAt(Index);
}

public sealed partial class StyleItem : ObservableObject
{
    public required StyleLibrary.StylePreset? Preset { get; init; }

    public required string Label { get; init; }

    [ObservableProperty]
    private Bitmap? _preview;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isFavorite;

    public bool CanFavorite => Preset is not null;

    public string? FavoriteKey => Preset is null ? null : Favorites.StyleKey(Preset.Id);
}

public enum EditTab
{
    Crop,
    Adjust,
    Effects,

    /// <summary>Mask (background blur, panning) and redact.</summary>
    Local,

    /// <summary>Basic looks (LUTs) and extended looks.</summary>
    Looks
}

public enum MaskTool
{
    Brush,
    Eraser,
    Rectangle,
    Ellipse,
    Gradient
}

/// <summary>
/// The editor: crop/straighten/rotate, adjustments, filters (LUTs). Only parameters change (<see cref="EditState"/>); the preview
/// renders a scaled copy in the background, saving renders the full image once.
/// </summary>
public sealed partial class EditViewModel : ObservableObject, IDisposable
{
    private readonly MainViewModel _main;
    private readonly string _path;
    private readonly ImageDetails _details;
    private readonly List<EditState> _history = [];
    private int _historyIndex;
    private string? _lastChangeKey;
    private DateTime _lastChangeTime;
    private SKBitmap? _full;
    private SKBitmap? _proxy;
    private readonly RenderCache _renderCache = new();
    private double _proxyScale = 1;
    private CancellationTokenSource? _renderCts;
    private int _renderRequest;
    private Lut3D? _filterLut;
    private string? _filterLutId;
    private bool _disposed;

    public EditViewModel(MainViewModel main, string path, ImageDetails details, Orientation initialOrientation)
    {
        _main = main;
        _path = path;
        _details = details;
        _state = EditState.Initial with { Orientation = initialOrientation };
        _history.Add(_state);
        _selectedAspect = AspectChoices[0];
        _filterStrength = AppServices.Settings.LastFilterStrength;
    }

    public string FileName => Path.GetFileName(_path);

    public bool CanOverwrite => SupportedFormats.Writable(_path) is not null;

    public bool AllowUserLuts => AppServices.Settings.AllowUserLuts;

    [ObservableProperty]
    private EditState _state;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCropTab), nameof(IsAdjustTab), nameof(IsFilterTab), nameof(IsEffectsTab), nameof(IsRedactTab), nameof(IsLocalTab), nameof(IsMaskTab), nameof(IsPaintTab), nameof(IsBasicLooks), nameof(IsExtendedLooks), nameof(IsFlareLooks), nameof(CanSplit))]
    private EditTab _tab = EditTab.Adjust;

    public bool IsCropTab
    {
        get => Tab == EditTab.Crop;
        set
        {
            if (value)
            {
                Tab = EditTab.Crop;
            }
        }
    }

    public bool IsAdjustTab
    {
        get => Tab == EditTab.Adjust;
        set
        {
            if (value)
            {
                Tab = EditTab.Adjust;
            }
        }
    }

    public bool IsEffectsTab
    {
        get => Tab == EditTab.Effects;
        set
        {
            if (value)
            {
                Tab = EditTab.Effects;
            }
        }
    }

    /// <summary>Local tab: false = mask (background effects) or paint blur, true = redact.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRedactTab), nameof(IsMaskTab), nameof(IsPaintTab))]
    private bool _localRedact;

    partial void OnLocalRedactChanged(bool value) => Render(immediate: true);

    /// <summary>Local tab: paint blur with the brush (when not redacting).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRedactTab), nameof(IsMaskTab), nameof(IsPaintTab))]
    private bool _localPaint;

    partial void OnLocalPaintChanged(bool value)
    {
        UpdatePaintPreview();
        Render(immediate: true);
    }

    /// <summary>Looks tab: false = basic looks (LUTs), true = extended looks.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBasicLooks), nameof(IsExtendedLooks), nameof(IsFlareLooks))]
    private bool _looksExtended;

    /// <summary>Looks tab: third part, lens flares.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBasicLooks), nameof(IsExtendedLooks), nameof(IsFlareLooks))]
    private bool _looksFlares;

    public bool IsLocalTab
    {
        get => Tab == EditTab.Local;
        set
        {
            if (value)
            {
                Tab = EditTab.Local;
            }
        }
    }

    public bool IsMaskTab
    {
        get => Tab == EditTab.Local && !LocalRedact && !LocalPaint;
        set
        {
            if (value)
            {
                LocalRedact = false;
                LocalPaint = false;
                Tab = EditTab.Local;
            }
        }
    }

    public bool IsPaintTab
    {
        get => Tab == EditTab.Local && !LocalRedact && LocalPaint;
        set
        {
            if (value)
            {
                LocalRedact = false;
                LocalPaint = true;
                Tab = EditTab.Local;
            }
        }
    }

    public bool IsRedactTab
    {
        get => Tab == EditTab.Local && LocalRedact;
        set
        {
            if (value)
            {
                LocalRedact = true;
                LocalPaint = false;
                Tab = EditTab.Local;
            }
        }
    }

    /// <summary>The Looks tab (basic and extended).</summary>
    public bool IsFilterTab
    {
        get => Tab == EditTab.Looks;
        set
        {
            if (value)
            {
                Tab = EditTab.Looks;
            }
        }
    }

    public bool IsBasicLooks
    {
        get => Tab == EditTab.Looks && !LooksExtended && !LooksFlares;
        set
        {
            if (value)
            {
                LooksExtended = false;
                LooksFlares = false;
                Tab = EditTab.Looks;
            }
        }
    }

    public bool IsFlareLooks
    {
        get => Tab == EditTab.Looks && LooksFlares;
        set
        {
            if (value)
            {
                LooksExtended = false;
                LooksFlares = true;
                Tab = EditTab.Looks;
            }
        }
    }

    public bool IsExtendedLooks
    {
        get => Tab == EditTab.Looks && LooksExtended && !LooksFlares;
        set
        {
            if (value)
            {
                LooksExtended = true;
                LooksFlares = false;
                Tab = EditTab.Looks;
            }
        }
    }

    [ObservableProperty]
    private Bitmap? _preview;

    [ObservableProperty]
    private Bitmap? _original;

    /// <summary>Full-size pixel dimensions of what the preview shows (100 % zoom is real pixels).</summary>
    [ObservableProperty]
    private Size _previewLogicalSize;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplaySource), nameof(DisplaySize))]
    private bool _showOriginal;

    /// <summary>What the canvas shows: the edited preview, or the original while "compare" is held.</summary>
    public Bitmap? DisplaySource => ShowOriginal && Original is not null ? Original : Preview;

    public Size DisplaySize => ShowOriginal ? new Size(Oriented.Width, Oriented.Height) : PreviewLogicalSize;

    partial void OnPreviewChanged(Bitmap? value) => OnPropertyChanged(nameof(DisplaySource));

    partial void OnOriginalChanged(Bitmap? value) => OnPropertyChanged(nameof(DisplaySource));

    partial void OnPreviewLogicalSizeChanged(Size value) => OnPropertyChanged(nameof(DisplaySize));

    [ObservableProperty]
    private bool _isBusy = true;

    [ObservableProperty]
    private string _busyText = "";

    [ObservableProperty]
    private bool _showGrid = true;

    [ObservableProperty]
    private bool _snapBlock4;

    public ObservableCollection<FilterItem> Filters { get; } = [];

    // ------------------------------------------------------------------------------------------------ init

    public async Task InitializeAsync()
    {
        BusyText = Loc.T("EditLoading");
        IsBusy = true;
        try
        {
            var maxPreview = AppServices.ReduceEffects ? 1400 : 2400;
            var (full, proxy, scale) = await Task.Run(() =>
            {
                var decoded = ImageDecoder.Decode(_path, new DecodeOptions { ReadMetadata = false });
                var bitmap = decoded.Bitmap;
                var p = Math.Max(bitmap.Width, bitmap.Height) > maxPreview ? BitmapOps.ResizeToFit(bitmap, maxPreview) : bitmap.Copy();
                return (bitmap, p, (double)p.Width / bitmap.Width);
            });
            if (_disposed)
            {
                full.Dispose();
                proxy.Dispose();
                return;
            }

            _full = full;
            _proxy = proxy;
            _proxyScale = scale;
            Original = await Task.Run(() =>
            {
                using var oriented = State.Orientation.ApplyTo(proxy);
                return BitmapConvert.ToAvalonia(oriented);
            });
            LoadFilters();
            LoadStyles();
            LoadFlares();
            LookCategory = LookCategories[0];
            LoadRecipes();
            Render(immediate: true);
        }
        catch (Exception e)
        {
            _main.ShowToast(Loc.F("ErrOpen", e.Message), true);
            await _main.EndEditAsync(null);
        }
    }

    /// <summary>Upright full size: from the decoded image (authoritative), before that from the viewer's details.</summary>
    private (int Width, int Height) FullUpright => _full is { } f ? (f.Width, f.Height) : (_details.Width, _details.Height);

    private (int Width, int Height) Oriented => State.Orientation.Apply(FullUpright.Width, FullUpright.Height);

    // ------------------------------------------------------------------------------------------------ history

    private void Change(EditState next, string? coalesceKey = null)
    {
        if (next == State)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var coalesce = coalesceKey is not null && coalesceKey == _lastChangeKey && (now - _lastChangeTime).TotalMilliseconds < 900
                       && _historyIndex == _history.Count - 1 && _historyIndex > 0;
        if (coalesce)
        {
            _history[_historyIndex] = next;
        }
        else
        {
            _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
            _history.Add(next);
            _historyIndex = _history.Count - 1;
        }

        _lastChangeKey = coalesceKey;
        _lastChangeTime = now;
        SetState(next);
    }

    private void SetState(EditState next)
    {
        var orientationChanged = next.Orientation != State.Orientation;
        ClampFlareSelection(next);
        State = next;
        UpdateFlareLayers();
        UpdateMaskPreview();
        UpdatePaintPreview();
        SyncSelectionWithState();
        UpdateRedactionLayers();
        if (SelectedRedaction >= next.Redactions.Length)
        {
            SelectedRedaction = -1;
        }

        OnPropertyChanged(string.Empty);
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        if (orientationChanged && _proxy is not null)
        {
            using var oriented = next.Orientation.ApplyTo(_proxy);
            var old = Original;
            Original = BitmapConvert.ToAvalonia(oriented);
            old?.Dispose();
        }

        Render();
    }

    private bool CanUndo() => _historyIndex > 0;

    private bool CanRedo() => _historyIndex < _history.Count - 1;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        _historyIndex--;
        _lastChangeKey = null;
        SetState(_history[_historyIndex]);
    }

    /// <summary>Tile highlights follow the state (undo, redo, pasted settings).</summary>
    private void SyncSelectionWithState()
    {
        foreach (var f in Filters)
        {
            f.IsSelected = f.Id == State.FilterId;
        }

        foreach (var st in Styles)
        {
            st.IsSelected = st.Preset is null ? State.Style.IsNeutral : st.Preset.Id == State.Style.PresetId;
        }

        foreach (var fl in FlareItems)
        {
            fl.IsSelected = fl.Preset is null ? SelFlare.IsNeutral : fl.Preset.Id == SelFlare.PresetId;
        }

        SyncHslMarks();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        _historyIndex++;
        _lastChangeKey = null;
        SetState(_history[_historyIndex]);
    }

    [RelayCommand]
    private void ResetAll() => Change(EditState.Initial);

    public bool IsModified => !State.IsUnchanged;

    // ------------------------------------------------------------------------------------------------ preview rendering

    partial void OnTabChanged(EditTab value) => Render(immediate: true);

    private void Render(bool immediate = false)
    {
        if (_proxy is null)
        {
            return;
        }

        var request = ++_renderRequest;
        if (immediate)
        {
            RenderNowAsync().Forget("RenderNowAsync");
            return;
        }

        DebouncedRenderAsync(request).Forget("DebouncedRenderAsync");
    }

    /// <summary>Slider drags produce many changes: render only the latest after a short pause.</summary>
    private async Task DebouncedRenderAsync(int request)
    {
        await Task.Delay(AppServices.ReduceEffects ? 90 : 30);
        if (request == _renderRequest && !_disposed)
        {
            await RenderNowAsync();
        }
    }

    private async Task RenderNowAsync()
    {
        if (_proxy is not { } proxy || _disposed)
        {
            return;
        }

        var previous = _renderCts;
        previous?.Cancel();
        var cts = new CancellationTokenSource();
        _renderCts = cts;
        var token = cts.Token; // captured: reading a token stays valid after its source is disposed
        var state = State;
        var cropTab = Tab == EditTab.Crop;
        // Local tab: whole oriented image without straighten/crop, so masks and areas map linearly onto the preview.
        var redactTab = Tab == EditTab.Local;
        var scale = _proxyScale;
        var filter = LoadFilterLut(state.FilterId);
        var oriented = Oriented;
        try
        {
            var histogramOn = ShowHistogram && Tab == EditTab.Adjust;
            var splitOn = ShowSplit;
            // No token for Task.Run and no exceptions inside: a cancelled render just returns null.
            var result = await Task.Run(() =>
            {
                if (token.IsCancellationRequested)
                {
                    return null;
                }

                // Crop tab: whole straightened image without color work (the frame shows the crop).
                // Redact tab: whole oriented image (no straighten/crop), so the areas map linearly onto the preview.
                var renderState = cropTab ? state with { Adjust = Adjustments.None, FilterId = null, Fx = Effects.None, Style = LookStyle.None, Flare = LensFlare.None, Flares = System.Collections.Immutable.ImmutableArray<LensFlare>.Empty }
                    : redactTab ? state with { Straighten = 0, Crop = null }
                    : state;
                using var rendered = EditRenderer.TryRender(proxy, renderState, scale, cropTab ? null : filter, applyCrop: !cropTab && !redactTab, token, _renderCache);
                if (rendered is null || token.IsCancellationRequested)
                {
                    return null;
                }

                // Histogram and the "before" half of the split view come from the same pass.
                var histogram = histogramOn ? Controls.HistogramData.From(rendered) : null;
                Avalonia.Media.Imaging.Bitmap? before = null;
                if (splitOn && !cropTab && !redactTab)
                {
                    var geometry = EditState.Initial with { Orientation = state.Orientation, Straighten = state.Straighten, Crop = state.Crop };
                    using var original = EditRenderer.TryRender(proxy, geometry, scale, null, true, token);
                    before = original is null ? null : BitmapConvert.ToAvalonia(original);
                }

                return new RenderResult(BitmapConvert.ToAvalonia(rendered), histogram, before);
            });
            if (result is null)
            {
                return;
            }

            var bitmap = result.Bitmap;
            if (!token.IsCancellationRequested && !_disposed)
            {
                Histogram = result.Histogram ?? (histogramOn ? Histogram : null);
                if (result.Before is not null || !splitOn)
                {
                    var oldBefore = SplitOriginal;
                    SplitOriginal = result.Before;
                    oldBefore?.Dispose();
                }
            }
            else
            {
                result.Before?.Dispose();
            }

            if (token.IsCancellationRequested || _disposed)
            {
                bitmap.Dispose();
                return;
            }

            var old = Preview;
            Preview = bitmap;
            PreviewLogicalSize = cropTab || redactTab
                ? new Size(oriented.Width, oriented.Height)
                : new Size(state.OutputSize(FullUpright.Width, FullUpright.Height).Width, state.OutputSize(FullUpright.Width, FullUpright.Height).Height);
            old?.Dispose();
            IsBusy = false;
        }
        catch (Exception e)
        {
            IsBusy = false;
            _main.ShowToast(Loc.F("ErrRender", e.Message), true);
        }
        finally
        {
            // The previous source is no longer referenced by any running render after this one finished.
            previous?.Dispose();
        }
    }

    private Lut3D? LoadFilterLut(string? id)
    {
        if (id is null)
        {
            return null;
        }

        if (_filterLutId == id && _filterLut is not null)
        {
            return _filterLut;
        }

        try
        {
            _filterLut = AppServices.Luts.Find(id)?.Load();
            _filterLutId = id;
            return _filterLut;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("EditViewModel:642", caught);
            return null;
        }
    }

}
