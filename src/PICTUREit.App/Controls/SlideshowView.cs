using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PICTUREit.App.Services;
using PICTUREit.Core.Diagnostics;
using PICTUREit.Core.Slideshow;

namespace PICTUREit.App.Controls;

/// <summary>
/// Slideshow player: draws the current picture, transitions and Ken Burns on the GPU-composited drawing context with the same
/// maths as the video export (<see cref="TransitionMath"/>). Pictures are decoded in the background for the screen size;
/// the next and the previous one are kept ready so a transition never waits.
/// </summary>
public sealed class SlideshowView : Control
{
    private sealed class Slide : IDisposable
    {
        public required Bitmap Image { get; init; }
        public Bitmap? Fill { get; init; }
        public required string Name { get; init; }

        public void Dispose()
        {
            Image.Dispose();
            Fill?.Dispose();
        }
    }

    private readonly Dictionary<int, Task<Slide?>> _cache = new();
    private readonly Stopwatch _clock = new();
    private IReadOnlyList<string> _files = [];
    private SlideshowOptions _options = new();
    private TimeSpan _last;
    private bool _running;

    // Showing: _current for _shown seconds; transition: _current → _next at _t.
    private int _current;
    private int? _next;
    private double _shown;
    private double _t;
    private SlideTransition _kind;
    private double _kbCurrent;
    private double _kbNext;

    public event Action? Finished;

    /// <summary>Index and count changed (counter in the control bar).</summary>
    public event Action<int, int>? PositionChanged;

    public bool IsPaused { get; private set; }

    public int Index => _next ?? _current;

    public int Count => _files.Count;

