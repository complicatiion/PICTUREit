using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using PICTUREit.Core.Editing;
using SkiaSharp;

namespace PICTUREit.App.Controls;

/// <summary>
/// Areas to make unrecognisable (licence plates, faces …), drawn over the preview:
/// <list type="bullet">
/// <item>drag on the image – new area (Shift = square / circle)</item>
/// <item>click an area – select it, drag – move; corner and edge handles – resize</item>
/// <item>Ctrl + corner – perspective: only this corner moves (slanted plates); a distorted area keeps its free corners</item>
/// <item>right-click an area – context menu (<see cref="ContextRequested"/>)</item>
/// <item>wheel – zoom, middle mouse button or Space + drag – pan</item>
/// </list>
/// Items are in fractions (0 … 1) of the oriented image shown in <see cref="ImageRect"/>.
/// </summary>
public sealed class RedactOverlay : Control
{
    public static readonly StyledProperty<Rect> ImageRectProperty =
        AvaloniaProperty.Register<RedactOverlay, Rect>(nameof(ImageRect));

    public static readonly StyledProperty<IReadOnlyList<Redaction>?> ItemsProperty =
        AvaloniaProperty.Register<RedactOverlay, IReadOnlyList<Redaction>?>(nameof(Items));

    public static readonly StyledProperty<int> SelectedIndexProperty =
        AvaloniaProperty.Register<RedactOverlay, int>(nameof(SelectedIndex), -1, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<RedactionShape> NewShapeProperty =
        AvaloniaProperty.Register<RedactOverlay, RedactionShape>(nameof(NewShape));

    public static readonly StyledProperty<IBrush?> AccentProperty =
        AvaloniaProperty.Register<RedactOverlay, IBrush?>(nameof(Accent));

    private enum Drag
    {
        None,
        Create,
        Move,
        Corner,
        Edge,
        Pan
    }

    private const double HandleSize = 8;
    private const double MinPixels = 4;

    private Drag _drag;
    private Point _start;
    private Redaction? _startItem;
    private Redaction? _live;
    private int _handle; // corner 0..3 (TL, TR, BR, BL) or edge 0..3 (top, right, bottom, left)
    private bool _perspective;
    private Vector _panStartOffset;
    private bool _space;

    static RedactOverlay()
    {
        AffectsRender<RedactOverlay>(ImageRectProperty, ItemsProperty, SelectedIndexProperty, AccentProperty, NewShapeProperty);
    }

    public RedactOverlay()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public Rect ImageRect { get => GetValue(ImageRectProperty); set => SetValue(ImageRectProperty, value); }

    public IReadOnlyList<Redaction>? Items { get => GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }

    public int SelectedIndex { get => GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }

    /// <summary>Shape of areas drawn next.</summary>
    public RedactionShape NewShape { get => GetValue(NewShapeProperty); set => SetValue(NewShapeProperty, value); }

    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    /// <summary>The canvas below: wheel zoom and panning are forwarded to it.</summary>
    public ImageCanvas? View { get; set; }

    /// <summary>A new area was drawn (oriented fractions).</summary>
    public event Action<Redaction>? Created;

    /// <summary>An area was moved, resized or distorted: index, new geometry (oriented fractions).</summary>
    public event Action<int, Redaction>? Changed;

    /// <summary>Right-click on an area: index (already selected) – the view opens the context menu.</summary>
    public event Action<int>? ContextRequested;

    private int Count => Items?.Count ?? 0;

    private Redaction ItemAt(int i) => i == SelectedIndex && _live is not null && _drag != Drag.Create ? _live : Items![i];

    private Point ToScreen(SKPoint f) => new(ImageRect.X + f.X * ImageRect.Width, ImageRect.Y + f.Y * ImageRect.Height);

    private SKPoint ToFraction(Point p) => new((float)((p.X - ImageRect.X) / ImageRect.Width), (float)((p.Y - ImageRect.Y) / ImageRect.Height));

    private Point[] ScreenQuad(Redaction r) => r.Quad.Select(ToScreen).ToArray();

    // ------------------------------------------------------------------------------------------------ render

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (ImageRect.Width <= 0)
        {
            return;
        }

        var accent = Accent ?? Brushes.DodgerBlue;
        var shadow = new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 3);
        var line = new Pen(Brushes.White, 1.2, new DashStyle([4, 3], 0));
        var hidden = new Pen(new SolidColorBrush(Colors.White, 0.45), 1, new DashStyle([2, 4], 0));
        var selectedLine = new Pen(accent, 2);

