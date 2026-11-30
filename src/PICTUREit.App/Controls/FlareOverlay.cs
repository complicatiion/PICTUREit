using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace PICTUREit.App.Controls;

/// <summary>
/// Light sources of all flare layers over the preview:
/// <list type="bullet">
/// <item>click / drag a marker – select and move it; click elsewhere – the selected light jumps there</item>
/// <item>Shift+click – new flare (+), Alt+click – remove (−), Alt+drag – duplicate</item>
/// <item>right-click on a marker – context menu</item>
/// </list>
/// Positions are fractions (0 … 1) of the picture shown in <see cref="ImageRect"/>.
/// </summary>
public sealed class FlareOverlay : Control
{
    public static readonly StyledProperty<IBrush?> AccentProperty =
        AvaloniaProperty.Register<FlareOverlay, IBrush?>(nameof(Accent));

    private const double HandleRadius = 7;
    private const double GrabRadius = 12;

    private int _drag = -1;
    private Point _start;
    private bool _moved;
    private bool _altDrag;
    private Point? _pointer;
    private KeyModifiers _mods;
    private TopLevel? _top;

    static FlareOverlay()
    {
        AffectsRender<FlareOverlay>(AccentProperty);
    }

    public FlareOverlay()
    {
        ClipToBounds = true;
    }

    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    public Rect ImageRect { get; private set; }

    public IReadOnlyList<(double X, double Y, bool Selected, bool Visible)> Spots { get; private set; } = [];

    /// <summary>Marker pressed (index) – select it.</summary>
    public event Action<int>? Selected;

    /// <summary>Light dragged: index, x, y.</summary>
    public event Action<int, double, double>? Moved;

    /// <summary>Shift+click: new flare at x, y.</summary>
    public event Action<double, double>? AddRequested;

    /// <summary>Alt+click on a marker.</summary>
    public event Action<int>? DeleteRequested;

    /// <summary>Alt+drag on a marker: the copy is selected and dragged on (returns the copy's index or −1).</summary>
    public event Func<int, int>? DuplicateRequested;

    /// <summary>Right-click on a marker.</summary>
    public event Action<int>? MenuRequested;

    public void Update(Rect imageRect, IReadOnlyList<(double X, double Y, bool Selected, bool Visible)> spots)
    {
        if (imageRect == ImageRect && spots.SequenceEqual(Spots))
        {
            return;
        }

        ImageRect = imageRect;
        Spots = spots;
        InvalidateVisual();
    }

    private Point ToScreen(double x, double y) => new(ImageRect.X + x * ImageRect.Width, ImageRect.Y + y * ImageRect.Height);

    private (double X, double Y) ToFraction(Point p) => ((p.X - ImageRect.X) / ImageRect.Width, (p.Y - ImageRect.Y) / ImageRect.Height);

    private int HitTest(Point p)
    {
        for (var i = Spots.Count - 1; i >= 0; i--)
        {
            var c = ToScreen(Spots[i].X, Spots[i].Y);
            if (Math.Abs(c.X - p.X) <= GrabRadius && Math.Abs(c.Y - p.Y) <= GrabRadius)
            {
                return i;
            }
        }

        return -1;
    }

