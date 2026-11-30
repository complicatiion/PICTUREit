using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using PICTUREit.Core.Editing;

namespace PICTUREit.App.Controls;

/// <summary>
/// Focus area of the iris, tilt-shift, focus plane and spin blur, drawn over the preview (like Photoshop's blur gallery):
/// <list type="bullet">
/// <item>centre handle – drag to move the focus (a click elsewhere moves it there)</item>
/// <item>outer line – drag to resize (blur is complete outside)</item>
/// <item>inner dashed line – drag for the transition (sharp inside)</item>
/// <item>round knob (tilt-shift) – drag to rotate the band</item>
/// </list>
/// Values use the same units as <see cref="Effects"/>, so the drawn lines match the rendered blur exactly.
/// </summary>
public sealed class FocusOverlay : Control
{
    public static readonly StyledProperty<IBrush?> AccentProperty =
        AvaloniaProperty.Register<FocusOverlay, IBrush?>(nameof(Accent));

    private enum Part
    {
        None,
        Center,
        Outer,
        Inner,
        Rotate,
        Aspect
    }

    private const double HandleRadius = 7;
    private const double GrabDistance = 8;
    private const double KnobDistance = 70;

    private Part _drag;
    private Point _dragStart;
    private Effects _start = Effects.None;
    private bool _moved;

    static FocusOverlay()
    {
        AffectsRender<FocusOverlay>(AccentProperty);
    }

    public FocusOverlay()
    {
        ClipToBounds = true;
    }

