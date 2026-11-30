using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using PICTUREit.Core.Editing;

namespace PICTUREit.App.Controls;

/// <summary>
/// Crop frame over the straightened image, Photoshop style: corners/edges resize the frame (keeping the aspect ratio
/// when one is chosen); dragging inside moves the <b>image</b> under the fixed frame; the mouse wheel changes the
/// section around the pointer while the frame keeps its size on screen.
/// The rectangle is in full-size pixels of the oriented image; every change is constrained to the rotated image.
/// </summary>
public sealed class CropOverlay : Control
{
    public static readonly StyledProperty<Rect> ImageRectProperty =
        AvaloniaProperty.Register<CropOverlay, Rect>(nameof(ImageRect));

    public static readonly StyledProperty<Size> ImageSizeProperty =
        AvaloniaProperty.Register<CropOverlay, Size>(nameof(ImageSize));

    public static readonly StyledProperty<double> AngleProperty =
        AvaloniaProperty.Register<CropOverlay, double>(nameof(Angle));

    public static readonly StyledProperty<CropRect> CropProperty =
        AvaloniaProperty.Register<CropOverlay, CropRect>(nameof(Crop), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<double> AspectProperty =
        AvaloniaProperty.Register<CropOverlay, double>(nameof(Aspect));

    public static readonly StyledProperty<bool> ShowGridProperty =
        AvaloniaProperty.Register<CropOverlay, bool>(nameof(ShowGrid), true);

    public static readonly StyledProperty<IBrush?> AccentProperty =
        AvaloniaProperty.Register<CropOverlay, IBrush?>(nameof(Accent));

    private const double HandleHit = 14;
    private const double MinSize = 8;

    [Flags]
    private enum Edge
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8,
        Move = 16
    }

    private Edge _drag;
    private Point _dragStart;
    private Vector _viewStartOffset;
    private CropRect _dragStartCrop;
    private bool _dragging;

    static CropOverlay()
    {
        AffectsRender<CropOverlay>(ImageRectProperty, CropProperty, ShowGridProperty, AngleProperty, AccentProperty);
    }

    public CropOverlay()
    {
        ClipToBounds = true;
        Focusable = true; // arrow keys
    }

    /// <summary>The crop frame in control coordinates.</summary>
    public Rect Frame => ToScreen(Crop);

    public Rect ImageRect
    {
        get => GetValue(ImageRectProperty);
        set => SetValue(ImageRectProperty, value);
    }

    public Size ImageSize
    {
        get => GetValue(ImageSizeProperty);
        set => SetValue(ImageSizeProperty, value);
    }

    public double Angle
    {
        get => GetValue(AngleProperty);
        set => SetValue(AngleProperty, value);
    }

    public CropRect Crop
    {
        get => GetValue(CropProperty);
        set => SetValue(CropProperty, value);
    }

    /// <summary>Width/height, 0 = free.</summary>
    public double Aspect
    {
        get => GetValue(AspectProperty);
        set => SetValue(AspectProperty, value);
    }

    public bool ShowGrid
    {
        get => GetValue(ShowGridProperty);
        set => SetValue(ShowGridProperty, value);
    }

