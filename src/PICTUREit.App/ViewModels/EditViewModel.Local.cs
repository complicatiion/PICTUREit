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
    // ------------------------------------------------------------------------------------------------ mask (local tab)

    /// <summary>Brush, eraser, rectangle, ellipse or depth gradient.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsToolBrush), nameof(IsToolEraser), nameof(IsToolRect), nameof(IsToolEllipse), nameof(IsToolGradient),
        nameof(IsBrushTool), nameof(IsShapeTool))]
    private MaskTool _maskTool = MaskTool.Brush;

    public bool IsToolBrush { get => MaskTool == MaskTool.Brush; set { if (value) MaskTool = MaskTool.Brush; } }
    public bool IsToolEraser { get => MaskTool == MaskTool.Eraser; set { if (value) MaskTool = MaskTool.Eraser; } }
    public bool IsToolRect { get => MaskTool == MaskTool.Rectangle; set { if (value) MaskTool = MaskTool.Rectangle; } }
    public bool IsToolEllipse { get => MaskTool == MaskTool.Ellipse; set { if (value) MaskTool = MaskTool.Ellipse; } }
    public bool IsToolGradient { get => MaskTool == MaskTool.Gradient; set { if (value) { MaskTool = MaskTool.Gradient; GradientEnabled = true; } } }

    public bool IsBrushTool => MaskTool is MaskTool.Brush or MaskTool.Eraser;

    public bool IsShapeTool => MaskTool is MaskTool.Rectangle or MaskTool.Ellipse;

    /// <summary>Brush diameter 1 … 200 (0.5 % … 30.5 % of the longer side).</summary>
    [ObservableProperty]
    private int _brushSize = 20;

    /// <summary>Opacity of a mask stroke (soft transitions build up).</summary>
    [ObservableProperty]
    private int _brushFlow = 100;

    public bool ProgressiveDepth { get => State.Local.ProgressiveDepth; set => Local(l => l with { ProgressiveDepth = value }, null); }

    [ObservableProperty]
    private int _brushHardness = 60;

    /// <summary>Rectangles and ellipses remove from the mask (Alt does the same while drawing).</summary>
    [ObservableProperty]
    private bool _shapeSubtract;

    /// <summary>Red tint over the subject.</summary>
    [ObservableProperty]
    private bool _showMask = true;

    public double BrushFraction => 0.005 + BrushSize / 100.0 * 0.15;

    partial void OnBrushSizeChanged(int value) => OnPropertyChanged(nameof(BrushFraction));

    public double BrushHardnessFraction => BrushHardness / 100.0;

    partial void OnBrushHardnessChanged(int value) => OnPropertyChanged(nameof(BrushHardnessFraction));

    /// <summary>The mask at preview size as a red tint (null = empty mask); the overlay draws it over the image.</summary>
    [ObservableProperty]
    private Bitmap? _maskPreview;

    private SubjectMask? _maskPreviewFor;
    private Orientation _maskPreviewOrientation;

    public bool HasMask => State.Mask.HasItems;

    public string MaskCountText => Loc.F("MaskCount", State.Mask.Items.Length);

    public int MaskFeather { get => State.Mask.Feather; set => Change(State with { Mask = State.Mask with { Feather = Math.Clamp(value, 0, 100) } }, nameof(MaskFeather)); }

    public bool MaskInvert { get => State.Mask.Invert; set => Change(State with { Mask = State.Mask with { Invert = value } }); }

    private void Local(Func<LocalAdjust, LocalAdjust> change, string? key) => Change(State with { Local = change(State.Local) }, key);

    public bool IsLocalLens { get => State.Local.Kind == BackgroundBlurKind.Lens; set { if (value) Local(l => l with { Kind = BackgroundBlurKind.Lens }, null); } }
    public bool IsLocalMotion { get => State.Local.Kind == BackgroundBlurKind.Motion; set { if (value) Local(l => l with { Kind = BackgroundBlurKind.Motion }, null); } }
    public int LocalBlur { get => State.Local.Blur; set => Local(l => l with { Blur = value }, nameof(LocalBlur)); }
    public int LocalBokeh { get => State.Local.Bokeh; set => Local(l => l with { Bokeh = value }, nameof(LocalBokeh)); }
    public int MotionAngle { get => State.Local.MotionAngle; set => Local(l => l with { MotionAngle = value }, nameof(MotionAngle)); }
    public int LocalExposure { get => State.Local.Exposure; set => Local(l => l with { Exposure = value }, nameof(LocalExposure)); }
    public int LocalSaturation { get => State.Local.Saturation; set => Local(l => l with { Saturation = value }, nameof(LocalSaturation)); }
    public bool GradientEnabled { get => State.Local.Gradient; set => Local(l => l with { Gradient = value }, null); }

    /// <summary>Gradient end points in fractions of the oriented preview (overlay).</summary>
    public Point GradientStart => ToPoint(State.Local.OrientedGradient(State.Orientation).Start);

    public Point GradientEnd => ToPoint(State.Local.OrientedGradient(State.Orientation).End);

    private static Point ToPoint(SkiaSharp.SKPoint p) => new(p.X, p.Y);

    /// <summary>Overlay: a shape or stroke was drawn (oriented fractions).</summary>
    public void AddMaskItem(MaskItem oriented)
    {
        if (!IsMaskTab)
        {
            return;
        }

        var item = oriented.FromOriented(State.Orientation);
        if (item.Kind == MaskItemKind.Stroke)
        {
            item = item with { Flow = Math.Clamp(BrushFlow / 100.0, 0.02, 1) };
        }

        Change(State with { Mask = State.Mask with { Items = State.Mask.Items.Add(item) } });
    }

    /// <summary>Overlay: the gradient was drawn or one of its ends moved (one undo step per drag).</summary>
    public void SetGradient(Point start, Point end)
    {
        if (!IsMaskTab)
        {
            return;
        }

        Local(l => l.WithOrientedGradient(State.Orientation, new SkiaSharp.SKPoint((float)start.X, (float)start.Y),
            new SkiaSharp.SKPoint((float)end.X, (float)end.Y)) with { Gradient = true }, "mask-gradient");
    }

    [RelayCommand]
    private void ClearMask()
    {
        if (State.Mask.HasItems)
        {
            Change(State with { Mask = State.Mask with { Items = System.Collections.Immutable.ImmutableArray<MaskItem>.Empty } });
        }
    }

    [RelayCommand]
    private void ResetLocal() => Change(State with { Local = LocalAdjust.None, Mask = SubjectMask.Empty });

    /// <summary>Renders the red tint when the mask or orientation changed (≤ 1024 px, cheap).</summary>
    private void UpdateMaskPreview()
    {
        var mask = State.Mask;
        if (ReferenceEquals(mask, _maskPreviewFor) && _maskPreviewOrientation == State.Orientation)
        {
            return;
        }

        _maskPreviewFor = mask;
        _maskPreviewOrientation = State.Orientation;
        var old = MaskPreview;
        if (!mask.HasItems && !mask.Invert)
        {
            MaskPreview = null;
            old?.Dispose();
            return;
        }

        var (ow, oh) = Oriented;
        var k = Math.Min(1.0, 1024.0 / Math.Max(ow, oh));
        var w = Math.Max(1, (int)Math.Round(ow * k));
        var h = Math.Max(1, (int)Math.Round(oh * k));
        using var alpha = MaskRenderer.Render(w, h, mask, State.Orientation);
        using var tint = TintMask(alpha);
        MaskPreview = BitmapConvert.ToAvalonia(tint);
        old?.Dispose();
    }

    private static unsafe SkiaSharp.SKBitmap TintMask(SkiaSharp.SKBitmap alpha, byte r = 235, byte g = 40, byte b = 40)
    {
        var tint = PICTUREit.Core.Imaging.BitmapOps.Create(alpha.Width, alpha.Height);
        var src = (byte*)alpha.GetPixels();
        var dst = (byte*)tint.GetPixels();
        for (var y = 0; y < alpha.Height; y++)
        {
            var s = src + (long)y * alpha.RowBytes;
            var d = dst + (long)y * tint.RowBytes;
            for (var x = 0; x < alpha.Width; x++)
            {
                var a = s[x] * 0.45f / 255f; // premultiplied red, 45 % at full mask
                d[x * 4] = (byte)(b * a);
                d[x * 4 + 1] = (byte)(g * a);
                d[x * 4 + 2] = (byte)(r * a);
                d[x * 4 + 3] = (byte)(255 * a);
            }
        }

        return tint;
    }

    // ------------------------------------------------------------------------------------------------ paint blur (local tab)

    /// <summary>Brush or eraser of the paint blur.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPaintBrush), nameof(IsPaintEraser))]
    private MaskTool _paintTool = MaskTool.Brush;

    public bool IsPaintBrush { get => PaintTool == MaskTool.Brush; set { if (value) PaintTool = MaskTool.Brush; } }
    public bool IsPaintEraser { get => PaintTool == MaskTool.Eraser; set { if (value) PaintTool = MaskTool.Eraser; } }

    /// <summary>Brush width 1 … 100, hardness and softness (soft edge), flow (opacity of one stroke).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaintBrushFraction))]
    private int _paintSize = 30;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaintHardnessFraction))]
    private int _paintHardness = 30;

    [ObservableProperty]
    private int _paintFlow = 50;

    /// <summary>Grey tint where the blur is painted.</summary>
    [ObservableProperty]
    private bool _showPaint = true;

    public double PaintBrushFraction => 0.005 + PaintSize / 100.0 * 0.2;

    public double PaintHardnessFraction => PaintHardness / 100.0;

    [ObservableProperty]
    private Bitmap? _paintPreview;

    private BlurPaint? _paintPreviewFor;
    private Orientation _paintPreviewOrientation;

    public bool HasPaint => State.Paint.HasItems;

    public string PaintCountText => Loc.F("PaintCount", State.Paint.Items.Length);

    private void Paint(Func<BlurPaint, BlurPaint> change, string? key) => Change(State with { Paint = change(State.Paint) }, key);

    public int PaintStrength { get => State.Paint.Strength; set => Paint(p => p with { Strength = value }, nameof(PaintStrength)); }
    public int PaintFeather { get => State.Paint.Feather; set => Paint(p => p with { Feather = value }, nameof(PaintFeather)); }
    public bool PaintLensBokeh { get => State.Paint.LensBokeh; set => Paint(p => p with { LensBokeh = value }, null); }
    public int PaintBokeh { get => State.Paint.Bokeh; set => Paint(p => p with { Bokeh = value }, nameof(PaintBokeh)); }

    /// <summary>Overlay: a stroke was painted (oriented fractions); flow comes from the slider.</summary>
    public void AddPaintItem(MaskItem oriented)
    {
        if (!IsPaintTab)
        {
            return;
        }

        var item = oriented.FromOriented(State.Orientation) with { Flow = Math.Clamp(PaintFlow / 100.0, 0.02, 1), Erase = oriented.Erase || PaintTool == MaskTool.Eraser };
        Paint(p => p with { Items = p.Items.Add(item) }, null);
    }

    [RelayCommand]
    private void ClearPaint()
    {
        if (State.Paint.HasItems)
        {
            Paint(p => p with { Items = System.Collections.Immutable.ImmutableArray<MaskItem>.Empty }, null);
        }
    }

    /// <summary>The painted strength as a grey-blue tint (≤ 1024 px).</summary>
    private void UpdatePaintPreview()
    {
        var paint = State.Paint;
        if (ReferenceEquals(paint, _paintPreviewFor) && _paintPreviewOrientation == State.Orientation)
        {
            return;
        }

        _paintPreviewFor = paint;
        _paintPreviewOrientation = State.Orientation;
        var old = PaintPreview;
        if (!paint.HasItems)
        {
            PaintPreview = null;
            old?.Dispose();
            return;
        }

        var (ow, oh) = Oriented;
        var k = Math.Min(1.0, 1024.0 / Math.Max(ow, oh));
        var w = Math.Max(1, (int)Math.Round(ow * k));
        var h = Math.Max(1, (int)Math.Round(oh * k));
        using var alpha = MaskRenderer.Render(w, h, new SubjectMask { Items = paint.Items, Feather = paint.Feather }, State.Orientation);
        using var tint = TintMask(alpha, 60, 140, 255);
        PaintPreview = BitmapConvert.ToAvalonia(tint);
        old?.Dispose();
    }

    // ------------------------------------------------------------------------------------------------ redact

    /// <summary>Selected area (index into <see cref="EditState.Redactions"/>), −1 = none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedRedaction))]
    [NotifyCanExecuteChangedFor(nameof(DeleteRedactionCommand))]
    private int _selectedRedaction = -1;

    partial void OnSelectedRedactionChanged(int value)
    {
        RaiseRedactTools();
        UpdateRedactionLayers();
    }

    // Tool settings for new areas; with a selection the segment buttons and the slider edit the selected area.
    private RedactionMode _redactMode = RedactionMode.Blur;
    private RedactionShape _redactShape = RedactionShape.Rectangle;
    private int _redactStrength = 70;

    /// <summary>Areas in coordinates of the oriented preview (the overlay draws these).</summary>
    public IReadOnlyList<Redaction> OrientedRedactions => State.Redactions.Select(r => r.ToOriented(State.Orientation)).ToArray();

    public bool HasRedactions => State.HasRedactions;

    public bool HasSelectedRedaction => SelectedRedaction >= 0 && SelectedRedaction < State.Redactions.Length;

    public string RedactCountText => Loc.F("RedactCount", State.Redactions.Length);

    private Redaction? Selected => HasSelectedRedaction ? State.Redactions[SelectedRedaction] : null;

    public RedactionMode RedactMode => Selected?.Mode ?? _redactMode;

    public RedactionShape RedactShape => Selected?.Shape ?? _redactShape;

    public bool IsRedactBlur { get => RedactMode == RedactionMode.Blur; set => SetRedactMode(value, RedactionMode.Blur); }
    public bool IsRedactPixelate { get => RedactMode == RedactionMode.Pixelate; set => SetRedactMode(value, RedactionMode.Pixelate); }
    public bool IsRedactFill { get => RedactMode == RedactionMode.Fill; set => SetRedactMode(value, RedactionMode.Fill); }
    public bool IsRedactRect { get => RedactShape == RedactionShape.Rectangle; set => SetRedactShape(value, RedactionShape.Rectangle); }
    public bool IsRedactEllipse { get => RedactShape == RedactionShape.Ellipse; set => SetRedactShape(value, RedactionShape.Ellipse); }

    /// <summary>Strength does nothing for "fill".</summary>
    public bool HasRedactStrength => RedactMode != RedactionMode.Fill;

    public int RedactStrength
    {
        get => Selected?.Strength ?? _redactStrength;
        set
        {
            value = Math.Clamp(value, 10, 100);
            _redactStrength = value;
            if (Selected is { } r && r.Strength != value)
            {
                ReplaceRedaction(SelectedRedaction, r with { Strength = value }, nameof(RedactStrength));
            }
            else
            {
                RaiseRedactTools();
            }
        }
    }

    /// <summary>Blur only: soft edge around the area (0 = hard).</summary>
    public bool HasRedactFeather => RedactMode == RedactionMode.Blur;

    public int RedactFeather
    {
        get => Selected?.Feather ?? _redactFeather;
        set
        {
            value = Math.Clamp(value, 0, 100);
            _redactFeather = value;
            if (Selected is { } r && r.Feather != value)
            {
                ReplaceRedaction(SelectedRedaction, r with { Feather = value }, nameof(RedactFeather));
            }
            else
            {
                RaiseRedactTools();
            }
        }
    }

    private int _redactFeather = 30;

    private void SetRedactMode(bool on, RedactionMode mode)
    {
        if (!on)
        {
            return;
        }

        _redactMode = mode;
        if (Selected is { } r && r.Mode != mode)
        {
            ReplaceRedaction(SelectedRedaction, r with { Mode = mode });
        }
        else
        {
            RaiseRedactTools();
        }
    }

    private void SetRedactShape(bool on, RedactionShape shape)
    {
        if (!on)
        {
            return;
        }

        _redactShape = shape;
        if (Selected is { } r && r.Shape != shape)
        {
            ReplaceRedaction(SelectedRedaction, r with { Shape = shape });
        }
        else
        {
            RaiseRedactTools();
        }
    }

    private void RaiseRedactTools()
    {
        foreach (var name in new[]
                 {
                     nameof(RedactMode), nameof(RedactShape), nameof(IsRedactBlur), nameof(IsRedactPixelate), nameof(IsRedactFill),
                     nameof(IsRedactRect), nameof(IsRedactEllipse), nameof(RedactStrength), nameof(HasRedactStrength),
                     nameof(RedactFeather), nameof(HasRedactFeather)
                 })
        {
            OnPropertyChanged(name);
        }
    }

    private void ReplaceRedaction(int index, Redaction value, string? coalesceKey = null)
    {
        if (index < 0 || index >= State.Redactions.Length)
        {
            return;
        }

        Change(State with { Redactions = State.Redactions.SetItem(index, value.Normalize()) }, coalesceKey);
    }

    /// <summary>Overlay: a new area was drawn (oriented fractions). It gets the current tool settings and is selected.</summary>
    public void AddRedaction(Redaction oriented)
    {
        if (!IsRedactTab)
        {
            return;
        }

        var area = (oriented.FromOriented(State.Orientation) with { Mode = _redactMode, Shape = _redactShape, Strength = _redactStrength, Feather = _redactFeather }).Normalize();
        Change(State with { Redactions = State.Redactions.Add(area) });
        SelectedRedaction = State.Redactions.Length - 1;
    }

    /// <summary>Overlay: the selected area was moved or resized (one undo step per drag).</summary>
    public void MoveRedaction(int index, Redaction oriented)
    {
        if (!IsRedactTab || index < 0 || index >= State.Redactions.Length)
        {
            return;
        }

        var current = State.Redactions[index];
        var moved = oriented.FromOriented(State.Orientation);
        ReplaceRedaction(index, current with { X = moved.X, Y = moved.Y, Width = moved.Width, Height = moved.Height, Corners = moved.Corners }, "redact-geometry");
    }

    // ------------------------------------------------------------------------------------------------ redact: list and context menu

    /// <summary>One row per area (topmost last in the state, shown first here).</summary>
    public ObservableCollection<RedactionLayer> RedactionLayers { get; } = [];

    private void UpdateRedactionLayers()
    {
        var items = State.Redactions;
        if (RedactionLayers.Count == items.Length)
        {
            for (var i = 0; i < items.Length; i++)
            {
                RedactionLayers[items.Length - 1 - i].Update(i, items[i], i == SelectedRedaction);
            }

            return;
        }

        RedactionLayers.Clear();
        for (var i = items.Length - 1; i >= 0; i--)
        {
            var layer = new RedactionLayer(this);
            layer.Update(i, items[i], i == SelectedRedaction);
            RedactionLayers.Add(layer);
        }
    }

    private bool ValidRedaction(int index) => index >= 0 && index < State.Redactions.Length;

    public void SelectRedaction(int index) => SelectedRedaction = ValidRedaction(index) ? index : -1;

    public void DeleteRedactionAt(int index)
    {
        if (!ValidRedaction(index))
        {
            return;
        }

        SelectedRedaction = -1;
        Change(State with { Redactions = State.Redactions.RemoveAt(index) });
    }

    public void DuplicateRedaction(int index)
    {
        if (!ValidRedaction(index))
        {
            return;
        }

        var r = State.Redactions[index];
        const float offset = 0.02f;
        var copy = r.IsQuad
            ? r.WithQuad(r.Quad.Select(p => new SkiaSharp.SKPoint(p.X + offset, p.Y + offset)).ToArray())
            : r with { X = r.X + offset, Y = r.Y + offset };
        Change(State with { Redactions = State.Redactions.Add(copy.Normalize()) });
        SelectedRedaction = State.Redactions.Length - 1;
    }

    /// <summary>Perspective on: the rectangle becomes four free corners. Off: back to the bounding rectangle.</summary>
    public void SetRedactionPerspective(int index, bool on)
    {
        if (!ValidRedaction(index))
        {
            return;
        }

        var r = State.Redactions[index];
        ReplaceRedaction(index, on ? r.WithQuad(r.Quad) : r.ToRectangle());
        SelectRedaction(index); // the corner handles appear right away
    }

    public void SetRedactionHidden(int index, bool hidden)
    {
        if (ValidRedaction(index))
        {
            ReplaceRedaction(index, State.Redactions[index] with { Hidden = hidden });
        }
    }

    public void SetRedactionMode(int index, RedactionMode mode)
    {
        if (ValidRedaction(index))
        {
            ReplaceRedaction(index, State.Redactions[index] with { Mode = mode });
            RaiseRedactTools();
        }
    }

    public void SetRedactionShape(int index, RedactionShape shape)
    {
        if (ValidRedaction(index))
        {
            ReplaceRedaction(index, State.Redactions[index] with { Shape = shape });
            RaiseRedactTools();
        }
    }

    /// <summary>+1 = one step to the front (drawn later), −1 = one step back.</summary>
    public void MoveRedactionOrder(int index, int delta)
    {
        var target = index + delta;
        if (!ValidRedaction(index) || !ValidRedaction(target))
        {
            return;
        }

        var item = State.Redactions[index];
        var list = State.Redactions.RemoveAt(index).Insert(target, item);
        Change(State with { Redactions = list });
        SelectedRedaction = target;
    }

    private bool CanDeleteRedaction() => HasSelectedRedaction;

    [RelayCommand(CanExecute = nameof(CanDeleteRedaction))]
    private void DeleteRedaction()
    {
        if (!HasSelectedRedaction)
        {
            return;
        }

        var index = SelectedRedaction;
        SelectedRedaction = -1;
        Change(State with { Redactions = State.Redactions.RemoveAt(index) });
    }

    [RelayCommand]
    private void ClearRedactions()
    {
        SelectedRedaction = -1;
        if (State.HasRedactions)
        {
            Change(State with { Redactions = System.Collections.Immutable.ImmutableArray<Redaction>.Empty });
        }
    }

    [RelayCommand]
    private void ResetEffects() => Change(State with { Fx = Effects.None, Adjust = State.Adjust with { Vignette = 0 } });
}
