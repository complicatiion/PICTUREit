using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PICTUREit.App.ViewModels;
using PICTUREit.Core.Editing;

namespace PICTUREit.App.Controls;

/// <summary>
/// Paints the subject mask over the preview (vehicle photography: mark the car, the background gets blurred):
/// <list type="bullet">
/// <item>brush / eraser – paint (Alt = the other one, Shift+click = straight line); the circle shows size and + / −</item>
/// <item>rectangle / ellipse – drag (Alt or "subtract" removes, Shift = square/circle)</item>
/// <item>gradient – drag from where the effect is full (far) to where it ends (near); the ends can be moved</item>
/// <item>wheel – zoom, right or middle mouse button – pan</item>
/// </list>
/// Coordinates are fractions (0 … 1) of the oriented image shown in <see cref="ImageRect"/>.
/// </summary>
public sealed class MaskOverlay : Control
{
    public static readonly StyledProperty<Rect> ImageRectProperty =
        AvaloniaProperty.Register<MaskOverlay, Rect>(nameof(ImageRect));

    public static readonly StyledProperty<Bitmap?> MaskImageProperty =
        AvaloniaProperty.Register<MaskOverlay, Bitmap?>(nameof(MaskImage));

    public static readonly StyledProperty<bool> ShowMaskProperty =
        AvaloniaProperty.Register<MaskOverlay, bool>(nameof(ShowMask), true);

    public static readonly StyledProperty<MaskTool> ToolProperty =
        AvaloniaProperty.Register<MaskOverlay, MaskTool>(nameof(Tool));

    public static readonly StyledProperty<double> BrushFractionProperty =
        AvaloniaProperty.Register<MaskOverlay, double>(nameof(BrushFraction), 0.05);

    public static readonly StyledProperty<double> BrushHardnessProperty =
        AvaloniaProperty.Register<MaskOverlay, double>(nameof(BrushHardness), 0.6);

    public static readonly StyledProperty<bool> SubtractProperty =
        AvaloniaProperty.Register<MaskOverlay, bool>(nameof(Subtract));

    public static readonly StyledProperty<bool> GradientEnabledProperty =
        AvaloniaProperty.Register<MaskOverlay, bool>(nameof(GradientEnabled));

    public static readonly StyledProperty<Point> GradientStartProperty =
        AvaloniaProperty.Register<MaskOverlay, Point>(nameof(GradientStart));

    public static readonly StyledProperty<Point> GradientEndProperty =
        AvaloniaProperty.Register<MaskOverlay, Point>(nameof(GradientEnd));

    public static readonly StyledProperty<IBrush?> AccentProperty =
        AvaloniaProperty.Register<MaskOverlay, IBrush?>(nameof(Accent));

    private enum Drag
    {
        None,
        Stroke,
        Shape,
        Gradient,
        GradientStart,
        GradientEnd,
        Pan
    }

    private static readonly IBrush Tint = new SolidColorBrush(Color.FromArgb(115, 235, 40, 40));

    private Drag _drag;
    private Point _start;
    private Point? _pointer;
    private readonly List<Point> _points = [];
    private bool _erase;
    private Rect _shape;
    private Point _g1, _g2;
    private Vector _panStartOffset;
    private Point? _lastEnd;
    private KeyModifiers _mods;
    private TopLevel? _top;

    static MaskOverlay()
    {
        AffectsRender<MaskOverlay>(ImageRectProperty, MaskImageProperty, ShowMaskProperty, ToolProperty, BrushFractionProperty,
            GradientEnabledProperty, GradientStartProperty, GradientEndProperty, AccentProperty, SubtractProperty);
    }

