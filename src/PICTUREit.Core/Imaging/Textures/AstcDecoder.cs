using System.Buffers.Binary;

namespace PICTUREit.Core.Imaging.Textures;

/// <summary>
/// ASTC decoder (2D, LDR colour endpoint modes; HDR endpoints and invalid blocks give the error colour magenta),
/// written from the Khronos Data Format specification, chapter "ASTC Compressed Texture Image Formats".
/// </summary>
public static class AstcDecoder
{
    private static readonly byte[] Error = [255, 0, 255, 255];

    /// <summary>Decodes one 16-byte block into <paramref name="rgba"/> (blockWidth × blockHeight × 4 bytes, row-major).</summary>
    public static void DecodeBlock(ReadOnlySpan<byte> block, int blockWidth, int blockHeight, Span<byte> rgba)
    {
        var texels = blockWidth * blockHeight;
        if (!TryDecode(block, blockWidth, blockHeight, rgba))
        {
            for (var i = 0; i < texels; i++)
            {
                Error.CopyTo(rgba.Slice(i * 4, 4));
            }
        }
    }

    private static UInt128 Read128(ReadOnlySpan<byte> block) =>
        new(BinaryPrimitives.ReadUInt64LittleEndian(block[8..]), BinaryPrimitives.ReadUInt64LittleEndian(block));

    private static int Bits(UInt128 v, int start, int count) => (int)(ulong)((v >> start) & ((UInt128.One << count) - 1));

