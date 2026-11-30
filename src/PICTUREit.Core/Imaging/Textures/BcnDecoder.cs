using System.Buffers.Binary;

namespace PICTUREit.Core.Imaging.Textures;

/// <summary>
/// Block-compression decoders BC1–BC7 (DXT1–5, ATI1/2, BPTC). Written from the public Direct3D 10/11 format
/// specification. LDR formats write RGBA8 (16 pixels, row-major), BC6H writes RGBA float.
/// </summary>
public static class BcnDecoder
{
    // ---------------- BC1 / BC2 / BC3 ----------------

    /// <summary>BC1 colour block. <paramref name="allowTransparency"/> = false for the colour part of BC2/BC3 (always 4-colour mode).</summary>
    public static void DecodeBc1(ReadOnlySpan<byte> block, Span<byte> rgba, bool allowTransparency = true)
    {
        var c0 = BinaryPrimitives.ReadUInt16LittleEndian(block);
        var c1 = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
        var indices = BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
        Span<byte> pal = stackalloc byte[16];
        Expand565(c0, pal[..4]);
        Expand565(c1, pal.Slice(4, 4));
        if (c0 > c1 || !allowTransparency)
        {
            for (var ch = 0; ch < 3; ch++)
            {
                pal[8 + ch] = (byte)((2 * pal[ch] + pal[4 + ch] + 1) / 3);
                pal[12 + ch] = (byte)((pal[ch] + 2 * pal[4 + ch] + 1) / 3);
            }

            pal[11] = 255;
            pal[15] = 255;
        }
        else
        {
            for (var ch = 0; ch < 3; ch++)
            {
                pal[8 + ch] = (byte)((pal[ch] + pal[4 + ch] + 1) / 2);
                pal[12 + ch] = 0;
            }

            pal[11] = 255;
            pal[15] = 0;
        }

        for (var i = 0; i < 16; i++)
        {
            var idx = (int)((indices >> (2 * i)) & 3);
            pal.Slice(idx * 4, 4).CopyTo(rgba.Slice(i * 4, 4));
        }
    }

    private static void Expand565(ushort c, Span<byte> o)
    {
        var r = (c >> 11) & 31;
        var g = (c >> 5) & 63;
        var b = c & 31;
        o[0] = (byte)((r << 3) | (r >> 2));
        o[1] = (byte)((g << 2) | (g >> 4));
        o[2] = (byte)((b << 3) | (b >> 2));
        o[3] = 255;
    }

    public static void DecodeBc2(ReadOnlySpan<byte> block, Span<byte> rgba)
    {
        DecodeBc1(block[8..], rgba, allowTransparency: false);
        var alpha = BinaryPrimitives.ReadUInt64LittleEndian(block);
        for (var i = 0; i < 16; i++)
        {
            var a = (int)((alpha >> (4 * i)) & 15);
            rgba[i * 4 + 3] = (byte)(a * 17);
        }
    }

    public static void DecodeBc3(ReadOnlySpan<byte> block, Span<byte> rgba)
    {
        DecodeBc1(block[8..], rgba, allowTransparency: false);
        Span<byte> a = stackalloc byte[16];
        DecodeBc4Unorm(block, a);
        for (var i = 0; i < 16; i++)
        {
            rgba[i * 4 + 3] = a[i];
        }
    }

    // ---------------- BC4 / BC5 ----------------

    /// <summary>One BC4 channel (16 values).</summary>
    public static void DecodeBc4Unorm(ReadOnlySpan<byte> block, Span<byte> values)
    {
        int r0 = block[0], r1 = block[1];
        Span<int> pal = stackalloc int[8];
        pal[0] = r0;
        pal[1] = r1;
        if (r0 > r1)
        {
            for (var i = 1; i < 7; i++)
            {
                pal[i + 1] = ((7 - i) * r0 + i * r1 + 3) / 7;
            }
        }
        else
        {
            for (var i = 1; i < 5; i++)
            {
                pal[i + 1] = ((5 - i) * r0 + i * r1 + 2) / 5;
            }

            pal[6] = 0;
            pal[7] = 255;
        }

        var bits = ReadUInt48(block[2..]);
        for (var i = 0; i < 16; i++)
        {
            values[i] = (byte)pal[(int)((bits >> (3 * i)) & 7)];
        }
    }