    private int SelectedIndex
    {
        get
        {
            for (var i = 0; i < Spots.Count; i++)
            {
                if (Spots[i].Selected)
                {
                    return i;
                }
            }

            return -1;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        _top?.AddHandler(KeyDownEvent, OnTopKey, RoutingStrategies.Tunnel, true);
        _top?.AddHandler(KeyUpEvent, OnTopKey, RoutingStrategies.Tunnel, true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _top?.RemoveHandler(KeyDownEvent, OnTopKey);
        _top?.RemoveHandler(KeyUpEvent, OnTopKey);
        _top = null;
    }

    private void OnTopKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != _mods && IsVisible)
        {
            _mods = e.KeyModifiers;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (ImageRect.Width <= 0)
        {
            return;
        }

        var accent = Accent ?? Brushes.DodgerBlue;
        var shadow = new Pen(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), 3);
        using (context.PushClip(ImageRect.Inflate(HandleRadius * 2)))
        {
            for (var i = 0; i < Spots.Count; i++)
            {
                var s = Spots[i];
                var c = ToScreen(s.X, s.Y);
                if (s.Selected)
                {
                    // Crosshair through the selected light.
                    var line = new Pen(Brushes.White, 1.2);
                    foreach (var d in new[] { new Vector(1, 0), new Vector(0, 1) })
                    {
                        context.DrawLine(shadow, c - d * 22, c - d * 11);
                        context.DrawLine(shadow, c + d * 11, c + d * 22);
                        context.DrawLine(line, c - d * 22, c - d * 11);
                        context.DrawLine(line, c + d * 11, c + d * 22);
                    }

                    context.DrawEllipse(accent, new Pen(Brushes.White, 2), c, HandleRadius, HandleRadius);
                }
                else if (s.Visible)
                {
                    context.DrawEllipse(new SolidColorBrush(Color.FromArgb(130, 0, 0, 0)), new Pen(Brushes.White, 1.5), c, HandleRadius - 1, HandleRadius - 1);
                }
                else
                {
                    context.DrawEllipse(null, new Pen(new SolidColorBrush(Colors.White, 0.6), 1.2, new DashStyle([2, 2], 0)), c, HandleRadius - 1, HandleRadius - 1);
                }
            }
        }

        // + / − next to the cursor (Shift adds, Alt removes).
        if (_pointer is { } p && _drag < 0 && ImageRect.Contains(p))
        {
            var minus = _mods.HasFlag(KeyModifiers.Alt) && HitTest(p) >= 0;
            if (minus || _mods.HasFlag(KeyModifiers.Shift))
            {
                var at = p + new Vector(12, 12);
                context.DrawEllipse(new SolidColorBrush(Color.FromArgb(190, 0, 0, 0)), null, at, 7, 7);
                var pen = new Pen(Brushes.White, 1.6);
                context.DrawLine(pen, at + new Vector(-3.5, 0), at + new Vector(3.5, 0));
                if (!minus)
                {
                    context.DrawLine(pen, at + new Vector(0, -3.5), at + new Vector(0, 3.5));
                }
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        var p = point.Position;
        if (ImageRect.Width <= 0)
        {
            return;
        }

        var hit = HitTest(p);
        if (point.Properties.IsRightButtonPressed)
        {
            if (hit >= 0)
            {
                Selected?.Invoke(hit);
                MenuRequested?.Invoke(hit);
                e.Handled = true;
            }

            return;
        }

        if (!point.Properties.IsLeftButtonPressed || !ImageRect.Inflate(GrabRadius).Contains(p))
        {
            return;
        }

        var (fx, fy) = ToFraction(p);
        var mods = e.KeyModifiers;
        if (mods.HasFlag(KeyModifiers.Shift))
        {
            AddRequested?.Invoke(fx, fy);
            e.Handled = true;
            return;
        }

        _start = p;
        _moved = false;
        _altDrag = mods.HasFlag(KeyModifiers.Alt) && hit >= 0;
        if (hit >= 0)
        {
            _drag = hit;
            Selected?.Invoke(hit);
        }
        else if (SelectedIndex is var sel and >= 0 && !mods.HasFlag(KeyModifiers.Alt))
        {
            // Click beside the markers: the selected light jumps there and follows the drag.
            _drag = sel;
            _moved = true;
            Moved?.Invoke(sel, fx, fy);
        }
        else
        {
            return;
        }

        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        _pointer = p;
        _mods = e.KeyModifiers;
        if (_drag < 0)
        {
            Cursor = HitTest(p) >= 0 ? new Cursor(StandardCursorType.SizeAll) : ImageRect.Contains(p) ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
            InvalidateVisual();
            return;
        }

        var d = p - _start;
        if (!_moved && Math.Abs(d.X) + Math.Abs(d.Y) < 4)
        {
            return;
        }

        if (!_moved && _altDrag)
        {
            // Alt+drag: a copy follows the pointer, the original stays.
            var copy = DuplicateRequested?.Invoke(_drag) ?? -1;
            if (copy < 0)
            {
                _drag = -1;
                e.Pointer.Capture(null);
                return;
            }

            _drag = copy;
        }

        _moved = true;
        var (fx, fy) = ToFraction(p);
        Moved?.Invoke(_drag, fx, fy);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag < 0)
        {
            return;
        }

        var index = _drag;
        var remove = _altDrag && !_moved;
        _drag = -1;
        _altDrag = false;
        e.Pointer.Capture(null);
        if (remove)
        {
            DeleteRequested?.Invoke(index);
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

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = -1;
        _altDrag = false;
    }
}
