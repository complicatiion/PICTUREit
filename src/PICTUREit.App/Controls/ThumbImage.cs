using Avalonia;
using PICTUREit.Core.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PICTUREit.App.Services;
using PICTUREit.Core.Imaging;

namespace PICTUREit.App.Controls;

/// <summary>
/// Thumbnail that loads itself in the background while it is visible (virtualized gallery and filmstrip): loading stops as soon as
/// the item scrolls out of view. Recently shown thumbnails stay in a small memory cache.
/// </summary>
public sealed class ThumbImage : Control
{
    public static readonly StyledProperty<string?> PathProperty =
        AvaloniaProperty.Register<ThumbImage, string?>(nameof(Path));

    public static readonly StyledProperty<int> DecodeSizeProperty =
        AvaloniaProperty.Register<ThumbImage, int>(nameof(DecodeSize), 192);

    /// <summary>Optional bitmap set from code (filter previews) instead of a file path.</summary>
    public static readonly StyledProperty<Bitmap?> BitmapProperty =
        AvaloniaProperty.Register<ThumbImage, Bitmap?>(nameof(Bitmap));

    private static readonly SemaphoreSlim Gate = new(Math.Clamp(Environment.ProcessorCount / 2, 2, 6));
    private static readonly LinkedList<(string Key, Bitmap Bitmap)> Lru = new();
    private static readonly Dictionary<string, LinkedListNode<(string Key, Bitmap Bitmap)>> Index = new();
    private static readonly Dictionary<Bitmap, int> InUse = new(ReferenceEqualityComparer.Instance);
    private const int CacheEntries = 300;

    private CancellationTokenSource? _cts;
    private Bitmap? _bitmap;
    private bool _failed;

    static ThumbImage()
    {
        AffectsRender<ThumbImage>(BitmapProperty);
    }

    public string? Path
    {
        get => GetValue(PathProperty);
        set => SetValue(PathProperty, value);
    }

    public int DecodeSize
    {
        get => GetValue(DecodeSizeProperty);
        set => SetValue(DecodeSizeProperty, value);
    }

    public Bitmap? Bitmap
    {
        get => GetValue(BitmapProperty);
        set => SetValue(BitmapProperty, value);
    }

    /// <summary>The bitmap this control shows; reference-counted so evicted cache entries are disposed when nobody shows them.</summary>
    private void Show(Bitmap? bitmap)
    {
        if (ReferenceEquals(_bitmap, bitmap))
        {
            return;
        }

        if (_bitmap is { } old && InUse.TryGetValue(old, out var count))
        {
            if (count <= 1)
            {
                InUse.Remove(old);
                if (!Lru.Any(e => ReferenceEquals(e.Bitmap, old)))
                {
                    old.Dispose();
                }
            }
            else
            {
                InUse[old] = count - 1;
            }
        }

        _bitmap = bitmap;
        if (bitmap is not null)
        {
            InUse[bitmap] = InUse.TryGetValue(bitmap, out var n) ? n + 1 : 1;
        }

        InvalidateVisual();
    }

    /// <summary>Forget a file's thumbnail (after saving or rotating).</summary>
    public static void Invalidate(string path)
    {
        foreach (var key in Index.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            var node = Index[key];
            Lru.Remove(node);
            Index.Remove(key);
            if (!InUse.ContainsKey(node.Value.Bitmap))
            {
                node.Value.Bitmap.Dispose();
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _cts?.Cancel();
        _cts = null;
        Show(null);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PathProperty || change.Property == DecodeSizeProperty)
        {
            Show(null);
            _failed = false;
            if (VisualRoot is not null)
            {
                Start();
            }
        }
    }

    private string? CacheKey()
    {
        if (Path is not { } path)
        {
            return null;
        }

        try
        {
            return $"{path}|{DecodeSize}|{File.GetLastWriteTimeUtc(path).Ticks}";
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("ThumbImage:148", caught);
            return null;
        }
    }

    private void Start()
    {
        _cts?.Cancel();
        _cts = null;
        if (Bitmap is not null || Path is not { } path || CacheKey() is not { } key)
        {
            return;
        }

        if (Index.TryGetValue(key, out var node))
        {
            Lru.Remove(node);
            Lru.AddFirst(node);
            Show(node.Value.Bitmap);
            return;
        }

        var cts = new CancellationTokenSource();
        _cts = cts;
        var size = DecodeSize;
        Task.Run(async () =>
        {
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (cts.IsCancellationRequested)
                {
                    return; // scrolled away – no exception, just skip
                }

                using var sk = Thumbnails.Load(path, size, AppServices.Thumbs, cts.Token);
                if (sk is null)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        _failed = true;
                        InvalidateVisual();
                    });
                    return;
                }

                var bitmap = BitmapConvert.ToAvalonia(sk);
                Dispatcher.UIThread.Post(() =>
                {
                    Add(key, bitmap);
                    if (!cts.IsCancellationRequested && Path == path)
                    {
                        Show(bitmap);
                    }
                });
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception caught)
            {
                PICTUREit.Core.Diagnostics.Log.Debug("ThumbImage:208", caught);
                Dispatcher.UIThread.Post(() =>
                {
                    _failed = true;
                    InvalidateVisual();
                });
            }
            finally
            {
                Gate.Release();
            }
        }).Forget("ThumbImage background job");
    }

    private static void Add(string key, Bitmap bitmap)
    {
        if (Index.ContainsKey(key))
        {
            return;
        }

        Index[key] = Lru.AddFirst((key, bitmap));
        while (Lru.Count > CacheEntries)
        {
            var last = Lru.Last!;
            Lru.RemoveLast();
            Index.Remove(last.Value.Key);
            if (!InUse.ContainsKey(last.Value.Bitmap))
            {
                last.Value.Bitmap.Dispose();
            }
        }
    }

    public override void Render(DrawingContext context)
    {
        var bitmap = Bitmap ?? _bitmap;
        var bounds = new Rect(Bounds.Size);
        if (bitmap is null)
        {
            var brush = this.TryFindResource("BrushSurface", ActualThemeVariant, out var b) && b is IBrush ib ? ib : Brushes.Gray;
            context.FillRectangle(brush, bounds.Deflate(2), 4);
            if (_failed && this.TryFindResource("IconImageBrokenVariant", ActualThemeVariant, out var g) && g is Geometry geometry)
            {
                var size = Math.Min(28, Math.Min(bounds.Width, bounds.Height) / 2);
                var scale = size / 24;
                using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(bounds.Center.X - size / 2, bounds.Center.Y - size / 2)))
                {
                    var fg = this.TryFindResource("BrushTextDisabled", ActualThemeVariant, out var f) && f is IBrush fb ? fb : Brushes.Gray;
                    context.DrawGeometry(fg, null, geometry);
                }
            }

            return;
        }

        var w = bitmap.PixelSize.Width;
        var h = bitmap.PixelSize.Height;
        var scaleFit = Math.Min(bounds.Width / w, bounds.Height / h);
        var dw = w * scaleFit;
        var dh = h * scaleFit;
        var rect = new Rect(bounds.X + (bounds.Width - dw) / 2, bounds.Y + (bounds.Height - dh) / 2, dw, dh);
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
        {
            context.DrawImage(bitmap, new Rect(0, 0, w, h), rect);
        }
    }
}
