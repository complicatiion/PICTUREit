using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Slideshow;

/// <summary>A picture prepared for a frame size: fitted image plus the blurred fill behind it.</summary>
public sealed class SlideImage : IDisposable
{
    public required SKBitmap Image { get; init; }

    /// <summary>Small blurred cover of the frame (null with a black background).</summary>
    public SKBitmap? Fill { get; init; }

    public string Name { get; init; } = "";

    public void Dispose()
    {
        Image.Dispose();
        Fill?.Dispose();
    }

    /// <summary>Decodes a file for a frame of <paramref name="width"/> × <paramref name="height"/> (EXIF orientation applied).</summary>
    public static SlideImage Load(string path, int width, int height, SlideBackground background)
    {
        using var decoded = ImageDecoder.Decode(path, new DecodeOptions { MaxDimension = Math.Max(width, height), ReadMetadata = false });
        var source = decoded.Bitmap;
        var scale = Math.Min((double)width / source.Width, (double)height / source.Height);
        var w = Math.Max(1, (int)Math.Round(source.Width * scale));
        var h = Math.Max(1, (int)Math.Round(source.Height * scale));
        var image = w == source.Width && h == source.Height ? source.Copy() : BitmapOps.Resize(source, w, h);
        return new SlideImage { Image = image, Fill = background == SlideBackground.Blurred ? BlurredFill(source, width, height) : null, Name = Path.GetFileName(path) };
    }

    /// <summary>Cover-fitted, small, blurred and darkened copy (drawn stretched behind the picture).</summary>
    public static SKBitmap BlurredFill(SKBitmap source, int width, int height)
    {
        const int small = 96;
        var fw = width >= height ? small : Math.Max(8, small * width / height);
        var fh = width >= height ? Math.Max(8, small * height / width) : small;
        var fill = new SKBitmap(new SKImageInfo(fw, fh, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(fill);
        var scale = Math.Max((float)fw / source.Width, (float)fh / source.Height);
        var dw = source.Width * scale;
        var dh = source.Height * scale;
        using var paint = new SKPaint
        {
            FilterQuality = SKFilterQuality.Medium,
            ImageFilter = SKImageFilter.CreateBlur(fw / 24f, fw / 24f),
            ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(0, 0, 0, 110), SKBlendMode.SrcOver)
        };
        canvas.Clear(SKColors.Black);
        canvas.DrawBitmap(source, new SKRect((fw - dw) / 2, (fh - dh) / 2, (fw + dw) / 2, (fh + dh) / 2), paint);
        return fill;
    }
}

/// <summary>Draws slideshow frames with Skia (video export); same maths as the player.</summary>
public static class SlideComposer
{
    /// <summary>One picture with its look and Ken Burns transform.</summary>
    public static void DrawSlide(SKCanvas canvas, int width, int height, SlideImage slide, SlideLook look, (double Scale, double Dx, double Dy) kb)
    {
        if (look.Opacity <= 0.001)
        {
            return;
        }

        var opacity = (byte)Math.Round(255 * Math.Clamp(look.Opacity, 0, 1));
        var bounds = new SKRect(0, 0, width, height);

        // Opacity and wipe in frame coordinates (like the player's opacity mask), the picture moved and scaled inside.
        var layer = look.Wipe is not null || opacity < 255;
        using var layerPaint = new SKPaint { Color = SKColors.White.WithAlpha(opacity) };
        if (layer)
        {
            canvas.SaveLayer(bounds, layerPaint);
        }

        canvas.Save();
        canvas.Translate((float)(look.Dx * width), (float)(look.Dy * height));
        var scale = (float)(look.Scale * kb.Scale);
        canvas.Translate(width / 2f + (float)(kb.Dx * width), height / 2f + (float)(kb.Dy * height));
        canvas.Scale(scale);
        canvas.Translate(-width / 2f, -height / 2f);

        using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
        if (slide.Fill is { } fill)
        {
            canvas.DrawBitmap(fill, bounds, paint);
        }
        else
        {
            using var black = new SKPaint { Color = SKColors.Black };
            canvas.DrawRect(bounds, black);
        }

        var img = slide.Image;
        var x = (width - img.Width) / 2f;
        var y = (height - img.Height) / 2f;
        canvas.DrawBitmap(img, new SKRect(x, y, x + img.Width, y + img.Height), paint);
        canvas.Restore();

        if (look.Wipe is { } wipe)
        {
            // Keep the part the wipe has uncovered (soft edge): gradient in DstIn mode.
            var (p0, p1) = WipePoints(wipe, width, height);
            var a = (float)Math.Clamp(wipe.Position - wipe.Softness, -1, 2);
            var b = (float)Math.Clamp(wipe.Position, -1, 2);
            using var shader = SKShader.CreateLinearGradient(Lerp(p0, p1, a), Lerp(p0, p1, b), [SKColors.White, SKColors.Transparent], SKShaderTileMode.Clamp);
            using var mask = new SKPaint { Shader = shader, BlendMode = SKBlendMode.DstIn };
            canvas.DrawRect(bounds, mask);
        }

        if (layer)
        {
            canvas.Restore();
        }
    }