    private static bool TryDecode(ReadOnlySpan<byte> block, int bw, int bh, Span<byte> rgba)
    {
        var bits = Read128(block);
        var mode = Bits(bits, 0, 11);
        var texels = bw * bh;

        if ((mode & 0x1FF) == 0x1FC)
        {
            return DecodeVoidExtent(bits, mode, texels, rgba);
        }

        if (!DecodeBlockMode(mode, out var gridW, out var gridH, out var weightRange, out var dualPlane))
        {
            return false;
        }

        if (gridW > bw || gridH > bh)
        {
            return false;
        }

        var planes = dualPlane ? 2 : 1;
        var weightCount = gridW * gridH * planes;
        if (weightCount > 64)
        {
            return false;
        }

        var weightBits = Ise.BitCount(weightCount, weightRange);
        if (weightBits < 24 || weightBits > 96)
        {
            return false;
        }

        var partitions = Bits(bits, 11, 2) + 1;
        if (partitions == 4 && dualPlane)
        {
            return false;
        }

        // Colour endpoint modes
        Span<int> cem = stackalloc int[4];
        int colorStart;
        var extraCemBits = 0;
        var partitionIndex = 0;
        if (partitions == 1)
        {
            cem[0] = Bits(bits, 13, 4);
            colorStart = 17;
        }
        else
        {
            partitionIndex = Bits(bits, 13, 10);
            colorStart = 29;
            var cemField = Bits(bits, 23, 6);
            var selector = cemField & 3;
            if (selector == 0)
            {
                var shared = (cemField >> 2) & 15;
                for (var p = 0; p < partitions; p++)
                {
                    cem[p] = shared;
                }
            }
            else
            {
                extraCemBits = 3 * partitions - 4;
                var extraStart = 128 - weightBits - extraCemBits;
                var full = cemField | (Bits(bits, extraStart, extraCemBits) << 6);
                var baseClass = selector - 1;
                for (var p = 0; p < partitions; p++)
                {
                    var c = (full >> (2 + p)) & 1;
                    var m = (full >> (2 + partitions + 2 * p)) & 3;
                    cem[p] = ((baseClass + c) << 2) | m;
                }
            }
        }

        var colorComponentSelector = 0;
        var belowWeights = 128 - weightBits - extraCemBits;
        if (dualPlane)
        {
            belowWeights -= 2;
            colorComponentSelector = Bits(bits, belowWeights, 2);
        }

        var colorValueCount = 0;
        for (var p = 0; p < partitions; p++)
        {
            colorValueCount += ((cem[p] >> 2) + 1) * 2;
        }

        if (colorValueCount > 18)
        {
            return false;
        }

        var colorBitsAvailable = belowWeights - colorStart;
        var colorRange = Ise.ColorRangeFor(colorValueCount, colorBitsAvailable);
        if (colorRange < 0)
        {
            return false;
        }

        Span<int> colorValues = stackalloc int[18];
        Ise.Decode(bits, colorStart, colorValueCount, colorRange, colorValues);
        for (var i = 0; i < colorValueCount; i++)
        {
            colorValues[i] = Ise.UnquantizeColor(colorValues[i], colorRange);
        }
        // Endpoints
        Span<int> endpoints = stackalloc int[4 * 8]; // partition × (e0 rgba, e1 rgba)
        var offset = 0;
        for (var p = 0; p < partitions; p++)
        {
            var count = ((cem[p] >> 2) + 1) * 2;
            if (!DecodeEndpoints(cem[p], colorValues.Slice(offset, count), endpoints.Slice(p * 8, 8)))
            {
                return false;
            }

            offset += count;
        }

        // Weights: stored bit-reversed from the top of the block.
        var reversed = Reverse(bits);
        Span<int> gridWeights = stackalloc int[64];
        Ise.Decode(reversed, 0, weightCount, weightRange, gridWeights);
        for (var i = 0; i < weightCount; i++)
        {
            gridWeights[i] = Ise.UnquantizeWeight(gridWeights[i], weightRange);
        }

        var ds = (1024 + bw / 2) / (bw - 1);
        var dt = (1024 + bh / 2) / (bh - 1);
        var smallBlock = texels < 31;
        Span<int> planeWeight = stackalloc int[2];
        for (var t = 0; t < bh; t++)
        {
            for (var s = 0; s < bw; s++)
            {
                var gs = (ds * s * (gridW - 1) + 32) >> 6;
                var gt = (dt * t * (gridH - 1) + 32) >> 6;
                var js = gs >> 4;
                var fs = gs & 15;
                var jt = gt >> 4;
                var ft = gt & 15;
                var w11 = (fs * ft + 8) >> 4;
                var w10 = ft - w11;
                var w01 = fs - w11;
                var w00 = 16 - fs - ft + w11;
                var v0 = js + jt * gridW;

                for (var plane = 0; plane < planes; plane++)
                {
                    planeWeight[plane] = (GridWeight(gridWeights, v0, gridW * gridH, planes, plane) * w00
                                          + GridWeight(gridWeights, v0 + 1, gridW * gridH, planes, plane) * w01
                                          + GridWeight(gridWeights, v0 + gridW, gridW * gridH, planes, plane) * w10
                                          + GridWeight(gridWeights, v0 + gridW + 1, gridW * gridH, planes, plane) * w11 + 8) >> 4;
                }

                var partition = partitions == 1 ? 0 : SelectPartition(partitionIndex, s, t, 0, partitions, smallBlock);
                var e = endpoints.Slice(partition * 8, 8);
                var o = (t * bw + s) * 4;
                for (var ch = 0; ch < 4; ch++)
                {
                    var w = dualPlane && ch == colorComponentSelector ? planeWeight[1] : planeWeight[0];
                    var c0 = e[ch] * 257;
                    var c1 = e[4 + ch] * 257;
                    var c = (c0 * (64 - w) + c1 * w + 32) >> 6;
                    rgba[o + ch] = (byte)(c >> 8);
                }
            }
        }

        return true;
    }

    private static int GridWeight(ReadOnlySpan<int> weights, int index, int count, int planes, int plane) =>
        index < count ? weights[index * planes + plane] : 0;