    /// <summary>Signed BC4 channel, mapped to 0–255 (−1 → 0, 0 → 128, 1 → 255).</summary>
    public static void DecodeBc4Snorm(ReadOnlySpan<byte> block, Span<byte> values)
    {
        int r0 = Math.Max((sbyte)block[0], (sbyte)-127), r1 = Math.Max((sbyte)block[1], (sbyte)-127);
        Span<float> pal = stackalloc float[8];
        pal[0] = r0;
        pal[1] = r1;
        if (r0 > r1)
        {
            for (var i = 1; i < 7; i++)
            {
                pal[i + 1] = ((7 - i) * r0 + i * r1) / 7f;
            }
        }
        else
        {
            for (var i = 1; i < 5; i++)
            {
                pal[i + 1] = ((5 - i) * r0 + i * r1) / 5f;
            }

            pal[6] = -127;
            pal[7] = 127;
        }

        var bits = ReadUInt48(block[2..]);
        for (var i = 0; i < 16; i++)
        {
            var v = pal[(int)((bits >> (3 * i)) & 7)] / 127f;
            values[i] = (byte)Math.Clamp(MathF.Round((v * 0.5f + 0.5f) * 255f), 0, 255);
        }
    }

    public static void DecodeBc4(ReadOnlySpan<byte> block, Span<byte> rgba, bool signed)
    {
        Span<byte> r = stackalloc byte[16];
        if (signed)
        {
            DecodeBc4Snorm(block, r);
        }
        else
        {
            DecodeBc4Unorm(block, r);
        }

        for (var i = 0; i < 16; i++)
        {
            rgba[i * 4] = r[i];
            rgba[i * 4 + 1] = r[i];
            rgba[i * 4 + 2] = r[i];
            rgba[i * 4 + 3] = 255;
        }
    }

    /// <summary>BC5: red and green; blue is 0 (use the normal-map view to reconstruct Z).</summary>
    public static void DecodeBc5(ReadOnlySpan<byte> block, Span<byte> rgba, bool signed)
    {
        Span<byte> r = stackalloc byte[16];
        Span<byte> g = stackalloc byte[16];
        if (signed)
        {
            DecodeBc4Snorm(block, r);
            DecodeBc4Snorm(block[8..], g);
        }
        else
        {
            DecodeBc4Unorm(block, r);
            DecodeBc4Unorm(block[8..], g);
        }

        for (var i = 0; i < 16; i++)
        {
            rgba[i * 4] = r[i];
            rgba[i * 4 + 1] = g[i];
            rgba[i * 4 + 2] = 0;
            rgba[i * 4 + 3] = 255;
        }
    }

    private static ulong ReadUInt48(ReadOnlySpan<byte> b) =>
        b[0] | ((ulong)b[1] << 8) | ((ulong)b[2] << 16) | ((ulong)b[3] << 24) | ((ulong)b[4] << 32) | ((ulong)b[5] << 40);

    // ---------------- shared BPTC tables ----------------

    internal static readonly ushort[] Partition2 =
    [
        0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
        0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
        0xAAAA, 0xF0F0, 0x5A5A, 0x33CC, 0x3C3C, 0x55AA, 0x9696, 0xA55A, 0x73CE, 0x13C8, 0x324C, 0x3BDC, 0x6996, 0xC33C, 0x9966, 0x0660,
        0x0272, 0x04E4, 0x4E40, 0x2720, 0xC936, 0x936C, 0x39C6, 0x639C, 0x9336, 0x9CC6, 0x817E, 0xE718, 0xCCF0, 0x0FCC, 0x7744, 0xEE22
    ];

