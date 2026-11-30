using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PICTUREit.App.Behaviors;

/// <summary>
/// Browser-style auto scroll: a middle click in a scrolling list sets an anchor, the distance of the mouse from it sets the
/// speed; a click or Esc ends it. Held and dragged, it scrolls until the button is released.
/// </summary>
public static class MiddleClickScroll
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("IsEnabled", typeof(MiddleClickScroll));

    private const double DeadZone = 8;      // px around the anchor without movement
    private const double Speed = 0.12;      // px per tick per px of distance

    private static ScrollViewer? _active;
    private static Point _anchor;
    private static Point _pointer;
    private static bool _moved;
    private static DateTime _pressed;
    private static DispatcherTimer? _timer;
    private static Control? _marker;

    static MiddleClickScroll()
    {
        IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>((viewer, e) =>
        {
            viewer.RemoveHandler(InputElement.PointerPressedEvent, OnPressed);
            if (e.NewValue is true)
            {
                viewer.AddHandler(InputElement.PointerPressedEvent, OnPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            }
        });
    }

    public static bool GetIsEnabled(ScrollViewer viewer) => viewer.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(ScrollViewer viewer, bool value) => viewer.SetValue(IsEnabledProperty, value);

    /// <summary>True while auto scroll runs (tests).</summary>
    public static bool IsActive => _active is not null;

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ScrollViewer viewer)
        {
            return;
        }

        var kind = e.GetCurrentPoint(viewer).Properties.PointerUpdateKind;
        if (_active is not null)
        {
            // Any click ends a running auto scroll.
            Stop();
            e.Handled = true;
            return;
        }

        if (kind != PointerUpdateKind.MiddleButtonPressed || viewer.Extent.Height <= viewer.Viewport.Height + 1)
        {
            return;
        }

        Start(viewer, e.GetPosition(viewer));
        e.Handled = true;
    }

    /// <summary>Starts auto scroll at this point of the viewer (also used by tests).</summary>
    public static void Start(ScrollViewer viewer, Point anchor)
    {
        Stop();
        _active = viewer;
        _anchor = _pointer = anchor;
        _moved = false;
        _pressed = DateTime.UtcNow;
        viewer.PointerMoved += OnMoved;
        viewer.PointerReleased += OnReleased;
        viewer.KeyDown += OnKey;
        viewer.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
        ShowMarker(viewer, anchor);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        _timer.Start();
    }

    /// <summary>Moves the virtual pointer (tests) – the real pointer arrives through PointerMoved.</summary>
    public static void MoveTo(Point point)
    {
        _pointer = point;
        _moved |= Math.Abs(point.Y - _anchor.Y) > DeadZone;
    }

    public static void Stop()
    {
        _timer?.Stop();
        _timer = null;
        if (_active is { } viewer)
        {
            viewer.PointerMoved -= OnMoved;
            viewer.PointerReleased -= OnReleased;
            viewer.KeyDown -= OnKey;
            viewer.Cursor = null;
        }

        if (_marker?.Parent is Panel panel)
        {
            panel.Children.Remove(_marker);
        }
        else if (_marker is not null && _active?.GetVisualRoot() is TopLevel top && AdornerLayer.GetAdornerLayer(top) is { } layer)
        {
            layer.Children.Remove(_marker);
        }

        _marker = null;
        _active = null;
    }

    /// <summary>One frame: scroll by the distance from the anchor (outside the dead zone).</summary>
    public static void Tick()
    {
        if (_active is not { } viewer)
        {
            return;
        }

        var dy = _pointer.Y - _anchor.Y;
        if (Math.Abs(dy) <= DeadZone)
        {
            return;
        }

        var step = (dy - Math.Sign(dy) * DeadZone) * Speed;
        var max = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
        viewer.Offset = new Vector(viewer.Offset.X, Math.Clamp(viewer.Offset.Y + step, 0, max));
    }

    private static void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_active is { } viewer)
        {
            MoveTo(e.GetPosition(viewer));
        }
    }

    private static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Held and dragged (or held a while): releasing the wheel ends it; a short click keeps scrolling until the next click.
        if (e.InitialPressMouseButton == MouseButton.Middle && (_moved || (DateTime.UtcNow - _pressed).TotalMilliseconds > 400))
        {
            Stop();
        }
    }

    private static void OnKey(object? sender, KeyEventArgs e)
    {
        Stop();
        e.Handled = e.Key == Key.Escape;
    }

    private static void ShowMarker(ScrollViewer viewer, Point anchor)
    {
        // Round anchor symbol with arrows up and down, drawn on the adorner layer.
        if (viewer.GetVisualRoot() is not TopLevel top || AdornerLayer.GetAdornerLayer(viewer) is not { } layer)
        {
            return;
        }

        var stroke = Brushes.White;
        var marker = new Panel
        {
            Width = 28,
            Height = 28,
            IsHitTestVisible = false,
            Children =
            {
                new Ellipse { Width = 28, Height = 28, Fill = new SolidColorBrush(Color.FromArgb(200, 30, 30, 34)), Stroke = stroke, StrokeThickness = 1 },
                new Path { Data = Geometry.Parse("M14,5 L18,10 L10,10 Z M14,23 L18,18 L10,18 Z M12.5,12.5 h3 v3 h-3 Z"), Fill = stroke }
            }
        };
        var at = viewer.TranslatePoint(anchor, top) ?? anchor;
        marker.RenderTransform = new TranslateTransform(at.X - 14, at.Y - 14);
        marker.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        marker.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        AdornerLayer.SetIsClipEnabled(marker, false);
        layer.Children.Add(marker);
        _marker = marker;
    }
}