    private static bool DecodeVoidExtent(UInt128 bits, int mode, int texels, Span<byte> rgba)
    {
        var hdr = (mode & 0x200) != 0;
        Span<byte> color = stackalloc byte[4];
        for (var ch = 0; ch < 4; ch++)
        {
            var v = Bits(bits, 64 + 16 * ch, 16);
            if (hdr)
            {
                var f = (float)BitConverter.UInt16BitsToHalf((ushort)v);
                color[ch] = (byte)Math.Clamp((int)(f * 255f + 0.5f), 0, 255);
            }
            else
            {
                color[ch] = (byte)(v >> 8);
            }
        }

        for (var i = 0; i < texels; i++)
        {
            color.CopyTo(rgba.Slice(i * 4, 4));
        }

        return true;
    }

    private static bool DecodeBlockMode(int mode, out int width, out int height, out int range, out bool dualPlane)
    {
        width = height = range = 0;
        dualPlane = false;
        int r;
        var precision = 0;
        if ((mode & 3) != 0)
        {
            r = ((mode >> 4) & 1) | ((mode & 3) << 1);
            precision = (mode >> 9) & 1;
            dualPlane = ((mode >> 10) & 1) != 0;
            var a = (mode >> 5) & 3;
            var b = (mode >> 7) & 3;
            switch ((mode >> 2) & 3)
            {
                case 0: width = b + 4; height = a + 2; break;
                case 1: width = b + 8; height = a + 2; break;
                case 2: width = a + 2; height = b + 8; break;
                default:
                    if ((mode & 0x100) == 0)
                    {
                        width = a + 2;
                        height = (b & 1) + 6;
                    }
                    else
                    {
                        width = (b & 1) + 2;
                        height = a + 2;
                    }

                    break;
            }
        }
        else
        {
            r = ((mode >> 4) & 1) | (((mode >> 2) & 3) << 1);
            if (((mode >> 2) & 3) == 0)
            {
                return false;
            }

            var a = (mode >> 5) & 3;
            var b = (mode >> 9) & 3;
            precision = (mode >> 9) & 1;
            dualPlane = ((mode >> 10) & 1) != 0;
            switch ((mode >> 7) & 3)
            {
                case 0: width = 12; height = a + 2; break;
                case 1: width = a + 2; height = 12; break;
                case 2:
                    width = a + 6;
                    height = b + 6;
                    precision = 0;
                    dualPlane = false;
                    break;
                default:
                    switch (a)
                    {
                        case 0: width = 6; height = 10; break;
                        case 1: width = 10; height = 6; break;
                        default: return false;
                    }

                    break;
            }
        }

        if (r < 2)
        {
            return false;
        }

        ReadOnlySpan<int> low = [0, 0, 2, 3, 4, 5, 6, 8];
        ReadOnlySpan<int> high = [0, 0, 10, 12, 16, 20, 24, 32];
        range = precision == 0 ? low[r] : high[r];
        return true;
    }

    private static UInt128 Reverse(UInt128 v)
    {
        var lo = (ulong)v;
        var hi = (ulong)(v >> 64);
        return new UInt128(ReverseBits(lo), ReverseBits(hi));
    }

    private static ulong ReverseBits(ulong v)
    {
        v = ((v >> 1) & 0x5555555555555555UL) | ((v & 0x5555555555555555UL) << 1);
        v = ((v >> 2) & 0x3333333333333333UL) | ((v & 0x3333333333333333UL) << 2);
        v = ((v >> 4) & 0x0F0F0F0F0F0F0F0FUL) | ((v & 0x0F0F0F0F0F0F0F0FUL) << 4);
        return BinaryPrimitives.ReverseEndianness(v);
    }

    private static void BitTransferSigned(ref int a, ref int b)
    {
        b >>= 1;
        b |= a & 0x80;
        a >>= 1;
        a &= 0x3F;
        if ((a & 0x20) != 0)
        {
            a -= 0x40;
        }
    }

    private static void Set(Span<int> e, int index, int r, int g, int b, int a)
    {
        e[index * 4] = Math.Clamp(r, 0, 255);
        e[index * 4 + 1] = Math.Clamp(g, 0, 255);
        e[index * 4 + 2] = Math.Clamp(b, 0, 255);
        e[index * 4 + 3] = Math.Clamp(a, 0, 255);
    }