    public void Start(IReadOnlyList<string> files, int startIndex, SlideshowOptions options)
    {
        _files = files;
        _options = options.Normalize();
        _current = Math.Clamp(startIndex, 0, Math.Max(0, files.Count - 1));
        _next = null;
        _shown = 0;
        _kbCurrent = _options.EffectiveTransition; // the first picture starts as if its transition had run
        Preload();
        PositionChanged?.Invoke(_current, _files.Count);
        _clock.Restart();
        _last = TimeSpan.Zero;
        _running = true;
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnFrame);
    }

    public void Stop()
    {
        _running = false;
        foreach (var task in _cache.Values)
        {
            task.ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() => t.Result?.Dispose()), TaskScheduler.Default).Forget("slide dispose");
        }

        _cache.Clear();
    }

    public void TogglePause() => IsPaused = !IsPaused;

    /// <summary>Next / previous picture now (with the transition).</summary>
    public void Step(int delta)
    {
        if (_files.Count < 2)
        {
            return;
        }

        var from = _next ?? _current;
        var to = Wrap(from + delta);
        if (to is null)
        {
            return;
        }

        if (_next is not null)
        {
            // Already in a transition: finish it at once.
            _current = _next.Value;
            _kbCurrent = _kbNext;
        }

        BeginTransition(to.Value);
    }

    public void GoTo(int index)
    {
        if (index >= 0 && index < _files.Count && index != Index)
        {
            _next = null;
            BeginTransition(index);
        }
    }

    private int? Wrap(int index)
    {
        if (index >= 0 && index < _files.Count)
        {
            return index;
        }

        return _options.Loop ? (index % _files.Count + _files.Count) % _files.Count : null;
    }

    private void BeginTransition(int to)
    {
        _shown = 0;
        if (_options.EffectiveTransition <= 0)
        {
            _current = to;
            _next = null;
            _kbCurrent = 0;
        }
        else
        {
            _next = to;
            _t = 0;
            _kind = TransitionMath.Resolve(_options.Transition, to);
            _kbNext = 0;
        }

        Preload();
        PositionChanged?.Invoke(Index, _files.Count);
        InvalidateVisual();
    }

    // ------------------------------------------------------------------------------------------------ loading

    private PixelSize FrameSize
    {
        get
        {
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var w = Math.Max(320, (int)(Bounds.Width * scale));
            var h = Math.Max(240, (int)(Bounds.Height * scale));
            if (AppServices.ReduceEffects)
            {
                // Remote sessions: smaller pictures, less to send.
                var f = Math.Min(1, 1600.0 / Math.Max(w, h));
                w = (int)(w * f);
                h = (int)(h * f);
            }

            return new PixelSize(w, h);
        }
    }

    private Task<Slide?> Load(int index)
    {
        if (_cache.TryGetValue(index, out var task))
        {
            return task;
        }

        var path = _files[index];
        var size = FrameSize;
        var background = _options.Background;
        task = Task.Run(() =>
        {
            try
            {
                using var s = SlideImage.Load(path, size.Width, size.Height, background);
                return new Slide { Image = BitmapConvert.ToAvalonia(s.Image), Fill = s.Fill is null ? null : BitmapConvert.ToAvalonia(s.Fill), Name = s.Name };
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Log.Warn($"Slideshow: {path}: {e.Message}");
                return null;
            }
        });
        _cache[index] = task;
        return task;
    }

    private void Preload()
    {
        if (_files.Count == 0)
        {
            return;
        }

        var keep = new HashSet<int> { _current };
        if (_next is { } n)
        {
            keep.Add(n);
        }

        var at = _next ?? _current;
        foreach (var d in new[] { 1, -1 })
        {
            if (Wrap(at + d) is { } i)
            {
                keep.Add(i);
            }
        }

        foreach (var i in keep)
        {
            Load(i);
        }

        foreach (var key in _cache.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            var old = _cache[key];
            _cache.Remove(key);
            old.ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() => t.Result?.Dispose()), TaskScheduler.Default).Forget("slide dispose");
        }
    }

    private Slide? Ready(int index) => _cache.TryGetValue(index, out var t) && t.IsCompletedSuccessfully ? t.Result : null;

    private bool IsReady(int index) => _cache.TryGetValue(index, out var t) && t.IsCompleted;

    // ------------------------------------------------------------------------------------------------ clock

    private void OnFrame(TimeSpan _)
    {
        if (!_running)
        {
            return;
        }

        var now = _clock.Elapsed;
        var dt = Math.Min(0.1, (now - _last).TotalSeconds);
        _last = now;
        if (!IsPaused)
        {
            Advance(dt);
        }

        InvalidateVisual();
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnFrame);
    }

    private void Advance(double dt)
    {
        if (_files.Count == 0)
        {
            return;
        }

        var span = _options.Duration + 2 * _options.EffectiveTransition;
        if (_next is { } next)
        {
            // The transition waits until the new picture is decoded.
            if (!IsReady(next))
            {
                return;
            }

            _t += dt / _options.EffectiveTransition;
            _kbCurrent += dt;
            _kbNext += dt;
            if (_t >= 1)
            {
                _current = next;
                _next = null;
                _kbCurrent = _kbNext;
                _shown = 0;
                Preload();
            }

            return;
        }

        if (!IsReady(_current))
        {
            return;
        }

        _shown += dt;
        _kbCurrent = Math.Min(span, _kbCurrent + dt);
        if (_shown >= _options.Duration && _files.Count > 1)
        {
            if (Wrap(_current + 1) is { } to)
            {
                BeginTransition(to);
            }
            else
            {
                _running = false;
                Finished?.Invoke();
            }
        }
        else if (_shown >= _options.Duration && !_options.Loop)
        {
            _running = false;
            Finished?.Invoke();
        }
    }

    // ------------------------------------------------------------------------------------------------ drawing

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Black, bounds);
        if (_files.Count == 0)
        {
            return;
        }

        var span = _options.Duration + 2 * _options.EffectiveTransition;
        (double, double, double) Kb(int index, double time) => _options.KenBurns ? TransitionMath.KenBurns(index, span <= 0 ? 0 : time / span) : (1, 0, 0);

        string? name;
        if (_next is { } next && Ready(next) is { } to)
        {
            var frame = TransitionMath.At(_kind, _t);
            if (Ready(_current) is { } from)
            {
                DrawSlide(context, bounds, from, frame.From, Kb(_current, _kbCurrent));
            }

            DrawSlide(context, bounds, to, frame.To, Kb(next, _kbNext));
            if (frame.Flash > 0)
            {
                context.FillRectangle(new SolidColorBrush(frame.FlashWhite ? Colors.White : Colors.Black, Math.Clamp(frame.Flash, 0, 1)), bounds);
            }

            name = _t >= 0.5 ? to.Name : Ready(_current)?.Name;
        }
        else if (Ready(_current) is { } slide)
        {
            DrawSlide(context, bounds, slide, SlideLook.Full, Kb(_current, _kbCurrent));
            name = slide.Name;
        }
        else
        {
            name = null;
        }

        if (_options.ShowFileName && name is not null)
        {
            var text = new FormattedText(name, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default,
                Math.Max(14, bounds.Height / 40), Brushes.White);
            var margin = bounds.Height / 30;
            var origin = new Point(margin, bounds.Height - margin - text.Height);
            var shadow = new FormattedText(name, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default,
                Math.Max(14, bounds.Height / 40), new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)));
            context.DrawText(shadow, origin + new Vector(1.5, 1.5));
            context.DrawText(text, origin);
        }
    }

    private static void DrawSlide(DrawingContext context, Rect bounds, Slide slide, SlideLook look, (double Scale, double Dx, double Dy) kb)
    {
        if (look.Opacity <= 0.001)
        {
            return;
        }

        var w = bounds.Width;
        var h = bounds.Height;
        var scale = look.Scale * kb.Scale;
        var matrix = Matrix.CreateTranslation(-w / 2, -h / 2) * Matrix.CreateScale(scale, scale)
                     * Matrix.CreateTranslation(w / 2 + kb.Dx * w + look.Dx * w, h / 2 + kb.Dy * h + look.Dy * h);
        using var clip = context.PushClip(bounds);
        using var opacity = context.PushOpacity(Math.Clamp(look.Opacity, 0, 1));
        DrawingContext.PushedState? mask = look.Wipe is { } wipe ? context.PushOpacityMask(WipeBrush(wipe), bounds) : null;
        try
        {
            using var transform = context.PushTransform(matrix);
            if (slide.Fill is { } fill)
            {
                context.DrawImage(fill, new Rect(fill.Size), bounds);
            }
            else
            {
                context.FillRectangle(Brushes.Black, bounds); // same as the export: the slide is a full frame
            }

            // Contain-fit (the picture was decoded for about this size).
            var img = slide.Image.Size;
            var f = Math.Min(w / img.Width, h / img.Height);
            var dw = img.Width * f;
            var dh = img.Height * f;
            context.DrawImage(slide.Image, new Rect(img), new Rect((w - dw) / 2, (h - dh) / 2, dw, dh));
        }
        finally
        {
            mask?.Dispose();
        }
    }

    /// <summary>Soft wipe edge as an opacity mask (same positions as the export's gradient).</summary>
    private static IBrush WipeBrush(WipeMask m)
    {
        var (start, end) = m.DirX < 0 ? (new RelativePoint(1, 0, RelativeUnit.Relative), new RelativePoint(0, 0, RelativeUnit.Relative))
            : m.DirX > 0 ? (new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(1, 0, RelativeUnit.Relative))
            : m.DirY < 0 ? (new RelativePoint(0, 1, RelativeUnit.Relative), new RelativePoint(0, 0, RelativeUnit.Relative))
            : (new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(0, 1, RelativeUnit.Relative));
        var a = Math.Clamp(m.Position - m.Softness, 0, 1);
        var b = Math.Clamp(m.Position, 0, 1);
        return new LinearGradientBrush
        {
            StartPoint = start,
            EndPoint = end,
            GradientStops =
            {
                new GradientStop(Colors.White, a),
                new GradientStop(Colors.Transparent, Math.Max(a + 0.0001, b))
            }
        };
    }
}
