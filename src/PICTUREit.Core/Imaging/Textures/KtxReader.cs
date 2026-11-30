using System.Buffers.Binary;
using System.IO.Compression;

namespace PICTUREit.Core.Imaging.Textures;

/// <summary>Khronos texture containers KTX 1.1 (.ktx) and KTX 2.0 (.ktx2, without BasisLZ/UASTC transcoding).</summary>
public static class KtxReader
{
    private static readonly byte[] Ktx1Id = [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x31, 0x31, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Ktx2Id = [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool IsKtx1(ReadOnlySpan<byte> d) => d.Length >= 64 && d[..12].SequenceEqual(Ktx1Id);

    public static bool IsKtx2(ReadOnlySpan<byte> d) => d.Length >= 80 && d[..12].SequenceEqual(Ktx2Id);

    // ---------------- KTX 1 ----------------

    public static TextureImage ReadKtx1(byte[] bytes)
    {
        ReadOnlySpan<byte> d = bytes;
        var bigEndian = BinaryPrimitives.ReadUInt32LittleEndian(d[12..]) != 0x04030201;
        uint U(int o) => bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(o)) : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(o));

        var glType = U(16);
        var glFormat = U(24);
        var internalFormat = U(28);
        var width = (int)U(36);
        var height = Math.Max(1, (int)U(40));
        var depth = (int)U(44);
        var arrayElements = (int)U(48);
        var faces = Math.Max(1, (int)U(52));
        TextureLimits.CheckSize(U(36), Math.Max(1, U(40)));
        TextureLimits.CheckLayers(Math.Max(1, U(48)), Math.Max(1, U(52)), U(44));
        var mips = TextureLimits.ClampMips((int)Math.Min(64, Math.Max(1, U(56))), width, height);
        var kvBytes = (int)U(60);
        if (kvBytes < 0 || 64L + kvBytes > bytes.Length)
        {
            throw new ImageDecodeException("truncated");
        }
        var format = FromGl(internalFormat, glFormat, glType) ?? throw new ImageDecodeException($"unsupported-format: GL 0x{internalFormat:X4}");
        if (bigEndian && format.BytesPerBlock > 1 && !format.Compressed)
        {
            throw new ImageDecodeException("unsupported-format: big-endian");
        }

        var layers = Math.Max(1, arrayElements);
        var slices = Math.Max(1, depth);
        var surfaces = new Dictionary<(int, int, int), (long, long)>();
        long pos = 64 + kvBytes;
        for (var mip = 0; mip < mips && pos + 4 <= bytes.Length; mip++)
        {
            var imageSize = U((int)pos);
            pos += 4;
            var mw = TextureImage.MipSize(width, mip);
            var mh = TextureImage.MipSize(height, mip);
            var faceSize = format.DataSize(mw, mh);
            var mipSlices = depth > 1 ? Math.Max(1, slices >> mip) : 1;
            for (var layer = 0; layer < layers; layer++)
            {
                for (var face = 0; face < faces; face++)
                {
                    for (var s = 0; s < mipSlices; s++)
                    {
                        surfaces[(mip, depth > 1 ? s : layer, face)] = (pos, faceSize);
                        pos += faceSize;
                    }

                    if (faces == 6)
                    {
                        pos = Align(pos, 4);
                    }
                }
            }

            _ = imageSize;
            pos = Align(pos, 4);
        }

        var available = Enumerable.Range(0, mips).Count(m => surfaces.TryGetValue((m, 0, 0), out var s) && s.Item1 + s.Item2 <= bytes.Length);
        if (available == 0)
        {
            throw new ImageDecodeException("truncated");
        }

        return Build("KTX", bytes, format, width, height, available, depth > 1 ? slices : layers, faces,
            depth > 1 ? TextureShape.Volume : Shape(layers, faces), surfaces, null);
    }

    private static long Align(long v, int a) => (v + a - 1) / a * a;

    private static TextureShape Shape(int layers, int faces) =>
        faces == 6 ? layers > 1 ? TextureShape.CubeArray : TextureShape.Cube : layers > 1 ? TextureShape.Array : TextureShape.Texture2D;

    private static int LevelBytes(TextureFormat format, int level, int width, int height, int depth, int layers, int faces)
    {
        var size = format.DataSize(TextureImage.MipSize(width, level), TextureImage.MipSize(height, level))
                   * (long)Math.Max(1, depth >> level) * layers * faces;
        if (size > int.MaxValue / 2)
        {
            throw new ImageDecodeException("unsupported-size");
        }

        return (int)size;
    }