    public IBrush? Accent
    {
        get => GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    /// <summary>Where the preview image is drawn (control coordinates).</summary>
    public Rect ImageRect { get; private set; }

    /// <summary>Current focus values (mode, centre, size, softness, angle).</summary>
    public Effects Values { get; private set; } = Effects.None;

    /// <summary>Further focus areas (drawn dimmed); a click on one of their centres raises <see cref="ExtraSelected"/>.</summary>
    public IReadOnlyList<FocusSpot> Extras { get; private set; } = [];

    /// <summary>Only the centre handle (aberration/vignette centred on a point without a focus blur).</summary>
    public bool PointOnly { get; set; }

    /// <summary>False: only the drawn handles take clicks (a second overlay on top of another one).</summary>
    public bool ClickAnywhere { get; set; } = true;

    /// <summary>Angles over the whole circle (placed looks, focus plane) instead of folding to −90 … 90.</summary>
    public bool FullTurn { get; set; }

    public event Action<int>? ExtraSelected;

    /// <summary>Raised while dragging: x, y, size, feather, angle, aspect.</summary>
    public event Action<double, double, double, double, double, double>? FocusChanged;

    private void Raise(Effects v) => FocusChanged?.Invoke(v.FocusX, v.FocusY, v.FocusSize, v.FocusFeather, v.FocusAngle, v.FocusAspect);

    public void Update(Rect imageRect, Effects values)
    {
        if (_drag != Part.None)
        {
            ImageRect = imageRect;
            return; // the drag owns the values until the button is released
        }

        var extras = values.MoreFoci.IsDefaultOrEmpty ? (IReadOnlyList<FocusSpot>)[] : values.MoreFoci;
        if (imageRect == ImageRect && values == Values && extras.SequenceEqual(Extras))
        {
            return;
        }

        ImageRect = imageRect;
        Values = values;
        Extras = extras;
        InvalidateVisual();
    }

    private Point SpotCenter(FocusSpot f) => new(ImageRect.X + f.X * ImageRect.Width, ImageRect.Y + f.Y * ImageRect.Height);

    private double Unit => Math.Max(ImageRect.Width, ImageRect.Height) / 2;

    private Point Center => new(ImageRect.X + Values.FocusX * ImageRect.Width, ImageRect.Y + Values.FocusY * ImageRect.Height);

    private double Outer => Math.Max(1, Values.FocusSize * Unit);

    private double Inner => Outer * (1 - 0.9 * Math.Clamp(Values.FocusFeather, 0, 1));

    private Vector Direction
    {
        get
        {
            var a = Values.FocusAngle * Math.PI / 180;
            return new Vector(Math.Cos(a), Math.Sin(a));
        }
    }

    private Vector Normal => new(-Direction.Y, Direction.X);

    /// <summary>Focus plane: towards the blurred side (up for angle 0).</summary>
    private Vector Up => new(Direction.Y, -Direction.X);

    private double Aspect => Math.Clamp(Values.FocusAspect, 0.2, 1);

    private bool Rotates => Values.BlurMode is BlurMode.TiltShift or BlurMode.FocusPlane or BlurMode.Spin or BlurMode.Motion;

    private Point Knob => Values.BlurMode == BlurMode.Spin ? Center + Direction * (Outer + 26) : Center + Direction * KnobDistance;

    /// <summary>Spin: end of the short axis (drag = height of the ellipse).</summary>
    private Point AspectHandle => Center + Normal * Outer * Aspect;

    /// <summary>Distance from the centre as the blur mask measures it (radial, across the band, along the plane, in ellipse space).</summary>
    private double Distance(Point p)
    {
        var d = p - Center;
        switch (Values.BlurMode)
        {
            case BlurMode.TiltShift or BlurMode.Motion:
                return Math.Abs(d.X * Normal.X + d.Y * Normal.Y);
            case BlurMode.FocusPlane:
                return d.X * Up.X + d.Y * Up.Y;
            case BlurMode.Spin:
                var u = d.X * Direction.X + d.Y * Direction.Y;
                var v = (d.X * Normal.X + d.Y * Normal.Y) / Aspect;
                return Math.Sqrt(u * u + v * v);
            default:
                return Math.Sqrt(d.X * d.X + d.Y * d.Y);
        }
    }

    public override void Render(DrawingContext context)
    {
        // Transparent fill: the whole area takes clicks (move the focus by clicking).
        if (ClickAnywhere)
        {
            context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        }

        if (ImageRect.Width <= 0 || Values.BlurMode == BlurMode.Field)
        {
            return;
        }

        var shadow = new Pen(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), 3);
        var line = new Pen(Brushes.White, 1.5);
        var dashed = new Pen(Brushes.White, 1.2, new DashStyle([4, 4], 0));
        var accent = Accent ?? Brushes.DodgerBlue;
        var c = Center;

        using (context.PushClip(ImageRect))
        {
            // Further focus areas: dimmed outline and centre (click = edit that one).
            var dim = new Pen(new SolidColorBrush(Colors.White, 0.55), 1.2, new DashStyle([3, 3], 0));
            foreach (var f in Extras)
            {
                var ec = SpotCenter(f);
                var r = Math.Max(1, f.Size * Unit);
                if (Values.BlurMode is BlurMode.Iris or BlurMode.Zoom)
                {
                    context.DrawEllipse(null, dim, ec, r, r);
                }
                else if (Values.BlurMode == BlurMode.Spin)
                {
                    using (context.PushTransform(Matrix.CreateTranslation(-ec.X, -ec.Y) * Matrix.CreateRotation(f.Angle * Math.PI / 180) * Matrix.CreateTranslation(ec.X, ec.Y)))
                    {
                        context.DrawEllipse(null, dim, ec, r, r * Math.Clamp(f.Aspect, 0.2, 1));
                    }
                }

                context.DrawEllipse(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), new Pen(Brushes.White, 1.5), ec, HandleRadius, HandleRadius);
            }

            switch (PointOnly ? BlurMode.Field : Values.BlurMode)
            {
                case BlurMode.Iris or BlurMode.Zoom:
                    context.DrawEllipse(null, shadow, c, Outer, Outer);
                    context.DrawEllipse(null, line, c, Outer, Outer);
                    context.DrawEllipse(null, dashed, c, Inner, Inner);
                    foreach (var v in new[] { new Vector(1, 0), new Vector(-1, 0), new Vector(0, 1), new Vector(0, -1) })
                    {
                        DrawDot(context, c + v * Inner, 3.5, Brushes.White);
                        DrawDot(context, c + v * Outer, 4.5, accent);
                    }

                    break;
                case BlurMode.TiltShift or BlurMode.Motion:
                {
                    var length = Math.Sqrt(Bounds.Width * Bounds.Width + Bounds.Height * Bounds.Height);
                    var dir = Direction * length;
                    foreach (var sign in new[] { -1, 1 })
                    {
                        var o = c + Normal * Outer * sign;
                        var i = c + Normal * Inner * sign;
                        context.DrawLine(shadow, o - dir, o + dir);
                        context.DrawLine(line, o - dir, o + dir);
                        context.DrawLine(dashed, i - dir, i + dir);
                    }

                    context.DrawLine(new Pen(Brushes.White, 1), c, Knob);
                    DrawDot(context, Knob, 6, Brushes.White, accent);
                    break;
                }
                case BlurMode.FocusPlane:
                {
                    // Dashed line: sharp up to here. Solid line: full blur from here on (towards "up").
                    var length = Math.Sqrt(Bounds.Width * Bounds.Width + Bounds.Height * Bounds.Height);
                    var dir = Direction * length;
                    var o = c + Up * Outer;
                    context.DrawLine(shadow, c - dir, c + dir);
                    context.DrawLine(dashed, c - dir, c + dir);
                    context.DrawLine(shadow, o - dir, o + dir);
                    context.DrawLine(line, o - dir, o + dir);
                    context.DrawLine(new Pen(new SolidColorBrush(Colors.White, 0.6), 1, new DashStyle([2, 3], 0)), c, o);
                    DrawDot(context, o, 4.5, accent);
                    context.DrawLine(new Pen(Brushes.White, 1), c, Knob);
                    DrawDot(context, Knob, 6, Brushes.White, accent);
                    break;
                }
                case BlurMode.Spin:
                {
                    using (context.PushTransform(Matrix.CreateTranslation(-c.X, -c.Y) * Matrix.CreateRotation(Values.FocusAngle * Math.PI / 180) * Matrix.CreateTranslation(c.X, c.Y)))
                    {
                        context.DrawEllipse(null, shadow, c, Outer, Outer * Aspect);
                        context.DrawEllipse(null, line, c, Outer, Outer * Aspect);
                        context.DrawEllipse(null, dashed, c, Inner, Inner * Aspect);
                    }

                    DrawDot(context, c + Direction * Outer, 4.5, accent);
                    DrawDot(context, c - Direction * Outer, 4.5, accent);
                    DrawDot(context, AspectHandle, 4.5, Brushes.White, accent);
                    context.DrawLine(new Pen(Brushes.White, 1), c + Direction * Outer, Knob);
                    DrawDot(context, Knob, 6, Brushes.White, accent);
                    break;
                }
            }
        }

