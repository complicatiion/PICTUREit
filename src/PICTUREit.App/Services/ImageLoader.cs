using Avalonia.Media.Imaging;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Diagnostics;

namespace PICTUREit.App.Services;

/// <summary>What the viewer knows about the shown file (the pixels are only kept as display bitmap).</summary>
public sealed class ImageDetails
{
    public required string Path { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required string FormatName { get; init; }
    public long FileSize { get; init; }
    public DateTime Modified { get; init; }
    public DateTime Created { get; init; }
    public bool HasAlpha { get; init; }
    public int FrameCount { get; init; } = 1;
    public Orientation SourceOrientation { get; init; }
    public ImageMetadata Metadata { get; init; } = ImageMetadata.Empty;

    /// <summary>The display bitmap is smaller than the image (huge files, GPU texture limit).</summary>
    public bool IsReduced { get; init; }

    /// <summary>Mips, layers, faces and raw values (DDS, KTX, TGA, HDR …) for the analysis view.</summary>
    public PICTUREit.Core.Imaging.Textures.TextureImage? Texture { get; init; }
}

public sealed class LoadedImage
{
    public required Bitmap Bitmap { get; init; }
    public required ImageDetails Details { get; init; }
}

/// <summary>
/// Decodes images for the viewer in the background and keeps the current one plus its neighbors (preloading), so arrow keys
/// show the next picture instantly. Older entries are disposed.
/// </summary>
public sealed class ImageLoader
{
    /// <summary>Longest side of the display bitmap (GPU texture limit); larger images are shown reduced.</summary>
    public const int MaxDisplay = 16384;

    private readonly Dictionary<string, Task<LoadedImage?>> _tasks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LoadedImage> _ready = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _errors = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// At most two decodes at a time: holding an arrow key must not start one full decode per skipped picture in parallel
    /// (memory peaks, the wanted picture waits behind all of them).
    /// </summary>
    private readonly SemaphoreSlim _slots = new(2);

    /// <summary>Paths still wanted (current picture and its neighbours); a queued decode of anything else is skipped.</summary>
    private readonly HashSet<string> _wanted = new(StringComparer.OrdinalIgnoreCase);

    public string? LastError { get; private set; }

    /// <summary>Neighbours larger than this are not preloaded (a 100-megapixel TIFF would hold hundreds of MB for nothing).</summary>
    public const long PreloadMaxFileSize = 80L * 1024 * 1024;

    /// <summary>A new current picture: everything queued for the previous one is no longer needed.</summary>
    public void Focus(string path)
    {
        lock (_wanted)
        {
            _wanted.Clear();
            _wanted.Add(path);
        }
    }

    private bool IsWanted(string path)
    {
        lock (_wanted)
        {
            return _wanted.Contains(path);
        }
    }

    public Task<LoadedImage?> LoadAsync(string path)
    {
        lock (_wanted)
        {
            _wanted.Add(path);
        }

        if (_ready.TryGetValue(path, out var ready))
        {
            return Task.FromResult<LoadedImage?>(ready);
        }

        // A finished task without a picture (skipped, or failed) is not reused: this request decodes again.
        if (_tasks.TryGetValue(path, out var running) && !(running.IsCompleted && (!running.IsCompletedSuccessfully || running.Result is null)))
        {
            return running;
        }

        var task = Task.Run(async () =>
        {
            await _slots.WaitAsync().ConfigureAwait(false);
            try
            {
                // Skipped meanwhile (fast navigation): no decode at all.
                if (!IsWanted(path))
                {
                    PICTUREit.Core.Diagnostics.Log.Debug("Decode skipped (no longer needed): " + System.IO.Path.GetFileName(path));
                    return null;
                }

                return Decode(path);
            }
            finally
            {
                _slots.Release();
            }
        });
        _tasks[path] = task;
        task.ContinueWith(t =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _tasks.Remove(path);
                if (t.IsCompletedSuccessfully && t.Result is { } loaded)
                {
                    // Finished after the user moved on: free it right away instead of keeping it until the next navigation.
                    if (IsWanted(path))
                    {
                        _ready[path] = loaded;
                    }
                    else
                    {
                        loaded.Bitmap.Dispose();
                    }
                }
            });
        }, TaskScheduler.Default).Forget("image loader");
        return task;
    }

    public string? ErrorFor(string path) => _errors.GetValueOrDefault(path);

    private LoadedImage? Decode(string path)
    {
        try
        {
            using var decoded = ImageDecoder.Decode(path, new DecodeOptions { MaxDimension = MaxDisplay });
            var info = new FileInfo(path);
            var bitmap = BitmapConvert.ToAvalonia(decoded.Bitmap);
            lock (_errors)
            {
                _errors.Remove(path);
            }

            return new LoadedImage
            {
                Bitmap = bitmap,
                Details = new ImageDetails
                {
                    Path = path,
                    Width = decoded.Width,
                    Height = decoded.Height,
                    FormatName = decoded.FormatName,
                    FileSize = info.Length,
                    Modified = info.LastWriteTime,
                    Created = info.CreationTime,
                    HasAlpha = decoded.HasAlpha,
                    FrameCount = decoded.FrameCount,
                    SourceOrientation = decoded.SourceOrientation,
                    Metadata = decoded.Metadata,
                    IsReduced = decoded.IsReduced,
                    Texture = decoded.Texture
                }
            };
        }
        catch (Exception e)
        {
            lock (_errors)
            {
                _errors[path] = e is ImageDecodeException { Message: var m } ? m : e.Message;
            }

            return null;
        }
    }

    /// <summary>Keeps only the given paths (current and neighbors); disposes the rest.</summary>
    public void Retain(IReadOnlyCollection<string> keep, Bitmap? shown)
    {
        lock (_wanted)
        {
            _wanted.Clear();
            _wanted.UnionWith(keep);
        }

        foreach (var path in _ready.Keys.ToList())
        {
            if (keep.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var entry = _ready[path];
            _ready.Remove(path);
            if (!ReferenceEquals(entry.Bitmap, shown))
            {
                entry.Bitmap.Dispose();
            }
        }
    }

    /// <summary>Drops a file from the cache (after it was saved, rotated or deleted).</summary>
    public void Forget(string path, Bitmap? shown)
    {
        if (_ready.Remove(path, out var entry) && !ReferenceEquals(entry.Bitmap, shown))
        {
            entry.Bitmap.Dispose();
        }

        _errors.Remove(path);
    }
}