    public IBrush? Accent
    {
        get => GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    /// <summary>The canvas that shows the image; moved/zoomed so the frame stays fixed on screen.</summary>
    public ImageCanvas? View { get; set; }

    private double ScaleX => ImageSize.Width > 0 ? ImageRect.Width / ImageSize.Width : 1;
    private double ScaleY => ImageSize.Height > 0 ? ImageRect.Height / ImageSize.Height : 1;

    private Rect ToScreen(CropRect c) => new(
        ImageRect.X + c.X * ScaleX, ImageRect.Y + c.Y * ScaleY, c.Width * ScaleX, c.Height * ScaleY);

    public override void Render(DrawingContext context)
    {
        if (ImageSize.Width <= 0 || ImageRect.Width <= 0)
        {
            return;
        }

        var frame = ToScreen(Crop);
        var shade = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        var bounds = new Rect(Bounds.Size);
        // Transparent fill: the inside of the frame must be hit-testable (dragging the image, wheel).
        context.FillRectangle(Brushes.Transparent, bounds);
        // Darken everything outside the crop (one even-odd geometry: no seams between strips).
        var outside = new StreamGeometry();
        using (var g = outside.Open())
        {
            g.SetFillRule(FillRule.EvenOdd);
            void Box(Rect r)
            {
                g.BeginFigure(r.TopLeft, true);
                g.LineTo(r.TopRight);
                g.LineTo(r.BottomRight);
                g.LineTo(r.BottomLeft);
                g.EndFigure(true);
            }

            Box(bounds);
            Box(frame.Intersect(bounds));
        }

        context.DrawGeometry(shade, null, outside);

        var white = new Pen(Brushes.White, 1);
        var thin = new Pen(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 1);
        if (ShowGrid || _dragging)
        {
            var lines = Math.Abs(Angle) > 0.001 && _dragging ? 6 : 3;
            for (var i = 1; i < lines; i++)
            {
                var x = frame.X + frame.Width * i / lines;
                var y = frame.Y + frame.Height * i / lines;
                context.DrawLine(thin, new Point(x, frame.Y), new Point(x, frame.Bottom));
                context.DrawLine(thin, new Point(frame.X, y), new Point(frame.Right, y));
            }
        }

        context.DrawRectangle(null, white, frame);

        // L-shaped corner handles and edge ticks.
        var handle = new Pen(Accent ?? Brushes.White, 4, lineCap: PenLineCap.Square);
        var len = Math.Min(18, Math.Min(frame.Width, frame.Height) / 3);
        void Corner(Point p, double dx, double dy)
        {
            context.DrawLine(handle, p, p + new Vector(dx * len, 0));
            context.DrawLine(handle, p, p + new Vector(0, dy * len));
        }

        Corner(frame.TopLeft, 1, 1);
        Corner(frame.TopRight, -1, 1);
        Corner(frame.BottomLeft, 1, -1);
        Corner(frame.BottomRight, -1, -1);
        var tick = Math.Min(14, frame.Width / 4);
        context.DrawLine(handle, new Point(frame.Center.X - tick, frame.Y), new Point(frame.Center.X + tick, frame.Y));
        context.DrawLine(handle, new Point(frame.Center.X - tick, frame.Bottom), new Point(frame.Center.X + tick, frame.Bottom));
        tick = Math.Min(14, frame.Height / 4);
        context.DrawLine(handle, new Point(frame.X, frame.Center.Y - tick), new Point(frame.X, frame.Center.Y + tick));
        context.DrawLine(handle, new Point(frame.Right, frame.Center.Y - tick), new Point(frame.Right, frame.Center.Y + tick));
    }

    private Edge HitTest(Point p)
    {
        var frame = ToScreen(Crop);
        var edge = Edge.None;
        var inY = p.Y >= frame.Y - HandleHit && p.Y <= frame.Bottom + HandleHit;
        var inX = p.X >= frame.X - HandleHit && p.X <= frame.Right + HandleHit;
        if (inY && Math.Abs(p.X - frame.X) <= HandleHit)
        {
            edge |= Edge.Left;
        }
        else if (inY && Math.Abs(p.X - frame.Right) <= HandleHit)
        {
            edge |= Edge.Right;
        }

        if (inX && Math.Abs(p.Y - frame.Y) <= HandleHit)
        {
            edge |= Edge.Top;
        }
        else if (inX && Math.Abs(p.Y - frame.Bottom) <= HandleHit)
        {
            edge |= Edge.Bottom;
        }

        if (edge == Edge.None && frame.Contains(p))
        {
            edge = Edge.Move;
        }

        return edge;
    }

    private static Cursor CursorFor(Edge edge) => edge switch
    {
        Edge.Left | Edge.Top or Edge.Right | Edge.Bottom => new Cursor(StandardCursorType.TopLeftCorner),
        Edge.Right | Edge.Top or Edge.Left | Edge.Bottom => new Cursor(StandardCursorType.TopRightCorner),
        Edge.Left or Edge.Right => new Cursor(StandardCursorType.SizeWestEast),
        Edge.Top or Edge.Bottom => new Cursor(StandardCursorType.SizeNorthSouth),
        Edge.Move => new Cursor(StandardCursorType.Hand),
        _ => Cursor.Default
    };

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        _drag = HitTest(p);
        if (_drag == Edge.None)
        {
            return;
        }

        Focus();
        _dragStart = p;
        _dragStartCrop = Crop;
        _viewStartOffset = View?.Offset ?? default;
        _dragging = true;
        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (!_dragging)
        {
            Cursor = CursorFor(HitTest(p));
            return;
        }

        var dx = (p.X - _dragStart.X) / ScaleX;
        var dy = (p.Y - _dragStart.Y) / ScaleY;
        var s = _dragStartCrop;
        CropRect proposed;
        if (_drag == Edge.Move)
        {
            if (View is { } view)
            {
                // The image follows the pointer, the frame stays: the crop moves the opposite way.
                var moved = CropMath.Constrain(ImageSize.Width, ImageSize.Height, Angle, Crop, s with { X = s.X - dx, Y = s.Y - dy });
                var shift = new Vector(-(moved.X - s.X) * ScaleX, -(moved.Y - s.Y) * ScaleY);
                Crop = moved;
                view.SetView(view.Zoom, _viewStartOffset + shift);
                e.Handled = true;
                return;
            }

            proposed = s with { X = s.X + dx, Y = s.Y + dy };
        }
        else
        {
            double left = s.X, top = s.Y, right = s.Right, bottom = s.Bottom;
            if (_drag.HasFlag(Edge.Left)) left = Math.Min(right - MinSize, left + dx);
            if (_drag.HasFlag(Edge.Right)) right = Math.Max(left + MinSize, right + dx);
            if (_drag.HasFlag(Edge.Top)) top = Math.Min(bottom - MinSize, top + dy);
            if (_drag.HasFlag(Edge.Bottom)) bottom = Math.Max(top + MinSize, bottom + dy);
            proposed = new CropRect(left, top, right - left, bottom - top);
            if (Aspect > 0)
            {
                proposed = KeepAspect(proposed, s);
            }
        }

        var w = ImageSize.Width;
        var h = ImageSize.Height;
        Crop = CropMath.Constrain(w, h, Angle, Crop, proposed);
        e.Handled = true;
    }

