using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace PICTUREit.Core.Imaging;

/// <summary>
/// Thumbnails on disk (WebP, %LocalAppData%\PICTUREit\Cache\thumbs). The key contains path, size and modification time, so a
/// changed file gets a new thumbnail. The folder is trimmed to the size limit (oldest first).
/// </summary>
public sealed class ThumbnailCache
{
    private readonly string _folder;
    private long _limitBytes;

    public ThumbnailCache(string folder, int limitMb)
    {
        _folder = folder;
        _limitBytes = Math.Max(0, limitMb) * 1024L * 1024L;
    }

    public bool Enabled => _limitBytes > 0;

    public int LimitMb
    {
        set => _limitBytes = Math.Max(0, value) * 1024L * 1024L;
    }

    public static string Key(string path, long length, DateTime modifiedUtc, int size)
    {
        var text = $"{path.ToUpperInvariant()}|{length}|{modifiedUtc.Ticks}|{size}";
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    private string FileFor(string key) => Path.Combine(_folder, key[..2], key + ".webp");

    public SKBitmap? TryGet(string key)
    {
        if (!Enabled)
        {
            return null;
        }

        var file = FileFor(key);
        try
        {
            if (!File.Exists(file))
            {
                return null;
            }

            using var data = SKData.Create(file);
            using var codec = data is null ? null : SKCodec.Create(data);
            if (codec is null)
            {
                return null;
            }

            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul, ImageDecoder.Srgb);
            var bitmap = new SKBitmap(info);
            if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
            {
                bitmap.Dispose();
                return null;
            }

            return bitmap;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("ThumbnailCache:69", caught);
            return null;
        }
    }

    public void Put(string key, SKBitmap thumbnail)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            var file = FileFor(key);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var image = SKImage.FromBitmap(thumbnail);
            using var data = image.Encode(SKEncodedImageFormat.Webp, 82);
            if (data is not null)
            {
                File.WriteAllBytes(file, data.ToArray());
            }
        }
        catch (Exception caught)
        {
            // The cache is optional.
            PICTUREit.Core.Diagnostics.Log.Debug("ThumbnailCache:93", caught);
        }
    }

    /// <summary>Deletes the oldest files until the folder is below 80 % of the limit.</summary>
    public long Trim()
    {
        try
        {
            if (!Directory.Exists(_folder))
            {
                return 0;
            }

            var files = new DirectoryInfo(_folder).EnumerateFiles("*.webp", SearchOption.AllDirectories)
                .Select(f => (File: f, f.Length, f.LastWriteTimeUtc)).ToList();
            var total = files.Sum(f => f.Length);
            if (total <= _limitBytes)
            {
                return total;
            }

            var target = (long)(_limitBytes * 0.8);
            foreach (var file in files.OrderBy(f => f.LastWriteTimeUtc))
            {
                if (total <= target)
                {
                    break;
                }

                try
                {
                    file.File.Delete();
                    total -= file.Length;
                }
                catch (IOException)
                {
                }
            }

            return total;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("ThumbnailCache:138", caught);
            return 0;
        }
    }

    public long SizeBytes()
    {
        try
        {
            return Directory.Exists(_folder)
                ? new DirectoryInfo(_folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
                : 0;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("ThumbnailCache:152", caught);
            return 0;
        }
    }

    public void Clear()
    {
        try
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, recursive: true);
            }
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("ThumbnailCache:166", caught);
        }
    }
}