    private static SKPoint Lerp(SKPoint a, SKPoint b, float t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    /// <summary>Frame points where the wipe coordinate is 0 and 1.</summary>
    public static (SKPoint Start, SKPoint End) WipePoints(WipeMask m, int width, int height) =>
        m.DirX < 0 ? (new SKPoint(width, 0), new SKPoint(0, 0))
        : m.DirX > 0 ? (new SKPoint(0, 0), new SKPoint(width, 0))
        : m.DirY < 0 ? (new SKPoint(0, height), new SKPoint(0, 0))
        : (new SKPoint(0, 0), new SKPoint(0, height));

    /// <summary>A whole frame: black, the pictures of the moment, the flash, the file name.</summary>
    public static void DrawFrame(SKCanvas canvas, int width, int height, SlideFrame frame, Func<int, SlideImage> slide, bool kenBurns, bool showName)
    {
        canvas.Clear(SKColors.Black);
        var kbFrom = kenBurns ? TransitionMath.KenBurns(frame.From, frame.FromProgress) : (1d, 0d, 0d);
        if (frame.To is not { } to)
        {
            DrawSlide(canvas, width, height, slide(frame.From), SlideLook.Full with { Opacity = frame.Fade }, kbFrom);
        }
        else
        {
            var tf = TransitionMath.At(frame.Transition, frame.T);
            var kbTo = kenBurns ? TransitionMath.KenBurns(to, frame.ToProgress) : (1d, 0d, 0d);
            if (tf.ToOnTop)
            {
                DrawSlide(canvas, width, height, slide(frame.From), tf.From, kbFrom);
                DrawSlide(canvas, width, height, slide(to), tf.To, kbTo);
            }
            else
            {
                DrawSlide(canvas, width, height, slide(to), tf.To, kbTo);
                DrawSlide(canvas, width, height, slide(frame.From), tf.From, kbFrom);
            }

            if (tf.Flash > 0)
            {
                var c = tf.FlashWhite ? SKColors.White : SKColors.Black;
                canvas.DrawRect(new SKRect(0, 0, width, height), new SKPaint { Color = c.WithAlpha((byte)Math.Round(255 * Math.Clamp(tf.Flash, 0, 1))) });
            }
        }

        if (showName)
        {
            var name = slide(frame.To is { } t2 && frame.T >= 0.5 ? t2 : frame.From).Name;
            using var font = new SKFont(SKTypeface.Default, Math.Max(14, height / 40f));
            using var shadow = new SKPaint { Color = new SKColor(0, 0, 0, 160), IsAntialias = true };
            using var text = new SKPaint { Color = SKColors.White.WithAlpha((byte)(220 * frame.Fade)), IsAntialias = true };
            var x = height / 30f;
            var y = height - height / 30f;
            canvas.DrawText(name, x + 1.5f, y + 1.5f, font, shadow);
            canvas.DrawText(name, x, y, font, text);
        }
    }
}

/// <summary>What one moment of the video shows.</summary>
public readonly record struct SlideFrame(int From, int? To, double T, SlideTransition Transition, double FromProgress, double ToProgress, double Fade);

/// <summary>
/// Timeline of the exported video: fade in from black, each picture for <see cref="SlideshowOptions.Duration"/>, transitions
/// between them, fade out to black. Ken Burns runs over each picture's whole visible time.
/// </summary>
public sealed class SlideTimeline
{
    private readonly int _count;
    private readonly double _show;
    private readonly double _trans;
    private readonly double _edge;
    private readonly SlideTransition _kind;

    public SlideTimeline(int count, SlideshowOptions options)
    {
        options = options.Normalize();
        _count = Math.Max(1, count);
        _show = options.Duration;
        _trans = options.EffectiveTransition;
        _edge = options.TransitionsEnabled ? Math.Min(0.8, options.TransitionDuration) : 0;
        _kind = options.Transition;
    }

    public double Total => 2 * _edge + _count * _show + (_count - 1) * _trans;

    public int FrameCount(int fps) => Math.Max(1, (int)Math.Ceiling(Total * fps));

    public SlideFrame At(double time)
    {
        var span = _show + 2 * _trans;
        double Progress(int i, double localStart) => span <= 0 ? 0 : Math.Clamp((time - localStart) / span, 0, 1);
        double Start(int i) => _edge + i * (_show + _trans); // picture i fully visible from here

        var fade = _edge <= 0 ? 1 : Math.Clamp(Math.Min(time / _edge, (Total - time) / _edge), 0, 1);
        var t = time - _edge;
        if (t < 0)
        {
            return new SlideFrame(0, null, 0, _kind, Progress(0, Start(0) - _trans), 0, fade);
        }

        var step = _show + _trans;
        var i = Math.Min(_count - 1, (int)(t / step));
        var within = t - i * step;
        if (within <= _show || i >= _count - 1 || _trans <= 0)
        {
            return new SlideFrame(i, null, 0, _kind, Progress(i, Start(i) - _trans), 0, fade);
        }

        var tt = (within - _show) / _trans;
        return new SlideFrame(i, i + 1, tt, TransitionMath.Resolve(_kind, i + 1), Progress(i, Start(i) - _trans), Progress(i + 1, Start(i + 1) - _trans), fade);
    }
}