    private static TextureImage Build(string container, byte[] bytes, TextureFormat format, int width, int height, int mips, int layers, int faces,
        TextureShape shape, Dictionary<(int, int, int), (long Offset, long Length)> surfaces, string? supercompression) =>
        new((mip, layer, face) =>
        {
            if (!surfaces.TryGetValue((mip, layer, face), out var s))
            {
                s = surfaces[(0, 0, 0)];
                mip = 0;
            }

            return TextureImage.DecodeSurface(format, new ReadOnlyMemory<byte>(bytes, (int)s.Offset, (int)s.Length),
                TextureImage.MipSize(width, mip), TextureImage.MipSize(height, mip));
        })
        {
            Container = container,
            Format = format,
            Width = width,
            Height = height,
            MipCount = mips,
            Layers = layers,
            Faces = faces,
            Shape = shape,
            Supercompression = supercompression
        };

    private static TextureFormat? FromGl(uint internalFormat, uint glFormat, uint glType)
    {
        switch (internalFormat)
        {
            case 0x83F0: case 0x83F1: return TextureFormat.Bc1(false);
            case 0x8C4C: case 0x8C4D: return TextureFormat.Bc1(true);
            case 0x83F2: return TextureFormat.Bc2(false);
            case 0x8C4E: return TextureFormat.Bc2(true);
            case 0x83F3: return TextureFormat.Bc3(false);
            case 0x8C4F: return TextureFormat.Bc3(true);
            case 0x8DBB: return TextureFormat.Bc4(false);
            case 0x8DBC: return TextureFormat.Bc4(true);
            case 0x8DBD: return TextureFormat.Bc5(false);
            case 0x8DBE: return TextureFormat.Bc5(true);
            case 0x8E8C: return TextureFormat.Bc7(false);
            case 0x8E8D: return TextureFormat.Bc7(true);
            case 0x8E8E: return TextureFormat.Bc6H(true);
            case 0x8E8F: return TextureFormat.Bc6H(false);
            case 0x8D64: return TextureFormat.Etc1();
            case 0x9274: return TextureFormat.Etc2Rgb(false);
            case 0x9275: return TextureFormat.Etc2Rgb(true);
            case 0x9276: return TextureFormat.Etc2RgbA1(false);
            case 0x9277: return TextureFormat.Etc2RgbA1(true);
            case 0x9278: return TextureFormat.Etc2Rgba(false);
            case 0x9279: return TextureFormat.Etc2Rgba(true);
            case 0x9270: return TextureFormat.EacR11(false);
            case 0x9271: return TextureFormat.EacR11(true);
            case 0x9272: return TextureFormat.EacRg11(false);
            case 0x9273: return TextureFormat.EacRg11(true);
            case 0x8C00: return TextureFormat.Pvrtc(false, false, false);
            case 0x8C01: return TextureFormat.Pvrtc(true, false, false);
            case 0x8C02: return TextureFormat.Pvrtc(false, false, true);
            case 0x8C03: return TextureFormat.Pvrtc(true, false, true);
            case 0x8A54: return TextureFormat.Pvrtc(true, true, false);
            case 0x8A55: return TextureFormat.Pvrtc(false, true, false);
            case 0x8A56: return TextureFormat.Pvrtc(true, true, true);
            case 0x8A57: return TextureFormat.Pvrtc(false, true, true);
        }

        if (internalFormat is >= 0x93B0 and <= 0x93BD)
        {
            var (w, h) = AstcSizes[internalFormat - 0x93B0];
            return TextureFormat.Astc(w, h, false);
        }

        if (internalFormat is >= 0x93D0 and <= 0x93DD)
        {
            var (w, h) = AstcSizes[internalFormat - 0x93D0];
            return TextureFormat.Astc(w, h, true);
        }

        // Uncompressed: decide by format + type.
        const uint ubyte = 0x1401, ushortT = 0x1403, half = 0x140B, floatT = 0x1406;
        return (glFormat, glType) switch
        {
            (0x1908, ubyte) => internalFormat == 0x8C43 ? TextureFormat.Rgba8Srgb : TextureFormat.Rgba8,
            (0x80E1, ubyte) => TextureFormat.Bgra8,
            (0x1907, ubyte) => TextureFormat.Rgb8,
            (0x80E0, ubyte) => TextureFormat.Bgr8,
            (0x1903, ubyte) or (0x1909, ubyte) => TextureFormat.R8,
            (0x8227, ubyte) => TextureFormat.Rg8,
            (0x190A, ubyte) => TextureFormat.La8,
            (0x1906, ubyte) => TextureFormat.A8,
            (0x1908, ushortT) => TextureFormat.Rgba16,
            (0x1903, ushortT) => TextureFormat.R16,
            (0x8227, ushortT) => TextureFormat.Rg16,
            (0x1908, half) => TextureFormat.Rgba16F,
            (0x8227, half) => TextureFormat.Rg16F,
            (0x1903, half) => TextureFormat.R16F,
            (0x1908, floatT) => TextureFormat.Rgba32F,
            (0x1907, floatT) => TextureFormat.Rgb32F,
            (0x8227, floatT) => TextureFormat.Rg32F,
            (0x1903, floatT) => TextureFormat.R32F,
            (0x1907, 0x8363) => TextureFormat.B5G6R5,
            (0x1907, 0x8C3B) => TextureFormat.R11G11B10F,
            (0x1907, 0x8C3E) => TextureFormat.Rgb9E5,
            _ => null
        };
    }

