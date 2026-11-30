using SkiaSharp;

namespace PICTUREit.Core.Imaging.Textures;

/// <summary>One decoded 2D image of a texture (a mip level of an array layer / cube face / volume slice).</summary>
public sealed class TextureSurface
{
    public required int Width { get; init; }

    public required int Height { get; init; }

    /// <summary>RGBA8 (straight alpha) for LDR surfaces.</summary>
    public byte[]? Rgba8 { get; init; }

    /// <summary>RGBA float (linear) for HDR surfaces.</summary>
    public float[]? RgbaF { get; init; }

    public bool IsHdr => RgbaF is not null;

    /// <summary>Raw pixel as RGBA float 0…1 (LDR) or linear float (HDR).</summary>
    public (float R, float G, float B, float A) Pixel(int x, int y)
    {
        var i = (y * Width + x) * 4;
        if (RgbaF is { } f)
        {
            return (f[i], f[i + 1], f[i + 2], f[i + 3]);
        }

        var b = Rgba8!;
        return (b[i] / 255f, b[i + 1] / 255f, b[i + 2] / 255f, b[i + 3] / 255f);
    }

    public (byte R, byte G, byte B, byte A)? Pixel8(int x, int y)
    {
        if (Rgba8 is null)
        {
            return null;
        }

        var i = (y * Width + x) * 4;
        return (Rgba8[i], Rgba8[i + 1], Rgba8[i + 2], Rgba8[i + 3]);
    }
}

/// <summary>Kind of texture.</summary>
public enum TextureShape
{
    Texture2D,
    Array,
    Cube,
    CubeArray,
    Volume
}

/// <summary>
/// A texture with mip levels, array layers, cube faces or volume slices (DDS, KTX, KTX2), or a single image from one of the
/// other own decoders (TGA, QOI …). Surfaces are decoded on first access.
/// </summary>
public sealed class TextureImage
{
    private readonly Func<int, int, int, TextureSurface> _decode;
    private readonly Dictionary<(int, int, int), TextureSurface> _cache = [];
    private readonly object _lock = new();

    public TextureImage(Func<int, int, int, TextureSurface> decode)
    {
        _decode = decode;
    }

    /// <summary>"DDS", "KTX", "KTX2", "TGA" …</summary>
    public required string Container { get; init; }