    private static void BlueContract(Span<int> e, int index, int r, int g, int b, int a) => Set(e, index, (r + b) >> 1, (g + b) >> 1, b, a);

    private static bool DecodeEndpoints(int cem, Span<int> v, Span<int> e)
    {
        switch (cem)
        {
            case 0:
                Set(e, 0, v[0], v[0], v[0], 255);
                Set(e, 1, v[1], v[1], v[1], 255);
                return true;
            case 1:
            {
                var l0 = (v[0] >> 2) | (v[1] & 0xC0);
                var l1 = Math.Min(l0 + (v[1] & 0x3F), 255);
                Set(e, 0, l0, l0, l0, 255);
                Set(e, 1, l1, l1, l1, 255);
                return true;
            }
            case 4:
                Set(e, 0, v[0], v[0], v[0], v[2]);
                Set(e, 1, v[1], v[1], v[1], v[3]);
                return true;
            case 5:
            {
                int v0 = v[0], v1 = v[1], v2 = v[2], v3 = v[3];
                BitTransferSigned(ref v1, ref v0);
                BitTransferSigned(ref v3, ref v2);
                Set(e, 0, v0, v0, v0, v2);
                Set(e, 1, v0 + v1, v0 + v1, v0 + v1, v2 + v3);
                return true;
            }
            case 6:
                Set(e, 0, (v[0] * v[3]) >> 8, (v[1] * v[3]) >> 8, (v[2] * v[3]) >> 8, 255);
                Set(e, 1, v[0], v[1], v[2], 255);
                return true;
            case 8:
            case 12:
            {
                var alpha = cem == 12;
                var a0 = alpha ? v[6] : 255;
                var a1 = alpha ? v[7] : 255;
                if (v[1] + v[3] + v[5] >= v[0] + v[2] + v[4])
                {
                    Set(e, 0, v[0], v[2], v[4], a0);
                    Set(e, 1, v[1], v[3], v[5], a1);
                }
                else
                {
                    BlueContract(e, 0, v[1], v[3], v[5], a1);
                    BlueContract(e, 1, v[0], v[2], v[4], a0);
                }

                return true;
            }
            case 9:
            case 13:
            {
                var alpha = cem == 13;
                int v0 = v[0], v1 = v[1], v2 = v[2], v3 = v[3], v4 = v[4], v5 = v[5];
                int v6 = alpha ? v[6] : 255, v7 = alpha ? v[7] : 0;
                BitTransferSigned(ref v1, ref v0);
                BitTransferSigned(ref v3, ref v2);
                BitTransferSigned(ref v5, ref v4);
                if (alpha)
                {
                    BitTransferSigned(ref v7, ref v6);
                }

                if (v1 + v3 + v5 >= 0)
                {
                    Set(e, 0, v0, v2, v4, v6);
                    Set(e, 1, v0 + v1, v2 + v3, v4 + v5, v6 + v7);
                }
                else
                {
                    BlueContract(e, 0, v0 + v1, v2 + v3, v4 + v5, v6 + v7);
                    BlueContract(e, 1, v0, v2, v4, v6);
                }

                return true;
            }
            case 10:
                Set(e, 0, (v[0] * v[3]) >> 8, (v[1] * v[3]) >> 8, (v[2] * v[3]) >> 8, v[4]);
                Set(e, 1, v[0], v[1], v[2], v[5]);
                return true;
            default:
                return false; // HDR endpoint modes are not part of the LDR profile.
        }
    }

    private static uint Hash52(uint p)
    {
        p ^= p >> 15;
        p -= p << 17;
        p += p << 7;
        p += p << 4;
        p ^= p >> 5;
        p += p << 16;
        p ^= p >> 7;
        p ^= p >> 3;
        p ^= p << 6;
        p ^= p >> 17;
        return p;
    }

