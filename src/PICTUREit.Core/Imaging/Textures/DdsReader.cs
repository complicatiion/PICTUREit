using System.Buffers.Binary;
using System.Numerics;

namespace PICTUREit.Core.Imaging.Textures;

/// <summary>DirectDraw Surface (.dds): DX9 header (FourCC, bit masks) and DX10 extension (DXGI formats, arrays, cube maps).</summary>
public static class DdsReader
{
    private const uint Magic = 0x20534444; // "DDS "

    public static bool IsDds(ReadOnlySpan<byte> data) => data.Length >= 128 && BinaryPrimitives.ReadUInt32LittleEndian(data) == Magic;

    public static TextureImage Read(byte[] bytes)
    {
        ReadOnlySpan<byte> d = bytes;
        if (!IsDds(d))
        {
            throw new ImageDecodeException("not-dds");
        }

        var height = (int)U32(d, 12);
        var width = (int)U32(d, 16);
        var depth = Math.Max(1, (int)U32(d, 24));
        var flags = U32(d, 8);
        TextureLimits.CheckSize(U32(d, 16), U32(d, 12));
        if (U32(d, 24) > TextureLimits.MaxLayers)
        {
            throw new ImageDecodeException("unsupported-size: depth");
        }

        var mipCount = TextureLimits.ClampMips((flags & 0x20000) != 0 ? Math.Max(1, (int)Math.Min(64, U32(d, 28))) : 1, width, height);
        var pfFlags = U32(d, 80);
        var fourCC = U32(d, 84);
        var bitCount = (int)U32(d, 88);
        uint rMask = U32(d, 92), gMask = U32(d, 96), bMask = U32(d, 100), aMask = U32(d, 104);
        var caps2 = U32(d, 112);
        var offset = 128;

        TextureFormat format;
        var layers = 1;
        var faces = 1;
        var shape = TextureShape.Texture2D;
        string? alphaMode = null;

        if ((caps2 & 0x200) != 0)
        {
            faces = 6;
            shape = TextureShape.Cube;
        }

        if ((caps2 & 0x200000) != 0 && depth > 1)
        {
            shape = TextureShape.Volume;
        }

        if ((pfFlags & 0x4) != 0 && fourCC == FourCC("DX10"))
        {
            if (d.Length < 148)
            {
                throw new ImageDecodeException("truncated");
            }

            var dxgi = (int)U32(d, 128);
            var dimension = U32(d, 132);
            var misc = U32(d, 136);
            var arraySize = U32(d, 140);
            if (arraySize > TextureLimits.MaxLayers)
            {
                throw new ImageDecodeException("unsupported-size: array");
            }

            layers = Math.Max(1, (int)arraySize);
            var misc2 = U32(d, 144);
            offset = 148;
            format = FromDxgi(dxgi) ?? throw new ImageDecodeException($"unsupported-format: DXGI {dxgi}");
            if ((misc & 0x4) != 0)
            {
                faces = 6;
                shape = layers > 1 ? TextureShape.CubeArray : TextureShape.Cube;
            }
            else if (dimension == 4 && depth > 1)
            {
                shape = TextureShape.Volume;
            }
            else if (layers > 1)
            {
                shape = TextureShape.Array;
            }

            alphaMode = (misc2 & 7) switch { 1 => "straight", 2 => "premultiplied", 3 => "opaque", 4 => "custom", _ => null };
        }
        else if ((pfFlags & 0x4) != 0)
        {
            format = FromFourCC(fourCC) ?? throw new ImageDecodeException("unsupported-format: " + FourCCText(fourCC));
            if (fourCC == FourCC("DXT2") || fourCC == FourCC("DXT4"))
            {
                alphaMode = "premultiplied";
            }
        }
        else
        {
            format = FromMasks(pfFlags, bitCount, rMask, gMask, bMask, aMask) ?? throw new ImageDecodeException("unsupported-format: masks");
        }

        if (shape == TextureShape.Volume)
        {
            layers = depth;
        }

        // Offsets of every surface: for each layer (and face) all mips; volumes store each mip's slices together.
        var surfaces = new Dictionary<(int Mip, int Layer, int Face), (long Offset, long Length)>();
        long pos = offset;
        if (shape == TextureShape.Volume)
        {
            for (var mip = 0; mip < mipCount; mip++)
            {
                var mw = TextureImage.MipSize(width, mip);
                var mh = TextureImage.MipSize(height, mip);
                var slices = Math.Max(1, depth >> mip);
                var size = format.DataSize(mw, mh);
                for (var s = 0; s < slices; s++)
                {
                    surfaces[(mip, s, 0)] = (pos, size);
                    pos += size;
                }
            }
        }
        else
        {
            for (var layer = 0; layer < layers; layer++)
            {
                for (var face = 0; face < faces; face++)
                {
                    for (var mip = 0; mip < mipCount; mip++)
                    {
                        var size = format.DataSize(TextureImage.MipSize(width, mip), TextureImage.MipSize(height, mip));
                        surfaces[(mip, layer, face)] = (pos, size);
                        pos += size;
                    }
                }
            }
        }

        // Files with a wrong mip count (common): keep only the mips that are fully present.
        var available = mipCount;
        while (available > 1 && surfaces[(available - 1, 0, 0)].Offset + surfaces[(available - 1, 0, 0)].Length > bytes.Length)
        {
            available--;
        }

        if (surfaces[(0, 0, 0)].Offset + surfaces[(0, 0, 0)].Length > bytes.Length)
        {
            throw new ImageDecodeException("truncated");
        }

        return new TextureImage((mip, layer, face) =>
        {
            if (!surfaces.TryGetValue((mip, layer, face), out var s) || s.Offset + s.Length > bytes.Length)
            {
                s = surfaces[(0, 0, 0)];
                mip = 0;
            }

            var memory = new ReadOnlyMemory<byte>(bytes, (int)s.Offset, (int)s.Length);
            return TextureImage.DecodeSurface(format, memory, TextureImage.MipSize(width, mip), TextureImage.MipSize(height, mip));
        })
        {
            Container = "DDS",
            Format = format,
            Width = width,
            Height = height,
            MipCount = available,
            Layers = layers,
            Faces = faces,
            Shape = shape,
            AlphaMode = alphaMode
        };
    }

