using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PICTUREit.App.ViewModels;
using PICTUREit.Core.Collage;

namespace PICTUREit.App.Controls;

/// <summary>
/// Canvas of the collage maker: shows the preview and edits it with the mouse.
/// <list type="bullet">
/// <item>Click selects a slot or a text; drag inside a slot moves the picture, the wheel zooms it.</item>
/// <item>Shift + drag onto another slot swaps the two pictures.</item>
/// <item>Free layout: drag moves the slot, the corner handle resizes it, the round knob turns it.</item>
/// <item>Texts are dragged to their place. Files dropped on a slot replace its picture.</item>
/// </list>
/// </summary>
public sealed class CollageCanvas : Control
{
    private enum Drag
    {
        None,
        Pan,
        Swap,
        Move,
        Resize,
        Rotate,
        Text,
        TextResize,
        TextRotate
    }

    private const double KnobDistance = 26;

    private CollageViewModel? _vm;
    private Drag _drag;
    private Point _start;
    private Point _last;
    private CollageCell? _startCell;
    private CollageText? _startText;
    private int _index = -1;
    private int _swapTarget = -1;

    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<CollageCanvas, IBrush?>(nameof(Accent));

    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    /// <summary>Right-click on a slot.</summary>
    public event Action<int>? CellMenuRequested;

    /// <summary>Right-click on a text.</summary>
    public event Action<int>? TextMenuRequested;

    public CollageCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    public CollageViewModel? ViewModel
    {
        get => _vm;
        set
        {
            if (_vm is not null)
            {
                _vm.PreviewChanged -= InvalidateVisual;
            }

            _vm = value;
            if (_vm is not null)
            {
                _vm.PreviewChanged += InvalidateVisual;
            }

            InvalidateVisual();
        }
    }

    private CollageDocument? Doc => _vm?.Doc;

    /// <summary>Where the collage is drawn (control coordinates), fitted with a margin.</summary>
    private Rect Target
    {
        get
        {
            if (Doc is not { } doc)
            {
                return default;
            }

            var area = new Rect(Bounds.Size).Deflate(28);
            var k = Math.Min(area.Width / doc.Width, area.Height / doc.Height);
            var w = doc.Width * k;
            var h = doc.Height * k;
            return new Rect(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }
    }

    private double Scale => Doc is { } d && d.Width > 0 ? Target.Width / d.Width : 1;

    private Point ToDoc(Point p) => new((p.X - Target.X) / Scale, (p.Y - Target.Y) / Scale);

    private Point ToView(double x, double y) => new(Target.X + x * Scale, Target.Y + y * Scale);

    private Rect CellView(CollageCell cell)
    {
        var r = CollageRenderer.CellRect(Doc!, cell, Doc!.Width, Doc.Height);
        return new Rect(ToView(r.Left, r.Top), ToView(r.Right, r.Bottom));
    }

    /// <summary>The point in the slot's own (unrotated) frame.</summary>
    private Point Unrotate(CollageCell cell, Point p)
    {
        if (Doc is not { Freeform: true } || Math.Abs(cell.Rotation) < 0.01)
        {
            return p;
        }

        var c = CellView(cell).Center;
        var a = -cell.Rotation * Math.PI / 180;
        var d = p - c;
        return c + new Vector(d.X * Math.Cos(a) - d.Y * Math.Sin(a), d.X * Math.Sin(a) + d.Y * Math.Cos(a));
    }

    private Point Rotate(CollageCell cell, Point p)
    {
        if (Doc is not { Freeform: true } || Math.Abs(cell.Rotation) < 0.01)
        {
            return p;
        }

        var c = CellView(cell).Center;
        var a = cell.Rotation * Math.PI / 180;
        var d = p - c;
        return c + new Vector(d.X * Math.Cos(a) - d.Y * Math.Sin(a), d.X * Math.Sin(a) + d.Y * Math.Cos(a));
    }

    private int CellAt(Point p)
    {
        if (Doc is not { } doc)
        {
            return -1;
        }

        for (var i = doc.Cells.Length - 1; i >= 0; i--)
        {
            if (CellView(doc.Cells[i]).Contains(Unrotate(doc.Cells[i], p)))
            {
                return i;
            }
        }

        return -1;
    }

    private int TextAt(Point p)
    {
        if (Doc is not { } doc)
        {
            return -1;
        }

        for (var i = doc.Texts.Length - 1; i >= 0; i--)
        {
            var t = doc.Texts[i];
            var r = TextView(t);
            if (r.Inflate(6).Contains(Turn(r.Center, -t.Rotation, p)))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Text box in control coordinates (unrotated; the text turns around its centre).</summary>
    private Rect TextView(CollageText text)
    {
        var b = CollageRenderer.TextBounds(text, Doc!.Width, Doc.Height);
        return new Rect(ToView(b.Left, b.Top), ToView(b.Right, b.Bottom));
    }

    private static Point Turn(Point center, double degrees, Point p)
    {
        if (Math.Abs(degrees) < 0.01)
        {
            return p;
        }

        var a = degrees * Math.PI / 180;
        var d = p - center;
        return center + new Vector(d.X * Math.Cos(a) - d.Y * Math.Sin(a), d.X * Math.Sin(a) + d.Y * Math.Cos(a));
    }

    private Point TextResizeHandle(CollageText text)
    {
        var r = TextView(text).Inflate(4);
        return Turn(r.Center, text.Rotation, r.BottomRight);
    }

    private Point TextRotateKnob(CollageText text)
    {
        var r = TextView(text).Inflate(4);
        return Turn(r.Center, text.Rotation, new Point(r.Center.X, r.Top - KnobDistance));
    }

    private Point ResizeHandle(CollageCell cell) => Rotate(cell, CellView(cell).BottomRight);

    private Point RotateKnob(CollageCell cell)
    {
        var r = CellView(cell);
        return Rotate(cell, new Point(r.Center.X, r.Top - KnobDistance));
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_vm?.Preview is not { } bitmap || Doc is not { } doc)
        {
            return;
        }

        var target = Target;
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), 6), target.Inflate(1));
        if (doc.Background == CollageBackground.Transparent)
        {
            // Transparent background: a checkerboard under the preview shows what stays see-through.
            DrawChecker(context, target);
        }

