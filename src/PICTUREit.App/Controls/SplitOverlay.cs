using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PICTUREit.App.Controls;

/// <summary>Before / after split: the original left of a draggable line, the edit right of it.</summary>
public sealed class SplitOverlay : Control
{
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<SplitOverlay, IBrush?>(nameof(Accent));

    public IBrush? Accent
    {
        get => GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    /// <summary>The original in the same geometry and size as the preview.</summary>
    public Bitmap? Original { get; private set; }

    public Rect ImageRect { get; private set; }

    /// <summary>Position of the line, 0 … 1 of the picture width.</summary>
    public double Position { get; set; } = 0.5;

    public string BeforeText { get; set; } = "";

    public string AfterText { get; set; } = "";

    private bool _drag;

    public SplitOverlay()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
    }

    public void Update(Rect imageRect, Bitmap? original)
    {
        if (imageRect == ImageRect && ReferenceEquals(original, Original))
        {
            return;
        }

        ImageRect = imageRect;
        Original = original;
        InvalidateVisual();
    }

    private double LineX => ImageRect.X + ImageRect.Width * Position;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Original is null || ImageRect.Width <= 0)
        {
            return;
        }

        var left = new Rect(ImageRect.X, ImageRect.Y, Math.Max(0, LineX - ImageRect.X), ImageRect.Height);
        using (context.PushClip(left))
        {
            context.DrawImage(Original, new Rect(Original.Size), ImageRect);
        }

        var x = LineX;
        context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 4), new Point(x, ImageRect.Y), new Point(x, ImageRect.Bottom));
        context.DrawLine(new Pen(Brushes.White, 2), new Point(x, ImageRect.Y), new Point(x, ImageRect.Bottom));
        var knob = new Point(x, ImageRect.Y + ImageRect.Height / 2);
        context.DrawEllipse(Accent ?? Brushes.DodgerBlue, new Pen(Brushes.White, 2), knob, 12, 12);
        var arrows = Geometry.Parse("M -7,0 L -3,-4 L -3,4 Z M 7,0 L 3,-4 L 3,4 Z");
        using (context.PushTransform(Matrix.CreateTranslation(knob.X, knob.Y)))
        {
            context.DrawGeometry(Brushes.White, null, arrows);
        }

        Label(context, BeforeText, new Point(Math.Max(ImageRect.X + 8, x - 8), ImageRect.Y + 8), true);
        Label(context, AfterText, new Point(Math.Min(ImageRect.Right - 8, x + 8), ImageRect.Y + 8), false);
    }

    private static void Label(DrawingContext context, string text, Point at, bool rightAligned)
    {
        if (text.Length == 0)
        {
            return;
        }

        var ft = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, Brushes.White);
        var box = new Rect(rightAligned ? at.X - ft.Width - 12 : at.X, at.Y, ft.Width + 12, ft.Height + 6);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), null, box, 4, 4);
        context.DrawText(ft, new Point(box.X + 6, box.Y + 3));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && ImageRect.Width > 0)
        {
            _drag = true;
            Move(e.GetPosition(this));
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag)
        {
            Move(e.GetPosition(this));
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = false;
        e.Pointer.Capture(null);
    }

    private void Move(Point p)
    {
        Position = Math.Clamp((p.X - ImageRect.X) / ImageRect.Width, 0, 1);
        InvalidateVisual();
    }
}