    public required TextureFormat Format { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public int MipCount { get; init; } = 1;

    /// <summary>Array layers (or volume depth for <see cref="TextureShape.Volume"/>).</summary>
    public int Layers { get; init; } = 1;

    /// <summary>6 for cube maps, otherwise 1.</summary>
    public int Faces { get; init; } = 1;

    public TextureShape Shape { get; init; } = TextureShape.Texture2D;

    /// <summary>Alpha mode from the file ("straight", "premultiplied", "opaque"), when stored.</summary>
    public string? AlphaMode { get; init; }

    /// <summary>Supercompression or container compression (KTX2 Zstandard …).</summary>
    public string? Supercompression { get; init; }

    public bool IsHdr => Format.Kind == PixelKind.Hdr;

    public static int MipSize(int size, int mip) => Math.Max(1, size >> mip);

    /// <summary>Surface of mip <paramref name="mip"/>, array layer/volume slice <paramref name="layer"/>, cube face <paramref name="face"/>.</summary>
    public TextureSurface Surface(int mip = 0, int layer = 0, int face = 0)
    {
        mip = Math.Clamp(mip, 0, MipCount - 1);
        layer = Math.Clamp(layer, 0, Layers - 1);
        face = Math.Clamp(face, 0, Faces - 1);
        lock (_lock)
        {
            if (_cache.TryGetValue((mip, layer, face), out var surface))
            {
                return surface;
            }
        }

        var decoded = _decode(mip, layer, face);
        lock (_lock)
        {
            _cache[(mip, layer, face)] = decoded;
        }

        return decoded;
    }

    /// <summary>Decodes <paramref name="data"/> (one 2D image in <paramref name="format"/>) into a surface.</summary>
    public static TextureSurface DecodeSurface(TextureFormat format, ReadOnlyMemory<byte> data, int width, int height)
    {
        var bw = format.BlockWidth;
        var bh = format.BlockHeight;
        if (format.Special is not null)
        {
            var output = new byte[width * height * 4];
            format.Special(data, width, height, output);
            return new TextureSurface { Width = width, Height = height, Rgba8 = output };
        }

        var blocksX = (width + bw - 1) / bw;
        var blocksY = (height + bh - 1) / bh;
        var needed = (long)blocksX * blocksY * format.BytesPerBlock;
        if (data.Length < needed)
        {
            throw new ImageDecodeException("truncated");
        }

        if (format.Kind == PixelKind.Hdr)
        {
            var output = new float[width * height * 4];
            Parallel.For(0, blocksY, by =>
            {
                var span = data.Span;
                Span<float> tmp = stackalloc float[bw * bh * 4];
                for (var bx = 0; bx < blocksX; bx++)
                {
                    var offset = ((long)by * blocksX + bx) * format.BytesPerBlock;
                    format.Hdr!(span.Slice((int)offset, format.BytesPerBlock), tmp);
                    Copy(tmp, output, bx * bw, by * bh, bw, bh, width, height);
                }
            });
            return new TextureSurface { Width = width, Height = height, RgbaF = output };
        }
        else
        {
            var output = new byte[width * height * 4];
            Parallel.For(0, blocksY, by =>
            {
                var span = data.Span;
                Span<byte> tmp = stackalloc byte[bw * bh * 4];
                for (var bx = 0; bx < blocksX; bx++)
                {
                    var offset = ((long)by * blocksX + bx) * format.BytesPerBlock;
                    format.Ldr!(span.Slice((int)offset, format.BytesPerBlock), tmp);
                    Copy(tmp, output, bx * bw, by * bh, bw, bh, width, height);
                }
            });
            return new TextureSurface { Width = width, Height = height, Rgba8 = output };
        }
    }

    private static void Copy<T>(ReadOnlySpan<T> block, T[] output, int x0, int y0, int bw, int bh, int width, int height)
    {
        for (var y = 0; y < bh; y++)
        {
            var py = y0 + y;
            if (py >= height)
            {
                break;
            }

            var count = Math.Min(bw, width - x0);
            block.Slice(y * bw * 4, count * 4).CopyTo(output.AsSpan((py * width + x0) * 4, count * 4));
        }
    }

    /// <summary>Display bitmap (premultiplied BGRA). HDR surfaces: linear → sRGB with exposure (EV) and clipping.</summary>
    public static unsafe SKBitmap ToBitmap(TextureSurface surface, float exposure = 0, bool ignoreAlpha = false)
    {
        var bitmap = BitmapOps.Create(surface.Width, surface.Height);
        var dst = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        var w = surface.Width;
        if (surface.RgbaF is { } f)
        {
            var gain = MathF.Pow(2, exposure);
            Span<byte> lut = new byte[4097];
            for (var i = 0; i <= 4096; i++)
            {
                lut[i] = (byte)Math.Round(LinearToSrgb(i / 4096f) * 255);
            }

            var table = lut.ToArray();
            Parallel.For(0, surface.Height, y =>
            {
                var row = dst + (long)y * rowBytes;
                for (var x = 0; x < w; x++)
                {
                    var i = (y * w + x) * 4;
                    var a = ignoreAlpha ? 1f : Math.Clamp(f[i + 3], 0, 1);
                    if (float.IsNaN(a))
                    {
                        a = 1;
                    }

                    for (var c = 0; c < 3; c++)
                    {
                        var v = f[i + c] * gain;
                        var idx = float.IsNaN(v) ? 0 : (int)(Math.Clamp(v, 0, 1) * 4096);
                        row[x * 4 + 2 - c] = (byte)(table[idx] * a + 0.5f);
                    }

                    row[x * 4 + 3] = (byte)(a * 255 + 0.5f);
                }
            });
        }
        else
        {
            var b = surface.Rgba8!;
            Parallel.For(0, surface.Height, y =>
            {
                var row = dst + (long)y * rowBytes;
                for (var x = 0; x < w; x++)
                {
                    var i = (y * w + x) * 4;
                    int a = ignoreAlpha ? 255 : b[i + 3];
                    row[x * 4] = (byte)((b[i + 2] * a + 127) / 255);
                    row[x * 4 + 1] = (byte)((b[i + 1] * a + 127) / 255);
                    row[x * 4 + 2] = (byte)((b[i] * a + 127) / 255);
                    row[x * 4 + 3] = (byte)a;
                }
            });
        }

        bitmap.NotifyPixelsChanged();
        return bitmap;
    }

    public static float LinearToSrgb(float v) => v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f;

    public static float SrgbToLinear(float v) => v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
}