        context.DrawImage(bitmap, new Rect(bitmap.Size), target);

        var accent = Accent ?? Brushes.DodgerBlue;
        var pen = new Pen(accent, 2);
        if (_vm.SelectedCell >= 0 && _vm.SelectedCell < doc.Cells.Length)
        {
            var cell = doc.Cells[_vm.SelectedCell];
            var r = CellView(cell);
            using (context.PushTransform(RotationAround(cell, r.Center)))
            {
                context.DrawRectangle(null, pen, r);
            }

            if (doc.Freeform)
            {
                var knob = RotateKnob(cell);
                context.DrawLine(new Pen(accent, 1.5), Rotate(cell, new Point(r.Center.X, r.Top)), knob);
                context.DrawEllipse(Brushes.White, new Pen(accent, 2), knob, 6, 6);
                var handle = ResizeHandle(cell);
                context.DrawRectangle(Brushes.White, new Pen(accent, 2), new Rect(handle.X - 5, handle.Y - 5, 10, 10));
            }
        }

        if (_drag == Drag.Swap && _swapTarget >= 0 && _swapTarget < doc.Cells.Length)
        {
            var r = CellView(doc.Cells[_swapTarget]);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), new Pen(Brushes.White, 2, new DashStyle([4, 4], 0)), r);
        }

        if (_vm.SelectedText >= 0 && _vm.SelectedText < doc.Texts.Length)
        {
            // Selected text: dashed frame turned with the text, a knob to rotate and a handle to scale it.
            var text = doc.Texts[_vm.SelectedText];
            var r = TextView(text).Inflate(4);
            var turn = Math.Abs(text.Rotation) > 0.01
                ? Matrix.CreateTranslation(-r.Center.X, -r.Center.Y) * Matrix.CreateRotation(text.Rotation * Math.PI / 180) * Matrix.CreateTranslation(r.Center.X, r.Center.Y)
                : Matrix.Identity;
            using (context.PushTransform(turn))
            {
                context.DrawRectangle(null, new Pen(accent, 1.5, new DashStyle([4, 3], 0)), r);
            }

            var knob = TextRotateKnob(text);
            context.DrawLine(new Pen(accent, 1.5), Turn(r.Center, text.Rotation, new Point(r.Center.X, r.Top)), knob);
            context.DrawEllipse(Brushes.White, new Pen(accent, 2), knob, 6, 6);
            var handle = TextResizeHandle(text);
            context.DrawRectangle(Brushes.White, new Pen(accent, 2), new Rect(handle.X - 5, handle.Y - 5, 10, 10));
        }
    }

    private static readonly IBrush CheckerLight = new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2));
    private static readonly IBrush CheckerDark = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC));

    private static void DrawChecker(DrawingContext context, Rect target)
    {
        const double size = 10;
        context.FillRectangle(CheckerLight, target);
        using (context.PushClip(target))
        {
            for (var y = 0; y * size < target.Height; y++)
            {
                for (var x = y % 2; x * size < target.Width; x += 2)
                {
                    context.FillRectangle(CheckerDark, new Rect(target.X + x * size, target.Y + y * size, size, size));
                }
            }
        }
    }

    private Matrix RotationAround(CollageCell cell, Point c) =>
        Doc is { Freeform: true } && Math.Abs(cell.Rotation) > 0.01
            ? Matrix.CreateTranslation(-c.X, -c.Y) * Matrix.CreateRotation(cell.Rotation * Math.PI / 180) * Matrix.CreateTranslation(c.X, c.Y)
            : Matrix.Identity;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_vm is null || Doc is not { } doc)
        {
            return;
        }

        Focus();
        var p = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed)
        {
            // Texts lie above the pictures: they get the menu first.
            var textHit = TextAt(p);
            var hit = textHit >= 0 ? -1 : CellAt(p);
            if (textHit >= 0)
            {
                _vm.Select(-1, textHit);
                TextMenuRequested?.Invoke(textHit);
            }
            else if (hit >= 0)
            {
                _vm.Select(hit, -1);
                CellMenuRequested?.Invoke(hit);
            }

            e.Handled = true;
            return;
        }

        if (!props.IsLeftButtonPressed)
        {
            return;
        }

        _start = _last = p;
        _drag = Drag.None;

        // Handles of the selected free slot first.
        if (doc.Freeform && _vm.SelectedCell >= 0 && _vm.SelectedCell < doc.Cells.Length)
        {
            var cell = doc.Cells[_vm.SelectedCell];
            if (Distance(p, RotateKnob(cell)) <= 10)
            {
                Begin(Drag.Rotate, _vm.SelectedCell, e);
                return;
            }

            if (Distance(p, ResizeHandle(cell)) <= 10)
            {
                Begin(Drag.Resize, _vm.SelectedCell, e);
                return;
            }
        }

        // Handles of the selected text: rotate (knob) and scale (corner).
        if (_vm.SelectedText >= 0 && _vm.SelectedText < doc.Texts.Length)
        {
            var selected = doc.Texts[_vm.SelectedText];
            var mode = Distance(p, TextRotateKnob(selected)) <= 10 ? Drag.TextRotate : Distance(p, TextResizeHandle(selected)) <= 10 ? Drag.TextResize : Drag.None;
            if (mode != Drag.None)
            {
                _startText = selected;
                _index = _vm.SelectedText;
                _drag = mode;
                e.Pointer.Capture(this);
                Cursor = new Cursor(mode == Drag.TextResize ? StandardCursorType.BottomRightCorner : StandardCursorType.Hand);
                e.Handled = true;
                return;
            }
        }

        var text = TextAt(p);
        if (text >= 0)
        {
            _vm.Select(-1, text);
            _startText = doc.Texts[text];
            _index = text;
            _drag = Drag.Text;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        var index = CellAt(p);
        _vm.Select(index, -1);
        if (index < 0)
        {
            return;
        }

        if (e.ClickCount == 2 && doc.Cells[index].Path is null)
        {
            _vm.ReplacePictureCommand.Execute(null);
            e.Handled = true;
            return;
        }

        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        Begin(shift && !doc.Freeform ? Drag.Swap : doc.Freeform && !e.KeyModifiers.HasFlag(KeyModifiers.Control) ? Drag.Move : Drag.Pan, index, e);
    }

    private void Begin(Drag drag, int index, PointerPressedEventArgs e)
    {
        _drag = drag;
        _index = index;
        _startCell = Doc!.Cells[index];
        _swapTarget = -1;
        e.Pointer.Capture(this);
        e.Handled = true;
        Cursor = new Cursor(drag switch
        {
            Drag.Pan or Drag.Move => StandardCursorType.SizeAll,
            Drag.Swap => StandardCursorType.DragMove,
            Drag.Resize => StandardCursorType.BottomRightCorner,
            _ => StandardCursorType.Hand
        });
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_vm is null || Doc is not { } doc || _drag == Drag.None)
        {
            return;
        }

        var p = e.GetPosition(this);
        var scale = Scale;
        var shorter = Math.Min(doc.Width, doc.Height);
        var m = doc.Margin * shorter;
        var iw = (doc.Width - 2 * m) * scale;
        var ih = (doc.Height - 2 * m) * scale;
        switch (_drag)
        {
            case Drag.Pan:
            {
                var d = (p - _last) / scale;
                _vm.PanCell(_index, d.X, d.Y);
                break;
            }
            case Drag.Swap:
                _swapTarget = CellAt(p);
                InvalidateVisual();
                break;
            case Drag.Move when _startCell is { } c:
            {
                var d = p - _start;
                _vm.PlaceCell(_index, c.X + d.X / iw, c.Y + d.Y / ih, c.Width, c.Height, c.Rotation);
                break;
            }
            case Drag.Resize when _startCell is { } c:
            {
                // Resize around the top-left corner in the slot's own frame.
                var local = Unrotate(c, p) - Unrotate(c, _start);
                _vm.PlaceCell(_index, c.X, c.Y, c.Width + local.X / iw, c.Height + local.Y / ih, c.Rotation);
                break;
            }
            case Drag.Rotate when _startCell is { } c:
            {
                var center = CellView(c).Center;
                var angle = Math.Atan2(p.Y - center.Y, p.X - center.X) * 180 / Math.PI + 90;
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                {
                    angle = Math.Round(angle / 15) * 15;
                }

                _vm.PlaceCell(_index, c.X, c.Y, c.Width, c.Height, Math.Round(angle, 1));
                break;
            }
            case Drag.Text when _startText is { } t:
            {
                var d = p - _start;
                _vm.MoveText(_index, t.X + d.X / (doc.Width * scale), t.Y + d.Y / (doc.Height * scale));
                break;
            }
            case Drag.TextResize when _startText is { } t:
            {
                // Scale with the distance from the centre: dragging the corner outwards makes the text larger.
                var center = TextView(t).Center;
                var before = Math.Max(4, Distance(_start, center));
                _vm.ResizeText(_index, t.Size * Distance(p, center) / before);
                break;
            }
            case Drag.TextRotate when _startText is { } t:
            {
                var center = TextView(t).Center;
                var angle = Math.Atan2(p.Y - center.Y, p.X - center.X) * 180 / Math.PI + 90;
                angle = angle > 180 ? angle - 360 : angle;
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                {
                    angle = Math.Round(angle / 15) * 15;
                }

                _vm.RotateText(_index, Math.Round(angle, 1));
                break;
            }
        }

        _last = p;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == Drag.Swap && _vm is not null && _swapTarget >= 0)
        {
            _vm.SwapCells(_index, _swapTarget);
            _vm.Select(_swapTarget, -1);
        }

        End(e.Pointer);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = Drag.None;
        Cursor = Cursor.Default;
    }

    private void End(IPointer pointer)
    {
        _drag = Drag.None;
        _swapTarget = -1;
        pointer.Capture(null);
        Cursor = Cursor.Default;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_vm is null)
        {
            return;
        }

        var index = CellAt(e.GetPosition(this));
        if (index >= 0)
        {
            _vm.ZoomCell(index, e.Delta.Y > 0 ? 1.1 : 1 / 1.1);
            e.Handled = true;
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (_vm is null || e.Data.GetFiles() is not { } items)
        {
            return;
        }

        var files = items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList();
        var index = CellAt(e.GetPosition(this));
        if (files.Count == 1 && index >= 0)
        {
            _vm.SetPicture(index, files[0]);
        }
        else
        {
            _vm.AddFiles(files);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty)
        {
            InvalidateVisual();
        }
    }
}