    internal static int SelectPartition(int seed, int x, int y, int z, int partitionCount, bool smallBlock)
    {
        if (smallBlock)
        {
            x <<= 1;
            y <<= 1;
            z <<= 1;
        }

        seed += (partitionCount - 1) * 1024;
        var rnum = Hash52((uint)seed);
        Span<int> s = stackalloc int[12];
        s[0] = (int)(rnum & 0xF);
        s[1] = (int)((rnum >> 4) & 0xF);
        s[2] = (int)((rnum >> 8) & 0xF);
        s[3] = (int)((rnum >> 12) & 0xF);
        s[4] = (int)((rnum >> 16) & 0xF);
        s[5] = (int)((rnum >> 20) & 0xF);
        s[6] = (int)((rnum >> 24) & 0xF);
        s[7] = (int)((rnum >> 28) & 0xF);
        s[8] = (int)((rnum >> 18) & 0xF);
        s[9] = (int)((rnum >> 22) & 0xF);
        s[10] = (int)((rnum >> 26) & 0xF);
        s[11] = (int)(((rnum >> 30) | (rnum << 2)) & 0xF);
        for (var i = 0; i < 12; i++)
        {
            s[i] *= s[i];
        }

        int sh1, sh2;
        if ((seed & 1) != 0)
        {
            sh1 = (seed & 2) != 0 ? 4 : 5;
            sh2 = partitionCount == 3 ? 6 : 5;
        }
        else
        {
            sh1 = partitionCount == 3 ? 6 : 5;
            sh2 = (seed & 2) != 0 ? 4 : 5;
        }

        var sh3 = (seed & 0x10) != 0 ? sh1 : sh2;
        s[0] >>= sh1;
        s[1] >>= sh2;
        s[2] >>= sh1;
        s[3] >>= sh2;
        s[4] >>= sh1;
        s[5] >>= sh2;
        s[6] >>= sh1;
        s[7] >>= sh2;
        s[8] >>= sh3;
        s[9] >>= sh3;
        s[10] >>= sh3;
        s[11] >>= sh3;

        var a = (int)((s[0] * x + s[1] * y + s[10] * z + (rnum >> 14)) & 0x3F);
        var b = (int)((s[2] * x + s[3] * y + s[11] * z + (rnum >> 10)) & 0x3F);
        var c = (int)((s[4] * x + s[5] * y + s[8] * z + (rnum >> 6)) & 0x3F);
        var d = (int)((s[6] * x + s[7] * y + s[9] * z + (rnum >> 2)) & 0x3F);
        if (partitionCount < 4)
        {
            d = 0;
        }

        if (partitionCount < 3)
        {
            c = 0;
        }

        if (a >= b && a >= c && a >= d)
        {
            return 0;
        }

        if (b >= c && b >= d)
        {
            return 1;
        }

        return c >= d ? 2 : 3;
    }

    /// <summary>Integer sequence encoding (bits, trits, quints) and unquantization.</summary>
    internal static class Ise
    {
        private static readonly int[] ColorRanges = [256, 192, 160, 128, 96, 80, 64, 48, 40, 32, 24, 20, 16, 12, 10, 8, 6, 5, 4, 3, 2];

        public static (int Bits, int Trits, int Quints) Encoding(int range)
        {
            if ((range & (range - 1)) == 0)
            {
                return (System.Numerics.BitOperations.Log2((uint)range), 0, 0);
            }

            if (range % 3 == 0 && ((range / 3) & (range / 3 - 1)) == 0)
            {
                return (System.Numerics.BitOperations.Log2((uint)(range / 3)), 1, 0);
            }

            return (System.Numerics.BitOperations.Log2((uint)(range / 5)), 0, 1);
        }

        public static int BitCount(int count, int range)
        {
            var (n, t, q) = Encoding(range);
            return count * n + (t > 0 ? (count * 8 + 4) / 5 : 0) + (q > 0 ? (count * 7 + 2) / 3 : 0);
        }