    public MaskOverlay()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public Rect ImageRect { get => GetValue(ImageRectProperty); set => SetValue(ImageRectProperty, value); }
    public Bitmap? MaskImage { get => GetValue(MaskImageProperty); set => SetValue(MaskImageProperty, value); }
    public bool ShowMask { get => GetValue(ShowMaskProperty); set => SetValue(ShowMaskProperty, value); }
    public MaskTool Tool { get => GetValue(ToolProperty); set => SetValue(ToolProperty, value); }
    public double BrushFraction { get => GetValue(BrushFractionProperty); set => SetValue(BrushFractionProperty, value); }
    public double BrushHardness { get => GetValue(BrushHardnessProperty); set => SetValue(BrushHardnessProperty, value); }
    public bool Subtract { get => GetValue(SubtractProperty); set => SetValue(SubtractProperty, value); }
    public bool GradientEnabled { get => GetValue(GradientEnabledProperty); set => SetValue(GradientEnabledProperty, value); }
    public Point GradientStart { get => GetValue(GradientStartProperty); set => SetValue(GradientStartProperty, value); }
    public Point GradientEnd { get => GetValue(GradientEndProperty); set => SetValue(GradientEndProperty, value); }
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    /// <summary>The canvas below: wheel zoom and panning are forwarded to it.</summary>
    public ImageCanvas? View { get; set; }

    /// <summary>A stroke or shape was finished (oriented fractions).</summary>
    public event Action<MaskItem>? ItemCreated;

