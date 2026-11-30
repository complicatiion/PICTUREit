using SkiaSharp;

namespace PICTUREit.Core.Imaging;

/// <summary>Thumbnails for the gallery and the filmstrip: disk cache first, else a scaled decode (JPEG at 1/8 etc.).</summary>
public static class Thumbnails
{
    public static SKBitmap? Load(string path, int size, ThumbnailCache? cache, CancellationToken token)
    {
        string? key = null;
        if (cache is { Enabled: true })
        {
            try
            {
                var info = new FileInfo(path);
                key = ThumbnailCache.Key(info.FullName, info.Length, info.LastWriteTimeUtc, size);
                if (cache.TryGet(key) is { } cached)
                {
                    return cached;
                }
            }
            catch (IOException)
            {
            }
        }

        token.ThrowIfCancellationRequested();
        try
        {
            using var decoded = ImageDecoder.Decode(path, new DecodeOptions { MaxDimension = size, ReadMetadata = false }, token);
            var bitmap = Math.Max(decoded.Bitmap.Width, decoded.Bitmap.Height) > size
                ? BitmapOps.ResizeToFit(decoded.Bitmap, size)
                : decoded.Bitmap.Copy();
            if (key is not null)
            {
                cache!.Put(key, bitmap);
            }

            return bitmap;
        }
        catch (ImageDecodeException)
        {
            return null;
        }
    }
}