        public static int ColorRangeFor(int count, int available)
        {
            foreach (var range in ColorRanges)
            {
                if (BitCount(count, range) <= available)
                {
                    return range;
                }
            }

            return -1;
        }

        public static void Decode(UInt128 bits, int start, int count, int range, Span<int> output)
        {
            var (n, trits, quints) = Encoding(range);
            var pos = start;
            var end = Math.Min(128, start + BitCount(count, range));
            int Take(int c)
            {
                if (c == 0)
                {
                    return 0;
                }

                var v = pos >= end ? 0 : Bits(bits, pos, Math.Min(c, end - pos));
                pos += c;
                return v;
            }

            var i = 0;
            if (trits > 0)
            {
                Span<int> m = stackalloc int[5];
                Span<int> t = stackalloc int[5];
                while (i < count)
                {
                    m[0] = Take(n);
                    var tb = Take(2);
                    m[1] = Take(n);
                    tb |= Take(2) << 2;
                    m[2] = Take(n);
                    tb |= Take(1) << 4;
                    m[3] = Take(n);
                    tb |= Take(2) << 5;
                    m[4] = Take(n);
                    tb |= Take(1) << 7;
                    DecodeTrits(tb, t);
                    for (var k = 0; k < 5 && i < count; k++, i++)
                    {
                        output[i] = (t[k] << n) | m[k];
                    }
                }
            }
            else if (quints > 0)
            {
                Span<int> m = stackalloc int[3];
                Span<int> q = stackalloc int[3];
                while (i < count)
                {
                    m[0] = Take(n);
                    var qb = Take(3);
                    m[1] = Take(n);
                    qb |= Take(2) << 3;
                    m[2] = Take(n);
                    qb |= Take(2) << 5;
                    DecodeQuints(qb, q);
                    for (var k = 0; k < 3 && i < count; k++, i++)
                    {
                        output[i] = (q[k] << n) | m[k];
                    }
                }
            }
            else
            {
                for (; i < count; i++)
                {
                    output[i] = Take(n);
                }
            }
        }

        private static int Bit(int v, int b) => (v >> b) & 1;

        private static void DecodeTrits(int T, Span<int> t)
        {
            int c;
            if (((T >> 2) & 7) == 7)
            {
                c = (((T >> 5) & 7) << 2) | (T & 3);
                t[4] = 2;
                t[3] = 2;
            }
            else
            {
                c = T & 0x1F;
                if (((T >> 5) & 3) == 3)
                {
                    t[4] = 2;
                    t[3] = Bit(T, 7);
                }
                else
                {
                    t[4] = Bit(T, 7);
                    t[3] = (T >> 5) & 3;
                }
            }

            if ((c & 3) == 3)
            {
                t[2] = 2;
                t[1] = Bit(c, 4);
                t[0] = (Bit(c, 3) << 1) | (Bit(c, 2) & ~Bit(c, 3) & 1);
            }
            else if (((c >> 2) & 3) == 3)
            {
                t[2] = 2;
                t[1] = 2;
                t[0] = c & 3;
            }
            else
            {
                t[2] = Bit(c, 4);
                t[1] = (c >> 2) & 3;
                t[0] = (Bit(c, 1) << 1) | (Bit(c, 0) & ~Bit(c, 1) & 1);
            }
        }

        private static void DecodeQuints(int Q, Span<int> q)
        {
            if (((Q >> 1) & 3) == 3 && ((Q >> 5) & 3) == 0)
            {
                q[2] = (Bit(Q, 0) << 2) | ((Bit(Q, 4) & ~Bit(Q, 0) & 1) << 1) | (Bit(Q, 3) & ~Bit(Q, 0) & 1);
                q[1] = 4;
                q[0] = 4;
                return;
            }

            int c;
            if (((Q >> 1) & 3) == 3)
            {
                q[2] = 4;
                c = (((Q >> 3) & 3) << 3) | ((~(Q >> 5) & 3) << 1) | Bit(Q, 0);
            }
            else
            {
                q[2] = (Q >> 5) & 3;
                c = Q & 0x1F;
            }

            if ((c & 7) == 5)
            {
                q[1] = 4;
                q[0] = (c >> 3) & 3;
            }
            else
            {
                q[1] = (c >> 3) & 3;
                q[0] = c & 7;
            }
        }