        // Centre handle
        context.DrawEllipse(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), new Pen(Brushes.White, 2), c, HandleRadius + 3, HandleRadius + 3);
        context.DrawEllipse(accent, null, c, HandleRadius - 2, HandleRadius - 2);
    }

    private static void DrawDot(DrawingContext context, Point p, double radius, IBrush fill, IBrush? ring = null)
    {
        context.DrawEllipse(fill, new Pen(ring ?? new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), ring is null ? 1 : 2), p, radius, radius);
    }

    private Part HitTest(Point p)
    {
        if (Values.BlurMode == BlurMode.Field || ImageRect.Width <= 0)
        {
            return Part.None;
        }

        if (Dist(p, Center) <= HandleRadius + 6)
        {
            return Part.Center;
        }

        if (PointOnly)
        {
            return Part.None;
        }

        if (Rotates && Dist(p, Knob) <= 10)
        {
            return Part.Rotate;
        }

        if (Values.BlurMode == BlurMode.Spin && Dist(p, AspectHandle) <= 9)
        {
            return Part.Aspect;
        }

        var d = Distance(p);
        if (Values.BlurMode == BlurMode.FocusPlane)
        {
            return Math.Abs(d - Outer) <= GrabDistance ? Part.Outer : Part.None;
        }

        if (Math.Abs(d - Outer) <= GrabDistance)
        {
            return Part.Outer;
        }

        return Math.Abs(d - Inner) <= GrabDistance ? Part.Inner : Part.None;
    }

    private static double Dist(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_drag == Part.None)
        {
            Cursor = HitTest(p) switch
            {
                Part.Center => new Cursor(StandardCursorType.SizeAll),
                Part.Rotate => new Cursor(StandardCursorType.Hand),
                Part.Outer or Part.Inner or Part.Aspect => new Cursor(StandardCursorType.Cross),
                _ => Cursor.Default
            };
            return;
        }

        _moved = true;
        var s = _start;
        var next = s;
        switch (_drag)
        {
            case Part.Center:
                var delta = p - _dragStart;
                next = s with
                {
                    FocusX = Math.Clamp(s.FocusX + delta.X / ImageRect.Width, 0, 1),
                    FocusY = Math.Clamp(s.FocusY + delta.Y / ImageRect.Height, 0, 1)
                };
                break;
            case Part.Outer:
                next = s with { FocusSize = Math.Clamp(Distance(p) / Unit, 0.03, 1.5) };
                break;
            case Part.Aspect:
            {
                var d = p - Center;
                var across = Math.Abs(d.X * Normal.X + d.Y * Normal.Y);
                next = s with { FocusAspect = Math.Clamp(across / Outer, 0.2, 1) };
                break;
            }
            case Part.Inner:
                var inner = Math.Clamp(Distance(p), 0, Outer);
                next = s with { FocusFeather = Math.Clamp((1 - inner / Outer) / 0.9, 0, 1) };
                break;
            case Part.Rotate:
                var v = p - Center;
                var angle = Math.Atan2(v.Y, v.X) * 180 / Math.PI;

                if (FullTurn || Values.BlurMode == BlurMode.FocusPlane)
                {
                    // The plane: the knob points along the sharp line, "up" (blurred side) is to its left.
                }
                else if (angle > 90)
                {
                    angle -= 180;
                }
                else if (angle < -90)
                {
                    angle += 180;
                }

                next = s with { FocusAngle = Math.Round(angle) };
                break;
        }

        Values = next;
        InvalidateVisual();
        Raise(next);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Values.BlurMode == BlurMode.Field || ImageRect.Width <= 0)
        {
            return;
        }

        var p = e.GetPosition(this);
        var part = HitTest(p);
        if (part == Part.None)
        {
            for (var i = 0; i < Extras.Count; i++)
            {
                if (Dist(p, SpotCenter(Extras[i])) <= HandleRadius + 6)
                {
                    ExtraSelected?.Invoke(i);
                    e.Handled = true;
                    return;
                }
            }

            if (!ImageRect.Contains(p))
            {
                return;
            }

            // Click elsewhere: the focus jumps there and can be dragged on.
            Values = Values with { FocusX = (p.X - ImageRect.X) / ImageRect.Width, FocusY = (p.Y - ImageRect.Y) / ImageRect.Height };
            Raise(Values);
            InvalidateVisual();
            part = Part.Center;
        }

        _drag = part;
        _dragStart = p;
        _start = Values;
        _moved = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == Part.None)
        {
            return;
        }

        _drag = Part.None;
        e.Pointer.Capture(null);
        _ = _moved;
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = Part.None;
    }
}