    private static readonly (int, int)[] AstcSizes =
        [(4, 4), (5, 4), (5, 5), (6, 5), (6, 6), (8, 5), (8, 6), (8, 8), (10, 5), (10, 6), (10, 8), (10, 10), (12, 10), (12, 12)];

    // ---------------- KTX 2 ----------------

    public static TextureImage ReadKtx2(byte[] bytes)
    {
        ReadOnlySpan<byte> d = bytes;
        uint U(int o) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(o));
        var vkFormat = (int)U(12);
        var width = (int)U(20);
        var height = Math.Max(1, (int)U(24));
        var depth = (int)U(28);
        var layerCount = Math.Max(1, (int)U(32));
        var faces = Math.Max(1, (int)U(36));
        TextureLimits.CheckSize(U(20), Math.Max(1, U(24)));
        TextureLimits.CheckLayers(Math.Max(1, U(32)), Math.Max(1, U(36)), U(28));
        var levels = TextureLimits.ClampMips((int)Math.Min(64, Math.Max(1, U(40))), width, height);
        if (80L + levels * 24L > bytes.Length)
        {
            throw new ImageDecodeException("truncated");
        }

        var scheme = (int)U(44);
        if (scheme == 1 || vkFormat == 0)
        {
            throw new ImageDecodeException("unsupported-format: Basis Universal");
        }

        var format = FromVk(vkFormat) ?? throw new ImageDecodeException($"unsupported-format: VkFormat {vkFormat}");
        var slices = Math.Max(1, depth);
        var surfaces = new Dictionary<(int, int, int), (long, long)>();
        byte[] data = bytes;
        string? supercompression = scheme switch { 2 => "Zstandard", 3 => "zlib", _ => null };
        if (scheme is 2 or 3)
        {
            // Inflate every level into one buffer and record the offsets in that buffer.
            using var output = new MemoryStream();
            var offsets = new long[levels];
            for (var level = 0; level < levels; level++)
            {
                var entry = 80 + level * 24;
                var offset = (long)BinaryPrimitives.ReadUInt64LittleEndian(d[entry..]);
                var length = (long)BinaryPrimitives.ReadUInt64LittleEndian(d[(entry + 8)..]);
                offsets[level] = output.Position;
                if (offset < 0 || length < 0 || offset + length > bytes.Length)
                {
                    throw new ImageDecodeException("truncated");
                }

                var compressed = bytes.AsSpan((int)offset, (int)length);
                // Never inflate more than the level can hold (protects against decompression bombs).
                var expected = LevelBytes(format, level, width, height, depth, layerCount, faces);
                var target = new byte[expected];
                int written;
                if (scheme == 2)
                {
                    using var zstd = new ZstdSharp.Decompressor();
                    written = zstd.Unwrap(compressed, target);
                }
                else
                {
                    using var source = new MemoryStream(compressed.ToArray());
                    using var z = new ZLibStream(source, CompressionMode.Decompress);
                    written = 0;
                    int n;
                    while (written < target.Length && (n = z.Read(target, written, target.Length - written)) > 0)
                    {
                        written += n;
                    }
                }

                output.Write(target, 0, written);
            }

            data = output.ToArray();
            for (var level = 0; level < levels; level++)
            {
                AddLevel(surfaces, format, level, offsets[level], width, height, depth, layerCount, faces);
            }
        }
        else
        {
            for (var level = 0; level < levels; level++)
            {
                var entry = 80 + level * 24;
                AddLevel(surfaces, format, level, (long)BinaryPrimitives.ReadUInt64LittleEndian(d[entry..]), width, height, depth, layerCount, faces);
            }
        }