    /// <summary>Adjusts the dragged side(s) so the rectangle keeps the aspect ratio; the opposite side stays put.</summary>
    private CropRect KeepAspect(CropRect r, CropRect start)
    {
        var aspect = Aspect;
        var horizontal = _drag.HasFlag(Edge.Left) || _drag.HasFlag(Edge.Right);
        var vertical = _drag.HasFlag(Edge.Top) || _drag.HasFlag(Edge.Bottom);
        double w = r.Width, h = r.Height;
        if (horizontal && vertical)
        {
            if (w / h > aspect) h = w / aspect; else w = h * aspect;
        }
        else if (horizontal)
        {
            h = w / aspect;
        }
        else
        {
            w = h * aspect;
        }

        var x = _drag.HasFlag(Edge.Left) ? start.Right - w : horizontal ? start.X : start.CenterX - w / 2;
        var y = _drag.HasFlag(Edge.Top) ? start.Bottom - h : vertical ? start.Y : start.CenterY - h / 2;
        return new CropRect(x, y, w, h);
    }

    /// <summary>Arrow keys: moves the image under the frame by whole image pixels.</summary>
    public void Nudge(double dx, double dy)
    {
        if (ImageSize.Width <= 0 || ImageRect.Width <= 0)
        {
            return;
        }

        var s = Crop;
        var moved = CropMath.Constrain(ImageSize.Width, ImageSize.Height, Angle, s, s with { X = s.X - dx, Y = s.Y - dy });
        if (View is { } view)
        {
            view.SetView(view.Zoom, view.Offset + new Vector(-(moved.X - s.X) * ScaleX, -(moved.Y - s.Y) * ScaleY));
        }

        Crop = moved;
        CropCommitted?.Invoke(Crop);
    }

    /// <summary>Wheel: zooms the image around the pointer; the frame keeps its place and size, so the crop section changes.</summary>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (View is not { } view || ImageSize.Width <= 0 || ImageRect.Width <= 0 || _dragging)
        {
            return;
        }

        var frame = ToScreen(Crop);
        var factor = Math.Pow(1.15, e.Delta.Y);
        var c = Crop;
        // Image point under the pointer (inside the frame), in crop pixels.
        var p = e.GetPosition(this);
        var px = Math.Clamp(p.X, frame.X, frame.Right);
        var py = Math.Clamp(p.Y, frame.Y, frame.Bottom);
        var ax = c.X + (px - frame.X) / ScaleX;
        var ay = c.Y + (py - frame.Y) / ScaleY;
        var w = Math.Max(MinSize, c.Width / factor);
        var h = Math.Max(MinSize, c.Height / factor);
        if (Aspect > 0)
        {
            h = w / Aspect;
        }

        var proposed = new CropRect(ax - (ax - c.X) * w / c.Width, ay - (ay - c.Y) * h / c.Height, w, h);
        var next = CropMath.Constrain(ImageSize.Width, ImageSize.Height, Angle, c, proposed);
        if (next.Width <= 0 || next.Height <= 0)
        {
            return;
        }

        // New view: the crop fills the same screen frame.
        var ratio = frame.Width / next.Width / ScaleX;
        var zoom = view.Zoom * ratio;
        var size = view.ImageSizeAt(zoom);
        var sx = size.Width / ImageSize.Width;
        var sy = size.Height / ImageSize.Height;
        var left = frame.X - next.X * sx;
        var top = frame.Y - next.Y * sy;
        var offset = new Vector(left - (view.Bounds.Width - size.Width) / 2, top - (view.Bounds.Height - size.Height) / 2);
        Crop = next;
        view.SetView(zoom, offset);
        CropCommitted?.Invoke(Crop);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        _drag = Edge.None;
        e.Pointer.Capture(null);
        CropCommitted?.Invoke(Crop);
        InvalidateVisual();
    }

    /// <summary>End of a drag (one undo step).</summary>
    public event Action<CropRect>? CropCommitted;
}