    /// <summary>The gradient was drawn or an end moved: start (full effect), end (no effect).</summary>
    public event Action<Point, Point>? GradientChanged;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        _top?.AddHandler(KeyDownEvent, OnTopKey, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        _top?.AddHandler(KeyUpEvent, OnTopKey, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _top?.RemoveHandler(KeyDownEvent, OnTopKey);
        _top?.RemoveHandler(KeyUpEvent, OnTopKey);
        _top = null;
    }

    // Alt pressed or released: the + / − badge follows right away.
    private void OnTopKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != _mods && IsVisible)
        {
            _mods = e.KeyModifiers;
            InvalidateVisual();
        }
    }

    /// <summary>The next stroke or shape removes from the mask.</summary>
    private bool Erasing(bool alt) => Tool switch
    {
        MaskTool.Brush or MaskTool.Eraser => (Tool == MaskTool.Eraser) != alt,
        _ => Subtract != alt
    };

    private static void DrawBadge(DrawingContext context, Point at, bool minus)
    {
        // Photoshop-like + / − next to the cursor.
        context.DrawEllipse(new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)), null, at, 7, 7);
        var pen = new Pen(Brushes.White, 1.6);
        context.DrawLine(pen, at + new Vector(-3.5, 0), at + new Vector(3.5, 0));
        if (!minus)
        {
            context.DrawLine(pen, at + new Vector(0, -3.5), at + new Vector(0, 3.5));
        }
    }

    private double BrushPixels => BrushFraction * Math.Max(ImageRect.Width, ImageRect.Height);

    private Point ToScreen(Point f) => new(ImageRect.X + f.X * ImageRect.Width, ImageRect.Y + f.Y * ImageRect.Height);

    private Point ToFraction(Point p) => new((p.X - ImageRect.X) / ImageRect.Width, (p.Y - ImageRect.Y) / ImageRect.Height);

    // ------------------------------------------------------------------------------------------------ render

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (ImageRect.Width <= 0)
        {
            return;
        }

        var accent = Accent ?? Brushes.DodgerBlue;
        using (context.PushClip(ImageRect))
        {
            if (ShowMask && MaskImage is { } mask)
            {
                context.DrawImage(mask, new Rect(mask.Size), ImageRect);
            }

            // In-progress stroke / shape (the finished one arrives as part of the mask image).
            if (_drag == Drag.Stroke && _points.Count > 0)
            {
                var pen = new Pen(_erase ? new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)) : Tint, BrushPixels,
                    lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(ToScreen(_points[0]), false);
                    foreach (var p in _points.Skip(1))
                    {
                        g.LineTo(ToScreen(p));
                    }

                    if (_points.Count == 1)
                    {
                        g.LineTo(ToScreen(_points[0]) + new Vector(0.1, 0));
                    }
                }

                context.DrawGeometry(null, pen, geometry);
            }

            if (_drag == Drag.Shape && _shape.Width > 0)
            {
                var fill = _erase ? null : Tint;
                var pen = new Pen(_erase ? Brushes.White : accent, 1.5, _erase ? new DashStyle([4, 3], 0) : null);
                if (Tool == MaskTool.Ellipse)
                {
                    context.DrawEllipse(fill, pen, _shape.Center, _shape.Width / 2, _shape.Height / 2);
                }
                else
                {
                    context.DrawRectangle(fill, pen, _shape);
                }
            }
        }

        if (GradientEnabled && (Tool == MaskTool.Gradient || _drag is Drag.Gradient or Drag.GradientStart or Drag.GradientEnd))
        {
            DrawGradient(context, accent);
        }

        if (_drag is Drag.None or Drag.Stroke && Tool is MaskTool.Brush or MaskTool.Eraser && _pointer is { } at && ImageRect.Contains(at))
        {
            var r = BrushPixels / 2;
            context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), 3), at, r, r);
            context.DrawEllipse(null, new Pen(Brushes.White, 1.2), at, r, r);
            DrawBadge(context, at + new Vector(10, 10), _drag == Drag.Stroke ? _erase : Erasing(_mods.HasFlag(KeyModifiers.Alt)));
        }
        else if (_drag is Drag.None or Drag.Shape && Tool is MaskTool.Rectangle or MaskTool.Ellipse && _pointer is { } sp && ImageRect.Contains(sp))
        {
            DrawBadge(context, sp + new Vector(12, 12), _drag == Drag.Shape ? _erase : Erasing(_mods.HasFlag(KeyModifiers.Alt)));
        }
    }

    private void DrawGradient(DrawingContext context, IBrush accent)
    {
        var a = ToScreen(_drag is Drag.Gradient or Drag.GradientStart or Drag.GradientEnd ? _g1 : GradientStart);
        var b = ToScreen(_drag is Drag.Gradient or Drag.GradientStart or Drag.GradientEnd ? _g2 : GradientEnd);
        var d = b - a;
        var len = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        if (len < 1)
        {
            return;
        }

        // Lines across the image at both ends (perpendicular to the drag), like the linear gradient in Lightroom.
        var n = new Vector(-d.Y / len, d.X / len) * Math.Max(ImageRect.Width, ImageRect.Height) * 1.5;
        var shadow = new Pen(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), 3);
        var full = new Pen(Brushes.White, 1.5);
        var none = new Pen(Brushes.White, 1.2, new DashStyle([5, 4], 0));
        using (context.PushClip(ImageRect))
        {
            context.DrawLine(shadow, a - n, a + n);
            context.DrawLine(full, a - n, a + n);
            context.DrawLine(shadow, b - n, b + n);
            context.DrawLine(none, b - n, b + n);
            context.DrawLine(new Pen(accent, 1.5), a, b);
        }

        foreach (var (p, filled) in new[] { (a, true), (b, false) })
        {
            context.DrawEllipse(filled ? accent : Brushes.White, new Pen(filled ? Brushes.White : accent, 2), p, 7, 7);
        }
    }

    // ------------------------------------------------------------------------------------------------ input

    private static bool Near(Point a, Point b) => Math.Abs(a.X - b.X) <= 10 && Math.Abs(a.Y - b.Y) <= 10;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        var p = point.Position;
        if (ImageRect.Width <= 0)
        {
            return;
        }

        if (point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed)
        {
            if (View is not null)
            {
                _drag = Drag.Pan;
                _start = p;
                _panStartOffset = View.Offset;
                e.Pointer.Capture(this);
                Cursor = new Cursor(StandardCursorType.SizeAll);
                e.Handled = true;
            }

            return;
        }

        if (!point.Properties.IsLeftButtonPressed || !ImageRect.Inflate(12).Contains(p))
        {
            return;
        }

        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        _start = p;
        switch (Tool)
        {
            case MaskTool.Brush:
            case MaskTool.Eraser:
                _drag = Drag.Stroke;
                _erase = (Tool == MaskTool.Eraser) != alt;
                _points.Clear();
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _lastEnd is { } last)
                {
                    _points.Add(last); // Shift+click: straight line from the end of the last stroke
                }

                _points.Add(Clamp(ToFraction(p)));
                break;
            case MaskTool.Rectangle:
            case MaskTool.Ellipse:
                _drag = Drag.Shape;
                _erase = Subtract != alt;
                _shape = new Rect(p, p);
                break;
            case MaskTool.Gradient:
                _g1 = GradientStart;
                _g2 = GradientEnd;
                if (GradientEnabled && Near(p, ToScreen(GradientStart)))
                {
                    _drag = Drag.GradientStart;
                }
                else if (GradientEnabled && Near(p, ToScreen(GradientEnd)))
                {
                    _drag = Drag.GradientEnd;
                }
                else
                {
                    _drag = Drag.Gradient;
                    _g1 = _g2 = Clamp(ToFraction(p));
                }

                break;
        }

        e.Pointer.Capture(this);
        InvalidateVisual();
        e.Handled = true;
    }

    private static Point Clamp(Point f) => new(Math.Clamp(f.X, 0, 1), Math.Clamp(f.Y, 0, 1));

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        _pointer = p;
        _mods = e.KeyModifiers;
        switch (_drag)
        {
            case Drag.None:
                Cursor = Tool switch
                {
                    MaskTool.Brush or MaskTool.Eraser => new Cursor(StandardCursorType.None),
                    MaskTool.Gradient when GradientEnabled && (Near(p, ToScreen(GradientStart)) || Near(p, ToScreen(GradientEnd))) => new Cursor(StandardCursorType.SizeAll),
                    _ => new Cursor(StandardCursorType.Cross)
                };
                if (!ImageRect.Contains(p))
                {
                    Cursor = Cursor.Default;
                }

                InvalidateVisual();
                return;
            case Drag.Pan:
                View?.SetView(View.Zoom, _panStartOffset + (p - _start));
                break;
            case Drag.Stroke:
            {
                var f = Clamp(ToFraction(p));
                var last = _points[^1];
                // Points about every 1/8 brush diameter: smooth strokes, small state.
                var minStep = Math.Max(1.5, BrushPixels / 8) / Math.Max(ImageRect.Width, ImageRect.Height);
                if (Math.Abs(f.X - last.X) + Math.Abs(f.Y - last.Y) >= minStep)
                {
                    _points.Add(f);
                }

                break;
            }
            case Drag.Shape:
            {
                var end = p;
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                {
                    var side = Math.Max(Math.Abs(p.X - _start.X), Math.Abs(p.Y - _start.Y));
                    end = new Point(_start.X + Math.Sign(p.X - _start.X) * side, _start.Y + Math.Sign(p.Y - _start.Y) * side);
                }

                _shape = new Rect(_start, end).Normalize().Intersect(ImageRect);
                break;
            }
            case Drag.Gradient:
            case Drag.GradientEnd:
                _g2 = Clamp(ToFraction(p));
                break;
            case Drag.GradientStart:
                _g1 = Clamp(ToFraction(p));
                break;
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == Drag.None)
        {
            return;
        }

        var drag = _drag;
        var points = _points.ToArray(); // releasing the capture below raises CaptureLost
        _drag = Drag.None;
        e.Pointer.Capture(null);
        Cursor = Cursor.Default;
        switch (drag)
        {
            case Drag.Stroke when points.Length > 0:
                _lastEnd = points[^1];
                ItemCreated?.Invoke(MaskItem.Stroke(points.SelectMany(q => new[] { (float)q.X, (float)q.Y }), BrushFraction,
                    BrushHardness, _erase));
                break;
            case Drag.Shape when _shape.Width >= 3 && _shape.Height >= 3:
            {
                var a = ToFraction(_shape.TopLeft);
                var b = ToFraction(_shape.BottomRight);
                ItemCreated?.Invoke(MaskItem.Shape(Tool == MaskTool.Ellipse ? MaskItemKind.Ellipse : MaskItemKind.Rectangle,
                    a.X, a.Y, b.X - a.X, b.Y - a.Y, _erase));
                break;
            }
            case Drag.Gradient or Drag.GradientStart or Drag.GradientEnd:
            {
                var d = (_g2 - _g1) * Math.Max(ImageRect.Width, ImageRect.Height);
                if (Math.Abs(d.X) + Math.Abs(d.Y) >= 8)
                {
                    GradientChanged?.Invoke(_g1, _g2);
                }

                break;
            }
        }

        _points.Clear();
        _shape = default;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_drag == Drag.None)
        {
            return;
        }

        _drag = Drag.None;
        _points.Clear();
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (View is null || _drag != Drag.None)
        {
            return;
        }

        View.ZoomTo(View.Zoom * Math.Pow(1.2, e.Delta.Y), e.GetPosition(View));
        e.Handled = true;
    }
}