        /// <summary>Colour value (ISE) → 0…255.</summary>
        public static int UnquantizeColor(int value, int range)
        {
            var (n, trits, quints) = Encoding(range);
            if (trits == 0 && quints == 0)
            {
                return Replicate(value, n, 8);
            }

            var m = value & ((1 << n) - 1);
            var d = value >> n;
            var a = (m & 1) != 0 ? 0x1FF : 0;
            int b = 0, c;
            int bb = Bit(m, 1), cc = Bit(m, 2), dd = Bit(m, 3), ee = Bit(m, 4), ff = Bit(m, 5);
            if (trits > 0)
            {
                switch (n)
                {
                    case 1: c = 204; break;
                    case 2: c = 93; b = (bb << 8) | (bb << 4) | (bb << 2) | (bb << 1); break;
                    case 3: c = 44; b = (cc << 8) | (bb << 7) | (cc << 3) | (bb << 2) | (cc << 1) | bb; break;
                    case 4: c = 22; b = (dd << 8) | (cc << 7) | (bb << 6) | (dd << 2) | (cc << 1) | bb; break;
                    case 5: c = 11; b = (ee << 8) | (dd << 7) | (cc << 6) | (bb << 5) | (ee << 1) | dd; break;
                    default: c = 5; b = (ff << 8) | (ee << 7) | (dd << 6) | (cc << 5) | (bb << 4) | ff; break;
                }
            }
            else
            {
                switch (n)
                {
                    case 1: c = 113; break;
                    case 2: c = 54; b = (bb << 8) | (bb << 3) | (bb << 2); break;
                    case 3: c = 26; b = (cc << 8) | (bb << 7) | (cc << 2) | (bb << 1) | cc; break;
                    case 4: c = 13; b = (dd << 8) | (cc << 7) | (bb << 6) | (dd << 1) | cc; break;
                    default: c = 6; b = (ee << 8) | (dd << 7) | (cc << 6) | (bb << 5) | ee; break;
                }
            }

            var t = d * c + b;
            t ^= a;
            return (a & 0x80) | (t >> 2);
        }

        /// <summary>Weight value (ISE) → 0…64.</summary>
        public static int UnquantizeWeight(int value, int range)
        {
            var (n, trits, quints) = Encoding(range);
            int result;
            if (trits == 0 && quints == 0)
            {
                result = Replicate(value, n, 6);
            }
            else if (n == 0)
            {
                return trits > 0 ? value * 32 : value * 16;
            }
            else
            {
                var m = value & ((1 << n) - 1);
                var d = value >> n;
                var a = (m & 1) != 0 ? 0x7F : 0;
                int b = 0, c;
                int bb = Bit(m, 1), cc = Bit(m, 2);
                if (trits > 0)
                {
                    switch (n)
                    {
                        case 1: c = 50; break;
                        case 2: c = 23; b = (bb << 6) | (bb << 2) | bb; break;
                        default: c = 11; b = (cc << 6) | (bb << 5) | (cc << 1) | bb; break;
                    }
                }
                else
                {
                    switch (n)
                    {
                        case 1: c = 28; break;
                        default: c = 13; b = (bb << 6) | (bb << 1); break;
                    }
                }

                var t = d * c + b;
                t ^= a;
                result = (a & 0x20) | (t >> 2);
            }

            return result > 32 ? result + 1 : result;
        }

        private static int Replicate(int value, int bits, int target)
        {
            if (bits == 0)
            {
                return 0;
            }

            var result = 0;
            var shift = target - bits;
            while (shift > -bits)
            {
                result |= shift >= 0 ? value << shift : value >> -shift;
                shift -= bits;
            }

            return result & ((1 << target) - 1);
        }
    }
}
