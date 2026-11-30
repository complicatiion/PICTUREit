namespace PICTUREit.Core.Imaging.Textures;

/// <summary>
/// Sanity limits for the own decoders. Damaged or hostile headers must not lead to absurd allocations or endless loops:
/// sizes beyond these limits end in a clean <see cref="ImageDecodeException"/>.
/// </summary>
public static class TextureLimits
{
    /// <summary>Largest side (D3D12/Vulkan use 16384; 32768 leaves room for big atlases and panoramas).</summary>
    public const int MaxSide = 32768;

    /// <summary>Largest image: 256 megapixels (1 GB as RGBA8).</summary>
    public const long MaxPixels = 1L << 28;

    /// <summary>Most array layers / volume slices (D3D11 limit 2048).</summary>
    public const int MaxLayers = 2048;

    public static void CheckSize(long width, long height)
    {
        if (width < 1 || height < 1 || width > MaxSide || height > MaxSide || width * height > MaxPixels)
        {
            throw new ImageDecodeException($"unsupported-size: {width} × {height}");
        }
    }

    /// <summary>
    /// For run-length or otherwise compressed pixel data: a file can't describe far more pixels than it has bytes
    /// (runs give at most about 128 pixels per byte) – protects against tiny files with huge headers.
    /// </summary>
    public static void CheckCompressed(long width, long height, long dataBytes, int maxPixelsPerByte = 130)
    {
        CheckSize(width, height);
        if (width * height > Math.Max(65536, dataBytes * maxPixelsPerByte))
        {
            throw new ImageDecodeException("truncated");
        }
    }

    public static void CheckLayers(long layers, long faces, long depth)
    {
        if (layers < 1 || layers > MaxLayers || faces is < 1 or > 6 || depth < 0 || depth > MaxLayers)
        {
            throw new ImageDecodeException($"unsupported-size: {layers} layers, {faces} faces, depth {depth}");
        }
    }

    /// <summary>Mip count limited to what the size allows (1 + log2 of the larger side).</summary>
    public static int ClampMips(int mips, int width, int height)
    {
        var max = 1;
        for (var s = Math.Max(width, height); s > 1; s >>= 1)
        {
            max++;
        }

        return Math.Clamp(mips, 1, max);
    }
}