    private static uint U32(ReadOnlySpan<byte> d, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(d[offset..]);

    private static uint FourCC(string s) => (uint)(s[0] | (s[1] << 8) | (s[2] << 16) | (s[3] << 24));

    private static string FourCCText(uint v) =>
        v < 256 ? v.ToString() : new string([(char)(v & 255), (char)((v >> 8) & 255), (char)((v >> 16) & 255), (char)(v >> 24)]).Trim('\0');

    private static TextureFormat? FromFourCC(uint fourCC)
    {
        var text = FourCCText(fourCC);
        return text switch
        {
            "DXT1" => TextureFormat.Bc1(false),
            "DXT2" or "DXT3" => TextureFormat.Bc2(false),
            "DXT4" or "DXT5" => TextureFormat.Bc3(false),
            "ATI1" or "BC4U" => TextureFormat.Bc4(false),
            "BC4S" => TextureFormat.Bc4(true),
            "ATI2" or "BC5U" => TextureFormat.Bc5(false),
            "BC5S" => TextureFormat.Bc5(true),
            "ETC1" => TextureFormat.Etc1(),
            "36" => TextureFormat.Rgba16,
            "111" => TextureFormat.R16F,
            "112" => TextureFormat.Rg16F,
            "113" => TextureFormat.Rgba16F,
            "114" => TextureFormat.R32F,
            "115" => TextureFormat.Rg32F,
            "116" => TextureFormat.Rgba32F,
            _ => null
        };
    }

    public static TextureFormat? FromDxgi(int dxgi) => dxgi switch
    {
        2 => TextureFormat.Rgba32F,
        6 => TextureFormat.Rgb32F,
        10 => TextureFormat.Rgba16F,
        11 => TextureFormat.Rgba16,
        16 => TextureFormat.Rg32F,
        24 => TextureFormat.R10G10B10A2,
        26 => TextureFormat.R11G11B10F,
        27 or 28 or 30 => TextureFormat.Rgba8,
        29 => TextureFormat.Rgba8Srgb,
        31 => TextureFormat.Rgba8Snorm,
        34 => TextureFormat.Rg16F,
        35 => TextureFormat.Rg16,
        41 => TextureFormat.R32F,
        48 or 49 or 50 => TextureFormat.Rg8,
        51 => TextureFormat.Rg8Snorm,
        54 => TextureFormat.R16F,
        56 => TextureFormat.R16,
        60 or 61 or 62 => TextureFormat.R8,
        63 => TextureFormat.R8Snorm,
        65 => TextureFormat.A8,
        67 => TextureFormat.Rgb9E5,
        70 or 71 => TextureFormat.Bc1(false),
        72 => TextureFormat.Bc1(true),
        73 or 74 => TextureFormat.Bc2(false),
        75 => TextureFormat.Bc2(true),
        76 or 77 => TextureFormat.Bc3(false),
        78 => TextureFormat.Bc3(true),
        79 or 80 => TextureFormat.Bc4(false),
        81 => TextureFormat.Bc4(true),
        82 or 83 => TextureFormat.Bc5(false),
        84 => TextureFormat.Bc5(true),
        85 => TextureFormat.B5G6R5,
        86 => TextureFormat.B5G5R5A1,
        87 or 90 => TextureFormat.Bgra8,
        88 or 92 => TextureFormat.Bgrx8,
        91 => TextureFormat.Bgra8Srgb,
        93 => TextureFormat.Bgrx8,
        94 or 95 => TextureFormat.Bc6H(false),
        96 => TextureFormat.Bc6H(true),
        97 or 98 => TextureFormat.Bc7(false),
        99 => TextureFormat.Bc7(true),
        115 => TextureFormat.B4G4R4A4,
        _ => null
    };

    /// <summary>Uncompressed DX9 formats described by bit masks (RGB, luminance, alpha).</summary>
    private static TextureFormat? FromMasks(uint flags, int bitCount, uint r, uint g, uint b, uint a)
    {
        if (bitCount is not (8 or 16 or 24 or 32))
        {
            return null;
        }

        var bytes = bitCount / 8;
        var hasAlpha = (flags & 0x1) != 0 || (flags & 0x2) != 0;
        var luminance = (flags & 0x20000) != 0;
        var alphaOnly = (flags & 0x2) != 0 && (flags & 0x40) == 0 && !luminance;
        if (!hasAlpha)
        {
            a = 0;
        }

        return new TextureFormat
        {
            Name = $"{(luminance ? "L" : alphaOnly ? "A" : "RGB")}{bitCount} (masks)",
            Family = luminance ? $"L{bitCount}" : alphaOnly ? "A8" : $"RGB{(a != 0 ? "A" : "")} {bitCount} bit",
            BytesPerBlock = bytes,
            HasAlpha = a != 0,
            Ldr = (blk, o) =>
            {
                uint v = 0;
                for (var i = 0; i < bytes; i++)
                {
                    v |= (uint)blk[i] << (8 * i);
                }

                if (alphaOnly)
                {
                    o[0] = o[1] = o[2] = 255;
                    o[3] = Channel(v, a);
                    return;
                }

                if (luminance)
                {
                    o[0] = o[1] = o[2] = Channel(v, r);
                }
                else
                {
                    o[0] = Channel(v, r);
                    o[1] = Channel(v, g);
                    o[2] = Channel(v, b);
                }

                o[3] = a != 0 ? Channel(v, a) : (byte)255;
            }
        };
    }

    private static byte Channel(uint value, uint mask)
    {
        if (mask == 0)
        {
            return 0;
        }

        var shift = BitOperations.TrailingZeroCount(mask);
        var max = mask >> shift;
        var v = (value & mask) >> shift;
        return (byte)((v * 255 + max / 2) / max);
    }
}