        return Build("KTX2", data, format, width, height, levels, depth > 1 ? slices : layerCount, faces,
            depth > 1 ? TextureShape.Volume : Shape(layerCount, faces), surfaces, supercompression);
    }

    private static void AddLevel(Dictionary<(int, int, int), (long, long)> surfaces, TextureFormat format, int level, long offset,
        int width, int height, int depth, int layers, int faces)
    {
        var size = format.DataSize(TextureImage.MipSize(width, level), TextureImage.MipSize(height, level));
        var slices = depth > 1 ? Math.Max(1, depth >> level) : 1;
        var pos = offset;
        for (var layer = 0; layer < layers; layer++)
        {
            for (var face = 0; face < faces; face++)
            {
                for (var s = 0; s < slices; s++)
                {
                    surfaces[(level, depth > 1 ? s : layer, face)] = (pos, size);
                    pos += size;
                }
            }
        }
    }

    private static TextureFormat? FromVk(int vk)
    {
        if (vk is >= 157 and <= 184)
        {
            var (w, h) = AstcSizes[(vk - 157) / 2];
            return TextureFormat.Astc(w, h, (vk - 157) % 2 == 1);
        }

        return vk switch
        {
            9 => TextureFormat.R8,
            14 => TextureFormat.R8Snorm,
            16 => TextureFormat.Rg8,
            21 => TextureFormat.Rg8Snorm,
            23 or 29 => TextureFormat.Rgb8,
            30 or 36 => TextureFormat.Bgr8,
            37 => TextureFormat.Rgba8,
            38 => TextureFormat.Rgba8Snorm,
            43 => TextureFormat.Rgba8Srgb,
            44 => TextureFormat.Bgra8,
            50 => TextureFormat.Bgra8Srgb,
            70 => TextureFormat.R16,
            76 => TextureFormat.R16F,
            77 => TextureFormat.Rg16,
            83 => TextureFormat.Rg16F,
            91 => TextureFormat.Rgba16,
            97 => TextureFormat.Rgba16F,
            100 => TextureFormat.R32F,
            103 => TextureFormat.Rg32F,
            106 => TextureFormat.Rgb32F,
            109 => TextureFormat.Rgba32F,
            122 => TextureFormat.R11G11B10F,
            123 => TextureFormat.Rgb9E5,
            131 or 133 => TextureFormat.Bc1(false),
            132 or 134 => TextureFormat.Bc1(true),
            135 => TextureFormat.Bc2(false),
            136 => TextureFormat.Bc2(true),
            137 => TextureFormat.Bc3(false),
            138 => TextureFormat.Bc3(true),
            139 => TextureFormat.Bc4(false),
            140 => TextureFormat.Bc4(true),
            141 => TextureFormat.Bc5(false),
            142 => TextureFormat.Bc5(true),
            143 => TextureFormat.Bc6H(false),
            144 => TextureFormat.Bc6H(true),
            145 => TextureFormat.Bc7(false),
            146 => TextureFormat.Bc7(true),
            147 => TextureFormat.Etc2Rgb(false),
            148 => TextureFormat.Etc2Rgb(true),
            149 => TextureFormat.Etc2RgbA1(false),
            150 => TextureFormat.Etc2RgbA1(true),
            151 => TextureFormat.Etc2Rgba(false),
            152 => TextureFormat.Etc2Rgba(true),
            153 => TextureFormat.EacR11(false),
            154 => TextureFormat.EacR11(true),
            155 => TextureFormat.EacRg11(false),
            156 => TextureFormat.EacRg11(true),
            1000054000 => TextureFormat.Pvrtc(true, false, true),
            1000054001 => TextureFormat.Pvrtc(false, false, true),
            1000054004 => TextureFormat.Pvrtc(true, true, true),
            1000054005 => TextureFormat.Pvrtc(false, true, true),
            _ => null
        };
    }
}
