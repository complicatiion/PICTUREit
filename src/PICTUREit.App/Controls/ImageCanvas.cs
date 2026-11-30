using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PICTUREit.Core.Imaging;

namespace PICTUREit.App.Controls;

/// <summary>
/// The image area: fit / zoom (at the cursor) / pan, double-click toggles fit ↔ 100 %, mouse wheel navigates or zooms,
/// pinch-to-zoom and swipe on touch screens, transparency checkerboard, sharp pixels from a zoom threshold (textures).
/// 100 % = one image pixel per screen pixel (DPI-aware). A view orientation rotates/mirrors without touching the bitmap.
/// </summary>
public sealed class ImageCanvas : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty =
        AvaloniaProperty.Register<ImageCanvas, Bitmap?>(nameof(Source));

    public static readonly StyledProperty<Orientation> ViewOrientationProperty =
        AvaloniaProperty.Register<ImageCanvas, Orientation>(nameof(ViewOrientation));

    public static readonly StyledProperty<bool> ShowCheckerboardProperty =
        AvaloniaProperty.Register<ImageCanvas, bool>(nameof(ShowCheckerboard), true);

    public static readonly StyledProperty<int> CheckerSizeProperty =
        AvaloniaProperty.Register<ImageCanvas, int>(nameof(CheckerSize), 8);

    public static readonly StyledProperty<int> PixelatedThresholdProperty =
        AvaloniaProperty.Register<ImageCanvas, int>(nameof(PixelatedThreshold), 200);

    public static readonly StyledProperty<bool> EnlargeSmallProperty =
        AvaloniaProperty.Register<ImageCanvas, bool>(nameof(EnlargeSmall));

    public static readonly StyledProperty<bool> WheelZoomsProperty =
        AvaloniaProperty.Register<ImageCanvas, bool>(nameof(WheelZooms));

    /// <summary>Size of the full image in pixels when <see cref="Source"/> is a reduced preview (edit mode, huge images).</summary>
    public static readonly StyledProperty<Size> LogicalImageSizeProperty =
        AvaloniaProperty.Register<ImageCanvas, Size>(nameof(LogicalImageSize));

    public static readonly StyledProperty<bool> InteractiveProperty =
        AvaloniaProperty.Register<ImageCanvas, bool>(nameof(Interactive), true);

    public static readonly DirectProperty<ImageCanvas, double> ZoomProperty =
        AvaloniaProperty.RegisterDirect<ImageCanvas, double>(nameof(Zoom), o => o.Zoom);

    public static readonly DirectProperty<ImageCanvas, bool> IsFitProperty =
        AvaloniaProperty.RegisterDirect<ImageCanvas, bool>(nameof(IsFit), o => o.IsFit);

    public static readonly DirectProperty<ImageCanvas, Rect> ImageRectProperty =
        AvaloniaProperty.RegisterDirect<ImageCanvas, Rect>(nameof(ImageRect), o => o.ImageRect);

    private static readonly double[] ZoomSteps = [0.05, 0.1, 0.125, 0.25, 1 / 3.0, 0.5, 2 / 3.0, 0.75, 1, 1.5, 2, 3, 4, 6, 8, 12, 16, 24, 32];

    private double _zoom = 1;
    private bool _isFit = true;
    private Rect _imageRect;
    private Vector _offset;
    private Point? _panStart;
    private Vector _panStartOffset;
    private Point? _touchStart;
    private double _pinchStartZoom;
    private ImageBrush? _checker;
    private (int Size, Color A, Color B) _checkerKey;

    public ImageCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        GestureRecognizers.Add(new PinchGestureRecognizer());
        AddHandler(Gestures.PinchEvent, OnPinch);
        AddHandler(Gestures.PinchEndedEvent, (_, _) => _pinchStartZoom = 0);
        AddHandler(Gestures.DoubleTappedEvent, OnDoubleTapped);
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public Orientation ViewOrientation
    {
        get => GetValue(ViewOrientationProperty);
        set => SetValue(ViewOrientationProperty, value);
    }

    public bool ShowCheckerboard
    {
        get => GetValue(ShowCheckerboardProperty);
        set => SetValue(ShowCheckerboardProperty, value);
    }

    public int CheckerSize
    {
        get => GetValue(CheckerSizeProperty);
        set => SetValue(CheckerSizeProperty, value);
    }

    public int PixelatedThreshold
    {
        get => GetValue(PixelatedThresholdProperty);
        set => SetValue(PixelatedThresholdProperty, value);
    }

    public bool EnlargeSmall
    {
        get => GetValue(EnlargeSmallProperty);
        set => SetValue(EnlargeSmallProperty, value);
    }

    public bool WheelZooms
    {
        get => GetValue(WheelZoomsProperty);
        set => SetValue(WheelZoomsProperty, value);
    }

    public Size LogicalImageSize
    {
        get => GetValue(LogicalImageSizeProperty);
        set => SetValue(LogicalImageSizeProperty, value);
    }

    public bool Interactive
    {
        get => GetValue(InteractiveProperty);
        set => SetValue(InteractiveProperty, value);
    }

    /// <summary>Effective zoom: 1 = one image pixel per screen pixel.</summary>
    public double Zoom
    {
        get => _zoom;
        private set => SetAndRaise(ZoomProperty, ref _zoom, value);
    }

    public bool IsFit
    {
        get => _isFit;
        private set => SetAndRaise(IsFitProperty, ref _isFit, value);
    }

    /// <summary>Where the (oriented) image is drawn, in control coordinates.</summary>
    public Rect ImageRect
    {
        get => _imageRect;
        private set => SetAndRaise(ImageRectProperty, ref _imageRect, value);
    }

    /// <summary>Wheel/swipe/arrow request: −1 previous, +1 next.</summary>
    public event Action<int>? NavigateRequested;

    static ImageCanvas()
    {
        AffectsRender<ImageCanvas>(SourceProperty, ViewOrientationProperty, ShowCheckerboardProperty, CheckerSizeProperty, PixelatedThresholdProperty);
        FocusableProperty.OverrideDefaultValue<ImageCanvas>(true);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property.Name == "ActualThemeVariant")
        {
            _checker = null;
            InvalidateVisual();
        }
        else if (change.Property == SourceProperty)
        {
            var old = change.GetOldValue<Bitmap?>();
            var now = change.GetNewValue<Bitmap?>();
            // A new image (not just a refreshed preview of the same size) starts fitted.
            if (old is null || now is null || old.PixelSize != now.PixelSize)
            {
                Fit();
            }
            else
            {
                Relayout();
            }
        }
        else if (change.Property == ViewOrientationProperty || change.Property == EnlargeSmallProperty || change.Property == LogicalImageSizeProperty)
        {
            if (IsFit)
            {
                Fit();
            }
            else
            {
                Relayout();
            }
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (IsFit)
        {
            Fit();
        }
        else
        {
            Relayout();
        }
    }

    private double Scaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

    /// <summary>Size of the full image after the view orientation.</summary>
    private Size OrientedImageSize
    {
        get
        {
            var size = LogicalImageSize.Width > 0 ? LogicalImageSize : Source is { } s ? new Size(s.PixelSize.Width, s.PixelSize.Height) : default;
            return ViewOrientation.SwapsAxes ? new Size(size.Height, size.Width) : size;
        }
    }

    public double FitZoom
    {
        get
        {
            var image = OrientedImageSize;
            if (image.Width <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
            {
                return 1;
            }

            var z = Math.Min(Bounds.Width * Scaling / image.Width, Bounds.Height * Scaling / image.Height);
            return EnlargeSmall ? z : Math.Min(1, z);
        }
    }

    public void Fit()
    {
        _offset = default;
        IsFit = true;
        Zoom = FitZoom;
        Relayout();
    }

    public void ActualSize(Point? anchor = null) => ZoomTo(1, anchor);

    public void ZoomIn(Point? anchor = null) => ZoomTo(ZoomSteps.FirstOrDefault(z => z > Zoom * 1.001, ZoomSteps[^1]), anchor);

    public void ZoomOut(Point? anchor = null) => ZoomTo(ZoomSteps.LastOrDefault(z => z < Zoom * 0.999, ZoomSteps[0]), anchor);

    /// <summary>Zooms keeping <paramref name="anchor"/> (control coordinates, default: center) on the same image point.</summary>
    public void ZoomTo(double zoom, Point? anchor = null)
    {
        zoom = Math.Clamp(zoom, 0.01, 64);
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var a = anchor ?? center;
        var old = Zoom;
        // Image point under the anchor stays put: offset scales with the zoom ratio around the anchor.
        var rel = (a - center) - _offset;
        _offset = (a - center) - rel * (zoom / old);
        IsFit = false;
        Zoom = zoom;
        if (Math.Abs(zoom - FitZoom) < 0.0005)
        {
            IsFit = true;
            _offset = default;
        }

        Relayout();
    }

    private void Relayout()
    {
        var image = OrientedImageSize;
        if (image.Width <= 0 || Bounds.Width <= 0)
        {
            ImageRect = default;
            InvalidateVisual();
            return;
        }

        if (IsFit)
        {
            Zoom = FitZoom;
        }

        var scale = Zoom / Scaling;
        var w = image.Width * scale;
        var h = image.Height * scale;

        // Keep the image on screen: centered when smaller than the view, edges not beyond the view when larger.
        if (!AllowFreePan)
        {
            var maxX = Math.Max(0, (w - Bounds.Width) / 2);
            var maxY = Math.Max(0, (h - Bounds.Height) / 2);
            _offset = new Vector(Math.Clamp(_offset.X, -maxX, maxX), Math.Clamp(_offset.Y, -maxY, maxY));
        }

        var x = (Bounds.Width - w) / 2 + _offset.X;
        var y = (Bounds.Height - h) / 2 + _offset.Y;
        // Snap to device pixels at 100 % and above so texture pixels stay crisp.
        if (Zoom >= 1 && !AllowFreePan)
        {
            var s = Scaling;
            x = Math.Round(x * s) / s;
            y = Math.Round(y * s) / s;
        }

        ImageRect = new Rect(x, y, w, h);
        InvalidateVisual();
    }

    /// <summary>
    /// Crop mode: the image may be moved freely (also partly out of view) – the crop frame stays put and the image moves under it.
    /// </summary>
    public bool AllowFreePan { get; set; }

    /// <summary>Current pan offset from the centered position (device-independent pixels).</summary>
    public Vector Offset => _offset;

    /// <summary>Sets zoom and pan directly (used by the crop overlay); no clamping while <see cref="AllowFreePan"/> is on.</summary>
    public void SetView(double zoom, Vector offset)
    {
        zoom = Math.Clamp(zoom, 0.01, 64);
        IsFit = false;
        Zoom = zoom;
        _offset = offset;
        Relayout();
    }

    /// <summary>Layout size of the image at a given zoom (device-independent pixels).</summary>
    public Size ImageSizeAt(double zoom)
    {
        var image = OrientedImageSize;
        return new Size(image.Width * zoom / Scaling, image.Height * zoom / Scaling);
    }

    public bool CanPan => ImageRect.Width > Bounds.Width + 0.5 || ImageRect.Height > Bounds.Height + 0.5;

    public override void Render(DrawingContext context)
    {
        var source = Source;
        if (source is null || ImageRect.Width <= 0)
        {
            return;
        }

        var rect = ImageRect;
        if (ShowCheckerboard)
        {
            context.FillRectangle(Checker(), rect);
        }

        var pixelated = PixelatedThreshold > 0 && Zoom * 100 >= PixelatedThreshold - 0.01;
        var mode = pixelated ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality;
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = mode }))
        {
            var o = ViewOrientation;
            if (o.IsIdentity)
            {
                context.DrawImage(source, new Rect(0, 0, source.PixelSize.Width, source.PixelSize.Height), rect);
                return;
            }

            // Unrotated size of the drawn bitmap, then flip → rotate about the center of the target rectangle.
            var bw = o.SwapsAxes ? rect.Height : rect.Width;
            var bh = o.SwapsAxes ? rect.Width : rect.Height;
            var rotation = ((o.Rotation % 4) + 4) % 4;
            var matrix = Matrix.CreateScale(o.Flip ? -1 : 1, 1)
                         * Matrix.CreateRotation(rotation * Math.PI / 2)
                         * Matrix.CreateTranslation(rect.Center.X, rect.Center.Y);
            using (context.PushTransform(matrix))
            {
                context.DrawImage(source, new Rect(0, 0, source.PixelSize.Width, source.PixelSize.Height), new Rect(-bw / 2, -bh / 2, bw, bh));
            }
        }
    }

    private ImageBrush Checker()
    {
        var dark = ActualThemeVariant != Avalonia.Styling.ThemeVariant.Light;
        var a = Resource("ColorChecker1", dark ? Color.Parse("#3A3A3A") : Colors.White);
        var b = Resource("ColorChecker2", dark ? Color.Parse("#2C2C2C") : Color.Parse("#E4E4E4"));
        var size = Math.Max(2, CheckerSize);
        if (_checker is not null && _checkerKey == (size, a, b))
        {
            return _checker;
        }

        var cell = size;
        var bitmap = new WriteableBitmap(new PixelSize(cell * 2, cell * 2), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = bitmap.Lock())
        {
            unsafe
            {
                var p = (uint*)fb.Address;
                var ca = 0xFF000000u | ((uint)a.R << 16) | ((uint)a.G << 8) | a.B;
                var cb = 0xFF000000u | ((uint)b.R << 16) | ((uint)b.G << 8) | b.B;
                for (var y = 0; y < cell * 2; y++)
                for (var x = 0; x < cell * 2; x++)
                {
                    p[y * (fb.RowBytes / 4) + x] = ((x / cell) + (y / cell)) % 2 == 0 ? ca : cb;
                }
            }
        }

        _checker = new ImageBrush(bitmap)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill,
            DestinationRect = new RelativeRect(0, 0, cell * 2, cell * 2, RelativeUnit.Absolute)
        };
        _checkerKey = (size, a, b);
        return _checker;
    }

    private Color Resource(string key, Color fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is Color c ? c : fallback;

    // ------------------------------------------------------------------------------------------------ input

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Source is null || !Interactive)
        {
            return;
        }

        var zoom = WheelZooms || e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (zoom)
        {
            var factor = Math.Pow(1.2, e.Delta.Y);
            ZoomTo(Zoom * factor, e.GetPosition(this));
        }
        else if (Math.Abs(e.Delta.Y) > 0.01)
        {
            NavigateRequested?.Invoke(e.Delta.Y > 0 ? -1 : 1);
        }

        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (!Interactive)
        {
            return;
        }

        var point = e.GetCurrentPoint(this);
        if (e.Pointer.Type == PointerType.Touch)
        {
            _touchStart = point.Position;
            _panStart = CanPan ? point.Position : null;
            _panStartOffset = _offset;
        }
        else if (point.Properties.IsLeftButtonPressed && CanPan)
        {
            _panStart = point.Position;
            _panStartOffset = _offset;
            e.Pointer.Capture(this);
            Cursor = new Cursor(StandardCursorType.SizeAll);
        }
        else if (point.Properties.IsXButton1Pressed)
        {
            NavigateRequested?.Invoke(-1);
        }
        else if (point.Properties.IsXButton2Pressed)
        {
            NavigateRequested?.Invoke(1);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_panStart is { } start && _pinchStartZoom == 0)
        {
            var delta = e.GetPosition(this) - start;
            _offset = _panStartOffset + delta;
            IsFit = false;
            Relayout();
        }
        else if (CanPan && Interactive && e.Pointer.Type == PointerType.Mouse)
        {
            Cursor = new Cursor(StandardCursorType.Hand);
        }
        else
        {
            Cursor = Cursor.Default;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Type == PointerType.Touch && _touchStart is { } start && _pinchStartZoom == 0 && !CanPan)
        {
            // Swipe left/right when the image is not zoomed in.
            var delta = e.GetPosition(this) - start;
            if (Math.Abs(delta.X) > 70 && Math.Abs(delta.X) > Math.Abs(delta.Y) * 1.5)
            {
                NavigateRequested?.Invoke(delta.X < 0 ? 1 : -1);
            }
        }

        _touchStart = null;
        _panStart = null;
        e.Pointer.Capture(null);
        Cursor = Cursor.Default;
    }

    private void OnPinch(object? sender, PinchEventArgs e)
    {
        if (Source is null || !Interactive)
        {
            return;
        }

        if (_pinchStartZoom == 0)
        {
            _pinchStartZoom = Zoom;
        }

        _panStart = null;
        ZoomTo(_pinchStartZoom * e.Scale, e.ScaleOrigin);
        e.Handled = true;
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Source is null || !Interactive)
        {
            return;
        }

        if (IsFit && Math.Abs(FitZoom - 1) > 0.001)
        {
            ActualSize(e.GetPosition(this));
        }
        else
        {
            Fit();
        }

        e.Handled = true;
    }

    /// <summary>Image pixel (of the oriented full image) under a control point; null outside the image.</summary>
    public Point? ImagePixelAt(Point point)
    {
        var image = OrientedImageSize;
        if (ImageRect.Width <= 0 || !ImageRect.Contains(point))
        {
            return null;
        }

        return new Point((point.X - ImageRect.X) / ImageRect.Width * image.Width, (point.Y - ImageRect.Y) / ImageRect.Height * image.Height);
    }

    /// <summary>Called after layout changes from code (window state) to refresh the fit.</summary>
    public void Refresh() => Dispatcher.UIThread.Post(() =>
    {
        if (IsFit)
        {
            Fit();
        }
        else
        {
            Relayout();
        }
    });
}
