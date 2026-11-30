using PICTUREit.Core.Files;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Slideshow;

/// <summary>Receives the frames of the exported video (Media Foundation MP4 on Windows).</summary>
public interface IVideoSink : IDisposable
{
    /// <summary>One BGRA frame (top-down, 4 bytes per pixel, <c>width × 4</c> per row).</summary>
    void WriteFrame(ReadOnlySpan<byte> bgra, long frameIndex);

    void Finish();
}

/// <summary>Video export settings.</summary>
public sealed record SlideshowVideoOptions
{
    public int Width { get; init; } = 1920;

    public int Height { get; init; } = 1080;

    public int Fps { get; init; } = 30;

    /// <summary>Bits per second.</summary>
    public int Bitrate { get; init; } = 12_000_000;

    /// <summary>Bit rate for a size and quality (0 = standard, 1 = high, 2 = very high).</summary>
    public static int BitrateFor(int width, int height, int fps, int quality)
    {
        var bitsPerPixel = quality switch { 0 => 0.08, 1 => 0.14, _ => 0.22 };
        return (int)Math.Clamp(width * height * fps * bitsPerPixel, 2_000_000, 120_000_000);
    }
}

public static class SlideshowSources
{
    /// <summary>Supported pictures of a folder (sorted by name, optionally with subfolders).</summary>
    public static List<string> FromFolder(string folder, bool includeSubfolders)
    {
        var files = new List<string>();
        try
        {
            var enumeration = new EnumerationOptions { RecurseSubdirectories = includeSubfolders, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            files.AddRange(Directory.EnumerateFiles(folder, "*", enumeration).Where(SupportedFormats.IsImage));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Log.Warn("Slideshow folder: " + e.Message);
        }

        files.Sort(NaturalComparer.Instance);
        return files;
    }

    /// <summary>Only existing, supported files; shuffled when asked (stable for one seed).</summary>
    public static List<string> Prepare(IEnumerable<string> paths, bool shuffle, int seed = 0)
    {
        var list = paths.Where(p => File.Exists(p) && SupportedFormats.IsImage(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (shuffle)
        {
            var random = seed == 0 ? Random.Shared : new Random(seed);
            for (var i = list.Count - 1; i > 0; i--)
            {
                var j = random.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        return list;
    }
}

/// <summary>Renders the slideshow into a video sink, frame by frame (three pictures in memory at most).</summary>
public static class SlideshowVideo
{
    public static void Render(IReadOnlyList<string> files, SlideshowOptions options, SlideshowVideoOptions video, IVideoSink sink,
        IProgress<double>? progress = null, CancellationToken token = default)
    {
        if (files.Count == 0)
        {
            throw new ArgumentException("No pictures.", nameof(files));
        }

        options = options.Normalize();
        var w = video.Width & ~1;
        var h = video.Height & ~1;
        var timeline = new SlideTimeline(files.Count, options);
        var frames = timeline.FrameCount(video.Fps);
        var cache = new Dictionary<int, SlideImage>();
        var failed = new HashSet<int>();

        SlideImage Get(int i)
        {
            if (cache.TryGetValue(i, out var s))
            {
                return s;
            }

            try
            {
                s = SlideImage.Load(files[i], w, h, options.Background);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // A broken file becomes a black picture with its name, the video goes on.
                Diagnostics.Log.Warn($"Slideshow: {files[i]}: {e.Message}");
                failed.Add(i);
                s = new SlideImage { Image = new SKBitmap(1, 1), Name = Path.GetFileName(files[i]) };
            }

            cache[i] = s;
            return s;
        }

        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        for (var f = 0; f < frames; f++)
        {
            token.ThrowIfCancellationRequested();
            var frame = timeline.At((double)f / video.Fps);

            // Free pictures that are done.
            foreach (var key in cache.Keys.Where(k => k < frame.From).ToList())
            {
                cache[key].Dispose();
                cache.Remove(key);
            }

            SlideComposer.DrawFrame(canvas, w, h, frame, Get, options.KenBurns, options.ShowFileName);
            canvas.Flush();
            unsafe
            {
                sink.WriteFrame(new ReadOnlySpan<byte>((void*)bitmap.GetPixels(), bitmap.RowBytes * h), f);
            }

            progress?.Report((f + 1) / (double)frames);
        }

        sink.Finish();
        foreach (var s in cache.Values)
        {
            s.Dispose();
        }
    }
}