    internal static readonly byte[] Partition3 = Flatten(
    [
        [0,0,1,1,0,0,1,1,0,2,2,1,2,2,2,2], [0,0,0,1,0,0,1,1,2,2,1,1,2,2,2,1], [0,0,0,0,2,0,0,1,2,2,1,1,2,2,1,1], [0,2,2,2,0,0,2,2,0,0,1,1,0,1,1,1],
        [0,0,0,0,0,0,0,0,1,1,2,2,1,1,2,2], [0,0,1,1,0,0,1,1,0,0,2,2,0,0,2,2], [0,0,2,2,0,0,2,2,1,1,1,1,1,1,1,1], [0,0,1,1,0,0,1,1,2,2,1,1,2,2,1,1],
        [0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2], [0,0,0,0,1,1,1,1,1,1,1,1,2,2,2,2], [0,0,0,0,1,1,1,1,2,2,2,2,2,2,2,2], [0,0,1,2,0,0,1,2,0,0,1,2,0,0,1,2],
        [0,1,1,2,0,1,1,2,0,1,1,2,0,1,1,2], [0,1,2,2,0,1,2,2,0,1,2,2,0,1,2,2], [0,0,1,1,0,1,1,2,1,1,2,2,1,2,2,2], [0,0,1,1,2,0,0,1,2,2,0,0,2,2,2,0],
        [0,0,0,1,0,0,1,1,0,1,1,2,1,1,2,2], [0,1,1,1,0,0,1,1,2,0,0,1,2,2,0,0], [0,0,0,0,1,1,2,2,1,1,2,2,1,1,2,2], [0,0,2,2,0,0,2,2,0,0,2,2,1,1,1,1],
        [0,1,1,1,0,1,1,1,0,2,2,2,0,2,2,2], [0,0,0,1,0,0,0,1,2,2,2,1,2,2,2,1], [0,0,0,0,0,0,1,1,0,1,2,2,0,1,2,2], [0,0,0,0,1,1,0,0,2,2,1,0,2,2,1,0],
        [0,1,2,2,0,1,2,2,0,0,1,1,0,0,0,0], [0,0,1,2,0,0,1,2,1,1,2,2,2,2,2,2], [0,1,1,0,1,2,2,1,1,2,2,1,0,1,1,0], [0,0,0,0,0,1,1,0,1,2,2,1,1,2,2,1],
        [0,0,2,2,1,1,0,2,1,1,0,2,0,0,2,2], [0,1,1,0,0,1,1,0,2,0,0,2,2,2,2,2], [0,0,1,1,0,1,2,2,0,1,2,2,0,0,1,1], [0,0,0,0,2,0,0,0,2,2,1,1,2,2,2,1],
        [0,0,0,0,0,0,0,2,1,1,2,2,1,2,2,2], [0,2,2,2,0,0,2,2,0,0,1,2,0,0,1,1], [0,0,1,1,0,0,1,2,0,0,2,2,0,2,2,2], [0,1,2,0,0,1,2,0,0,1,2,0,0,1,2,0],
        [0,0,0,0,1,1,1,1,2,2,2,2,0,0,0,0], [0,1,2,0,1,2,0,1,2,0,1,2,0,1,2,0], [0,1,2,0,2,0,1,2,1,2,0,1,0,1,2,0], [0,0,1,1,2,2,0,0,1,1,2,2,0,0,1,1],
        [0,0,1,1,1,1,2,2,2,2,0,0,0,0,1,1], [0,1,0,1,0,1,0,1,2,2,2,2,2,2,2,2], [0,0,0,0,0,0,0,0,2,1,2,1,2,1,2,1], [0,0,2,2,1,1,2,2,0,0,2,2,1,1,2,2],
        [0,0,2,2,0,0,1,1,0,0,2,2,0,0,1,1], [0,2,2,0,1,2,2,1,0,2,2,0,1,2,2,1], [0,1,0,1,2,2,2,2,2,2,2,2,0,1,0,1], [0,0,0,0,2,1,2,1,2,1,2,1,2,1,2,1],
        [0,1,0,1,0,1,0,1,0,1,0,1,2,2,2,2], [0,2,2,2,0,1,1,1,0,2,2,2,0,1,1,1], [0,0,0,2,1,1,1,2,0,0,0,2,1,1,1,2], [0,0,0,0,2,1,1,2,2,1,1,2,2,1,1,2],
        [0,2,2,2,0,1,1,1,0,1,1,1,0,2,2,2], [0,0,0,2,1,1,1,2,1,1,1,2,0,0,0,2], [0,1,1,0,0,1,1,0,0,1,1,0,2,2,2,2], [0,0,0,0,0,0,0,0,2,1,1,2,2,1,1,2],
        [0,1,1,0,0,1,1,0,2,2,2,2,2,2,2,2], [0,0,2,2,0,0,1,1,0,0,1,1,0,0,2,2], [0,0,2,2,1,1,2,2,1,1,2,2,0,0,2,2], [0,0,0,0,0,0,0,0,0,0,0,0,2,1,1,2],
        [0,0,0,2,0,0,0,1,0,0,0,2,0,0,0,1], [0,2,2,2,1,2,2,2,0,2,2,2,1,2,2,2], [0,1,0,1,2,2,2,2,2,2,2,2,2,2,2,2], [0,1,1,1,2,0,1,1,2,2,0,1,2,2,2,0]
    ]);

    internal static readonly byte[] Anchor2 =
    [
        15,15,15,15,15,15,15,15, 15,15,15,15,15,15,15,15, 15, 2, 8, 2, 2, 8, 8,15, 2, 8, 2, 2, 8, 8, 2, 2,
        15,15, 6, 8, 2, 8,15,15, 2, 8, 2, 2, 2,15,15, 6, 6, 2, 6, 8,15,15, 2, 2, 15,15,15,15,15, 2, 2,15
    ];