        using (context.PushClip(ImageRect))
        {
            for (var i = 0; i < Count; i++)
            {
                var r = ItemAt(i);
                var geometry = Outline(r);
                var selected = i == SelectedIndex;
                if (r.Hidden && !selected)
                {
                    context.DrawGeometry(null, hidden, geometry);
                    continue;
                }

                context.DrawGeometry(null, shadow, geometry);
                context.DrawGeometry(null, selected ? selectedLine : line, geometry);
                if (selected && (r.Shape == RedactionShape.Ellipse || r.IsQuad))
                {
                    context.DrawGeometry(null, new Pen(new SolidColorBrush(Colors.White, 0.5), 1, new DashStyle([2, 3], 0)), Polygon(ScreenQuad(r)));
                }
            }

            if (_drag == Drag.Create && _live is { } fresh)
            {
                var geometry = Outline(fresh);
                context.DrawGeometry(null, shadow, geometry);
                context.DrawGeometry(null, selectedLine, geometry);
            }
        }

        if (SelectedIndex >= 0 && SelectedIndex < Count && _drag != Drag.Create)
        {
            var r = ItemAt(SelectedIndex);
            var q = ScreenQuad(r);
            for (var c = 0; c < 4; c++)
            {
                // Corners of a distorted area are diamonds: they move on their own.
                DrawHandle(context, q[c], accent, r.IsQuad);
                DrawHandle(context, Mid(q[c], q[(c + 1) % 4]), accent, false);
            }
        }
    }

    private static void DrawHandle(DrawingContext context, Point p, IBrush accent, bool diamond)
    {
        var s = HandleSize / 2;
        if (diamond)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(p.X, p.Y - s - 1), true);
                c.LineTo(new Point(p.X + s + 1, p.Y));
                c.LineTo(new Point(p.X, p.Y + s + 1));
                c.LineTo(new Point(p.X - s - 1, p.Y));
                c.EndFigure(true);
            }

            context.DrawGeometry(accent, new Pen(Brushes.White, 1.5), g);
        }
        else
        {
            context.DrawRectangle(Brushes.White, new Pen(accent, 1.5), new Rect(p.X - s, p.Y - s, HandleSize, HandleSize));
        }
    }

    private static Point Mid(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    private Geometry Outline(Redaction r)
    {
        var q = r.Quad.Select(p => new SKPoint((float)(ImageRect.X + p.X * ImageRect.Width), (float)(ImageRect.Y + p.Y * ImageRect.Height))).ToArray();
        using var path = Redaction.Outline(q, r.Shape);
        var g = new StreamGeometry();
        using var c = g.Open();
        var points = path.Points;
        c.BeginFigure(new Point(points[0].X, points[0].Y), false);
        foreach (var p in points.Skip(1))
        {
            c.LineTo(new Point(p.X, p.Y));
        }

        c.EndFigure(true);
        return g;
    }

    private static Geometry Polygon(Point[] q)
    {
        var g = new StreamGeometry();
        using var c = g.Open();
        c.BeginFigure(q[0], false);
        c.LineTo(q[1]);
        c.LineTo(q[2]);
        c.LineTo(q[3]);
        c.EndFigure(true);
        return g;
    }

    // ------------------------------------------------------------------------------------------------ hit testing

    private static bool Near(Point a, Point b) => Math.Abs(a.X - b.X) <= HandleSize && Math.Abs(a.Y - b.Y) <= HandleSize;

    /// <summary>Corner (0..3) or edge (4..7) handle of the selected area, −1 = none.</summary>
    private int HandleAt(Point p)
    {
        if (SelectedIndex < 0 || SelectedIndex >= Count)
        {
            return -1;
        }

        var q = ScreenQuad(ItemAt(SelectedIndex));
        for (var c = 0; c < 4; c++)
        {
            if (Near(p, q[c]))
            {
                return c;
            }
        }

        for (var e = 0; e < 4; e++)
        {
            if (Near(p, Mid(q[e], q[(e + 1) % 4])))
            {
                return 4 + e;
            }
        }

        return -1;
    }

    /// <summary>Topmost area under the point (the selected one wins).</summary>
    private int ItemAtPoint(Point p)
    {
        if (SelectedIndex >= 0 && SelectedIndex < Count && Contains(ItemAt(SelectedIndex), p))
        {
            return SelectedIndex;
        }

        for (var i = Count - 1; i >= 0; i--)
        {
            if (Contains(ItemAt(i), p))
            {
                return i;
            }
        }

        return -1;
    }

    private bool Contains(Redaction r, Point p)
    {
        var f = ToFraction(p);
        var q = r.Quad;
        if (!Redaction.SquareToQuad(q).TryInvert(out var toUnit))
        {
            return false;
        }

        var uv = toUnit.MapPoint(f);
        const float slack = 0.04f;
        return uv.X >= -slack && uv.X <= 1 + slack && uv.Y >= -slack && uv.Y <= 1 + slack;
    }

    private static Cursor CursorForCorner(int c) => new(c is 0 or 2 ? StandardCursorType.TopLeftCorner : StandardCursorType.TopRightCorner);

    // ------------------------------------------------------------------------------------------------ input

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Space)
        {
            _space = true;
            Cursor = new Cursor(StandardCursorType.Hand);
            e.Handled = true;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key == Key.Space)
        {
            _space = false;
            Cursor = Cursor.Default;
        }
    }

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

        if (point.Properties.IsMiddleButtonPressed || (_space && point.Properties.IsLeftButtonPressed))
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

        if (point.Properties.IsRightButtonPressed)
        {
            if (ItemAtPoint(p) is var at and >= 0)
            {
                SelectedIndex = at;
                ContextRequested?.Invoke(at);
                e.Handled = true;
            }

            return;
        }

        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        _start = p;
        var handle = HandleAt(p);
        if (handle >= 0)
        {
            _startItem = Items![SelectedIndex];
            if (handle < 4)
            {
                _drag = Drag.Corner;
                _handle = handle;
                // Ctrl turns a rectangle into a free quad; a distorted area always moves single corners.
                _perspective = _startItem.IsQuad || e.KeyModifiers.HasFlag(KeyModifiers.Control);
            }
            else
            {
                _drag = Drag.Edge;
                _handle = handle - 4;
            }
        }
        else if (ItemAtPoint(p) is var hit and >= 0)
        {
            SelectedIndex = hit;
            _drag = Drag.Move;
            _startItem = Items![hit];
        }
        else if (ImageRect.Contains(p))
        {
            SelectedIndex = -1;
            _drag = Drag.Create;
            _startItem = null;
        }
        else
        {
            SelectedIndex = -1;
            return;
        }

        _live = null;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_drag == Drag.None)
        {
            if (_space)
            {
                Cursor = new Cursor(StandardCursorType.Hand);
                return;
            }

            var handle = HandleAt(p);
            Cursor = handle is >= 0 and < 4 ? CursorForCorner(handle)
                : handle >= 4 ? new Cursor(StandardCursorType.SizeAll)
                : ItemAtPoint(p) >= 0 ? new Cursor(StandardCursorType.SizeAll)
                : ImageRect.Contains(p) ? new Cursor(StandardCursorType.Cross)
                : Cursor.Default;
            return;
        }

        if (_drag == Drag.Pan)
        {
            View?.SetView(View.Zoom, _panStartOffset + (p - _start));
            e.Handled = true;
            return;
        }

        var w = ImageRect.Width;
        var h = ImageRect.Height;
        var dx = (float)((p.X - _start.X) / w);
        var dy = (float)((p.Y - _start.Y) / h);
        switch (_drag)
        {
            case Drag.Create:
            {
                var x0 = (_start.X - ImageRect.X) / w;
                var y0 = (_start.Y - ImageRect.Y) / h;
                var x1 = Math.Clamp((p.X - ImageRect.X) / w, 0, 1);
                var y1 = Math.Clamp((p.Y - ImageRect.Y) / h, 0, 1);
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                {
                    var side = Math.Max(Math.Abs(x1 - x0) * w, Math.Abs(y1 - y0) * h);
                    x1 = Math.Clamp(x0 + Math.Sign(x1 - x0 == 0 ? 1 : x1 - x0) * side / w, 0, 1);
                    y1 = Math.Clamp(y0 + Math.Sign(y1 - y0 == 0 ? 1 : y1 - y0) * side / h, 0, 1);
                }

                _live = new Redaction(Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0), Math.Abs(y1 - y0)) { Shape = NewShape };
                break;
            }

            case Drag.Move when _startItem is { } s:
            {
                // Keep the whole area inside the image.
                var b = s.Rect;
                var mx = Math.Clamp(dx, -b.Left, 1 - b.Right);
                var my = Math.Clamp(dy, -b.Top, 1 - b.Bottom);
                _live = s.IsQuad
                    ? s.WithQuad(s.Quad.Select(q => new SKPoint(q.X + mx, q.Y + my)).ToArray())
                    : s with { X = s.X + mx, Y = s.Y + my };
                break;
            }

            case Drag.Corner when _startItem is { } s:
            {
                if (_perspective)
                {
                    var quad = s.Quad;
                    quad[_handle] = new SKPoint(Math.Clamp(quad[_handle].X + dx, 0, 1), Math.Clamp(quad[_handle].Y + dy, 0, 1));
                    _live = s.WithQuad(quad);
                }
                else
                {
                    _live = ResizeRect(s, left: _handle is 0 or 3, right: _handle is 1 or 2, top: _handle is 0 or 1, bottom: _handle is 2 or 3, dx, dy);
                }

                break;
            }

            case Drag.Edge when _startItem is { } s:
            {
                if (s.IsQuad)
                {
                    // Both corners of the edge move together.
                    var quad = s.Quad;
                    var a = _handle;
                    var b = (_handle + 1) % 4;
                    quad[a] = new SKPoint(Math.Clamp(quad[a].X + dx, 0, 1), Math.Clamp(quad[a].Y + dy, 0, 1));
                    quad[b] = new SKPoint(Math.Clamp(quad[b].X + dx, 0, 1), Math.Clamp(quad[b].Y + dy, 0, 1));
                    _live = s.WithQuad(quad);
                }
                else
                {
                    _live = ResizeRect(s, left: _handle == 3, right: _handle == 1, top: _handle == 0, bottom: _handle == 2, dx, dy);
                }

                break;
            }
        }

        if (_drag is Drag.Move or Drag.Corner or Drag.Edge && _live is { } changed && SelectedIndex >= 0)
        {
            Changed?.Invoke(SelectedIndex, changed);
        }

        InvalidateVisual();
        e.Handled = true;
    }

    private Redaction ResizeRect(Redaction s, bool left, bool right, bool top, bool bottom, double dx, double dy)
    {
        double l = s.X, t = s.Y, r = s.X + s.Width, b = s.Y + s.Height;
        var minW = MinPixels / ImageRect.Width;
        var minH = MinPixels / ImageRect.Height;
        if (left) l = Math.Clamp(l + dx, 0, r - minW);
        if (right) r = Math.Clamp(r + dx, l + minW, 1);
        if (top) t = Math.Clamp(t + dy, 0, b - minH);
        if (bottom) b = Math.Clamp(b + dy, t + minH, 1);
        return s with { X = l, Y = t, Width = r - l, Height = b - t };
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == Drag.None)
        {
            return;
        }

        var drag = _drag;
        var live = _live;
        _drag = Drag.None;
        _live = null;
        _startItem = null;
        e.Pointer.Capture(null);
        Cursor = _space ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        if (drag == Drag.Create && live is not null
            && live.Width * ImageRect.Width >= MinPixels && live.Height * ImageRect.Height >= MinPixels)
        {
            Created?.Invoke(live);
        }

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
        _live = null;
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