    internal static readonly byte[] Anchor3A =
    [
        3, 3,15,15, 8, 3,15,15, 8, 8, 6, 6, 6, 5, 3, 3, 3, 3, 8,15, 3, 3, 6,10, 5, 8, 8, 6, 8, 5,15,15,
        8,15, 3, 5, 6,10, 8,15,15, 3,15, 5,15,15,15,15, 3,15, 5, 5, 5, 8, 5,10, 5,10, 8,13,15,12, 3, 3
    ];

    internal static readonly byte[] Anchor3B =
    [
        15, 8, 8, 3,15,15, 3, 8,15,15,15,15,15,15,15, 8,15, 8,15, 3,15, 8,15, 8, 3,15, 6,10,15,15,10, 8,
        15, 3,15,10,10, 8, 9,10, 6,15, 8,15, 3, 6, 6, 8,15, 3,15,15,15,15,15,15,15,15,15,15, 3,15,15, 8
    ];

    private static readonly int[] Weights2 = [0, 21, 43, 64];
    private static readonly int[] Weights3 = [0, 9, 18, 27, 37, 46, 55, 64];
    private static readonly int[] Weights4 = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

    internal static int[] WeightTable(int bits) => bits switch { 2 => Weights2, 3 => Weights3, _ => Weights4 };

    private static byte[] Flatten(byte[][] rows)
    {
        var result = new byte[rows.Length * 16];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i].CopyTo(result, i * 16);
        }

        return result;
    }

    /// <summary>Subset of pixel <paramref name="i"/> for the given subset count and partition.</summary>
    internal static int Subset(int subsets, int partition, int i) => subsets switch
    {
        2 => (Partition2[partition] >> i) & 1,
        3 => Partition3[partition * 16 + i],
        _ => 0
    };

    internal static bool IsAnchor(int subsets, int partition, int i) =>
        i == 0 || (subsets == 2 && i == Anchor2[partition]) ||
        (subsets == 3 && (i == Anchor3A[partition] || i == Anchor3B[partition]));

    /// <summary>LSB-first reader over a 128-bit block.</summary>
    internal ref struct BitReader(ReadOnlySpan<byte> block)
    {
        private readonly ulong _lo = BinaryPrimitives.ReadUInt64LittleEndian(block);
        private readonly ulong _hi = BinaryPrimitives.ReadUInt64LittleEndian(block[8..]);
        public int Position;

        public int Read(int count)
        {
            if (count == 0)
            {
                return 0;
            }

            var value = Peek(Position, count);
            Position += count;
            return value;
        }

        public readonly int Peek(int start, int count)
        {
            ulong v;
            if (start >= 64)
            {
                v = _hi >> (start - 64);
            }
            else if (start + count <= 64)
            {
                v = _lo >> start;
            }
            else
            {
                v = (_lo >> start) | (_hi << (64 - start));
            }

            return (int)(v & ((1UL << count) - 1));
        }
    }

    // ---------------- BC7 ----------------

    private readonly record struct Bc7Mode(int Subsets, int PartitionBits, int RotationBits, int IndexSelectionBits, int ColorBits, int AlphaBits,
        int EndpointPBits, int SharedPBits, int IndexBits, int IndexBits2);

    private static readonly Bc7Mode[] Bc7Modes =
    [
        new(3, 4, 0, 0, 4, 0, 1, 0, 3, 0),
        new(2, 6, 0, 0, 6, 0, 0, 1, 3, 0),
        new(3, 6, 0, 0, 5, 0, 0, 0, 2, 0),
        new(2, 6, 0, 0, 7, 0, 1, 0, 2, 0),
        new(1, 0, 2, 1, 5, 6, 0, 0, 2, 3),
        new(1, 0, 2, 0, 7, 8, 0, 0, 2, 2),
        new(1, 0, 0, 0, 7, 7, 1, 0, 4, 0),
        new(2, 6, 0, 0, 5, 5, 1, 0, 2, 0)
    ];

    public static void DecodeBc7(ReadOnlySpan<byte> block, Span<byte> rgba)
    {
        var bits = new BitReader(block);
        var modeIndex = 0;
        while (modeIndex < 8 && bits.Read(1) == 0)
        {
            modeIndex++;
        }

        if (modeIndex == 8)
        {
            rgba[..64].Clear(); // reserved mode: transparent black
            return;
        }

        var m = Bc7Modes[modeIndex];
        var partition = bits.Read(m.PartitionBits);
        var rotation = bits.Read(m.RotationBits);
        var indexSelection = bits.Read(m.IndexSelectionBits);
        var endpoints = m.Subsets * 2;

        Span<int> ep = stackalloc int[6 * 4]; // [endpoint][channel]
        for (var ch = 0; ch < 3; ch++)
        {
            for (var e = 0; e < endpoints; e++)
            {
                ep[e * 4 + ch] = bits.Read(m.ColorBits);
            }
        }

        for (var e = 0; e < endpoints; e++)
        {
            ep[e * 4 + 3] = m.AlphaBits > 0 ? bits.Read(m.AlphaBits) : 255;
        }

        var colorBits = m.ColorBits;
        var alphaBits = m.AlphaBits;
        if (m.EndpointPBits > 0)
        {
            for (var e = 0; e < endpoints; e++)
            {
                var p = bits.Read(1);
                for (var ch = 0; ch < 4; ch++)
                {
                    if (ch < 3 || alphaBits > 0)
                    {
                        ep[e * 4 + ch] = (ep[e * 4 + ch] << 1) | p;
                    }
                }
            }

            colorBits++;
            if (alphaBits > 0)
            {
                alphaBits++;
            }
        }
        else if (m.SharedPBits > 0)
        {
            for (var s = 0; s < m.Subsets; s++)
            {
                var p = bits.Read(1);
                for (var e = s * 2; e < s * 2 + 2; e++)
                {
                    for (var ch = 0; ch < 4; ch++)
                    {
                        if (ch < 3 || alphaBits > 0)
                        {
                            ep[e * 4 + ch] = (ep[e * 4 + ch] << 1) | p;
                        }
                    }
                }
            }

            colorBits++;
            if (alphaBits > 0)
            {
                alphaBits++;
            }
        }

        for (var e = 0; e < endpoints; e++)
        {
            for (var ch = 0; ch < 3; ch++)
            {
                ep[e * 4 + ch] = Unquantize(ep[e * 4 + ch], colorBits);
            }

            if (alphaBits > 0)
            {
                ep[e * 4 + 3] = Unquantize(ep[e * 4 + 3], alphaBits);
            }
        }

        Span<int> index1 = stackalloc int[16];
        Span<int> index2 = stackalloc int[16];
        for (var i = 0; i < 16; i++)
        {
            var anchor = IsAnchor(m.Subsets, partition, i);
            index1[i] = bits.Read(m.IndexBits - (anchor ? 1 : 0));
        }

        if (m.IndexBits2 > 0)
        {
            for (var i = 0; i < 16; i++)
            {
                index2[i] = bits.Read(m.IndexBits2 - (i == 0 ? 1 : 0));
            }
        }

        var w1 = WeightTable(m.IndexBits);
        var w2 = WeightTable(m.IndexBits2 > 0 ? m.IndexBits2 : m.IndexBits);
        Span<int> c = stackalloc int[4];
        for (var i = 0; i < 16; i++)
        {
            var s = Subset(m.Subsets, partition, i);
            int colorWeight, alphaWeight;
            if (m.IndexBits2 == 0)
            {
                colorWeight = alphaWeight = w1[index1[i]];
            }
            else if (indexSelection == 0)
            {
                colorWeight = w1[index1[i]];
                alphaWeight = w2[index2[i]];
            }
            else
            {
                colorWeight = w2[index2[i]];
                alphaWeight = w1[index1[i]];
            }

            for (var ch = 0; ch < 4; ch++)
            {
                var w = ch == 3 ? alphaWeight : colorWeight;
                var e0 = ep[s * 2 * 4 + ch];
                var e1 = ep[(s * 2 + 1) * 4 + ch];
                c[ch] = ((64 - w) * e0 + w * e1 + 32) >> 6;
            }

            switch (rotation)
            {
                case 1: (c[0], c[3]) = (c[3], c[0]); break;
                case 2: (c[1], c[3]) = (c[3], c[1]); break;
                case 3: (c[2], c[3]) = (c[3], c[2]); break;
            }

            rgba[i * 4] = (byte)c[0];
            rgba[i * 4 + 1] = (byte)c[1];
            rgba[i * 4 + 2] = (byte)c[2];
            rgba[i * 4 + 3] = (byte)c[3];
        }
    }

    private static int Unquantize(int value, int bits)
    {
        value <<= 8 - bits;
        return value | (value >> bits);
    }

    // ---------------- BC6H ----------------

    /// <summary>BC6H block → 16 × RGBA float (alpha 1).</summary>
    public static void DecodeBc6H(ReadOnlySpan<byte> block, Span<float> rgba, bool signed)
    {
        Bc6H.Decode(block, rgba, signed);
    }
}
