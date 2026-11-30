using System.Buffers.Binary;

namespace PICTUREit.Core.Imaging.Textures;

/// <summary>ETC1, ETC2 (RGB, punch-through alpha, RGBA8) and EAC (R11/RG11, signed/unsigned) – written from the Khronos Data Format specification.</summary>
public static class EtcDecoder
{
    private static readonly int[,] Modifiers =
    {
        { 2, 8 }, { 5, 17 }, { 9, 29 }, { 13, 42 }, { 18, 60 }, { 24, 80 }, { 33, 106 }, { 47, 183 }
    };

    private static readonly int[] Distances = [3, 6, 11, 16, 23, 32, 41, 64];

    private static readonly int[,] EacTable =
    {
        { -3, -6, -9, -15, 2, 5, 8, 14 }, { -3, -7, -10, -13, 2, 6, 9, 12 }, { -2, -5, -8, -13, 1, 4, 7, 12 }, { -2, -4, -6, -13, 1, 3, 5, 12 },
        { -3, -6, -8, -12, 2, 5, 7, 11 }, { -3, -7, -9, -11, 2, 6, 8, 10 }, { -4, -7, -8, -11, 3, 6, 7, 10 }, { -3, -5, -8, -11, 2, 4, 7, 10 },
        { -2, -6, -8, -10, 1, 5, 7, 9 }, { -2, -5, -8, -10, 1, 4, 7, 9 }, { -2, -4, -8, -10, 1, 3, 7, 9 }, { -2, -5, -7, -10, 1, 4, 6, 9 },
        { -3, -4, -7, -10, 2, 3, 6, 9 }, { -1, -2, -3, -10, 0, 1, 2, 9 }, { -4, -6, -8, -9, 3, 5, 7, 8 }, { -3, -5, -7, -9, 2, 4, 6, 8 }
    };

    public static void DecodeEtc1(ReadOnlySpan<byte> block, Span<byte> rgba) => DecodeColor(block, rgba, etc2: false, punchThrough: false);

    public static void DecodeEtc2Rgb(ReadOnlySpan<byte> block, Span<byte> rgba) => DecodeColor(block, rgba, etc2: true, punchThrough: false);

    public static void DecodeEtc2RgbA1(ReadOnlySpan<byte> block, Span<byte> rgba) => DecodeColor(block, rgba, etc2: true, punchThrough: true);

    /// <summary>ETC2 RGBA8: 8 bytes EAC alpha followed by an ETC2 colour block.</summary>
    public static void DecodeEtc2Rgba8(ReadOnlySpan<byte> block, Span<byte> rgba)
    {
        DecodeColor(block[8..], rgba, etc2: true, punchThrough: false);
        Span<int> a = stackalloc int[16];
        DecodeEacAlpha(block, a);
        for (var i = 0; i < 16; i++)
        {
            rgba[i * 4 + 3] = (byte)a[i];
        }
    }

    /// <summary>EAC R11 / RG11 → RGBA8 (red, green; blue 0 for RG, grey for R).</summary>
    public static void DecodeEacR11(ReadOnlySpan<byte> block, Span<byte> rgba, bool signed)
    {
        Span<byte> r = stackalloc byte[16];
        DecodeEac11(block, r, signed);
        for (var i = 0; i < 16; i++)
        {
            rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = r[i];
            rgba[i * 4 + 3] = 255;
        }
    }

    public static void DecodeEacRg11(ReadOnlySpan<byte> block, Span<byte> rgba, bool signed)
    {
        Span<byte> r = stackalloc byte[16];
        Span<byte> g = stackalloc byte[16];
        DecodeEac11(block, r, signed);
        DecodeEac11(block[8..], g, signed);
        for (var i = 0; i < 16; i++)
        {
            rgba[i * 4] = r[i];
            rgba[i * 4 + 1] = g[i];
            rgba[i * 4 + 2] = 0;
            rgba[i * 4 + 3] = 255;
        }
    }

    private static void DecodeColor(ReadOnlySpan<byte> block, Span<byte> rgba, bool etc2, bool punchThrough)
    {
        var bits = BinaryPrimitives.ReadUInt64BigEndian(block);
        var diffBit = (bits >> 33) & 1;
        var flip = ((bits >> 32) & 1) != 0;
        var opaque = !punchThrough || diffBit != 0;
        var differential = punchThrough || diffBit != 0;

        int r1, g1, b1, r2, g2, b2;
        if (!differential)
        {
            r1 = Ext4((int)(bits >> 60) & 15);
            r2 = Ext4((int)(bits >> 56) & 15);
            g1 = Ext4((int)(bits >> 52) & 15);
            g2 = Ext4((int)(bits >> 48) & 15);
            b1 = Ext4((int)(bits >> 44) & 15);
            b2 = Ext4((int)(bits >> 40) & 15);
        }
        else
        {
            var r = (int)(bits >> 59) & 31;
            var g = (int)(bits >> 51) & 31;
            var b = (int)(bits >> 43) & 31;
            var dr = Signed3((int)(bits >> 56) & 7);
            var dg = Signed3((int)(bits >> 48) & 7);
            var db = Signed3((int)(bits >> 40) & 7);
            if (etc2 && (r + dr < 0 || r + dr > 31))
            {
                DecodeT(bits, rgba, opaque);
                return;
            }

            if (etc2 && (g + dg < 0 || g + dg > 31))
            {
                DecodeH(bits, rgba, opaque);
                return;
            }

            if (etc2 && (b + db < 0 || b + db > 31))
            {
                DecodePlanar(bits, rgba);
                return;
            }

            r1 = Ext5(r);
            g1 = Ext5(g);
            b1 = Ext5(b);
            r2 = Ext5((r + dr) & 31);
            g2 = Ext5((g + dg) & 31);
            b2 = Ext5((b + db) & 31);
        }

        var table1 = (int)(bits >> 37) & 7;
        var table2 = (int)(bits >> 34) & 7;
        for (var x = 0; x < 4; x++)
        {
            for (var y = 0; y < 4; y++)
            {
                var p = x * 4 + y;
                var second = flip ? y >= 2 : x >= 2;
                var table = second ? table2 : table1;
                var msb = (int)(bits >> (16 + p)) & 1;
                var lsb = (int)(bits >> p) & 1;
                var o = (y * 4 + x) * 4;
                if (!opaque && msb == 1 && lsb == 0)
                {
                    rgba.Slice(o, 4).Clear();
                    continue;
                }

                var mod = lsb == 1 ? Modifiers[table, 1] : Modifiers[table, 0];
                if (msb == 1)
                {
                    mod = -mod;
                }

                if (!opaque && lsb == 0)
                {
                    mod = 0;
                }

                rgba[o] = Clamp((second ? r2 : r1) + mod);
                rgba[o + 1] = Clamp((second ? g2 : g1) + mod);
                rgba[o + 2] = Clamp((second ? b2 : b1) + mod);
                rgba[o + 3] = 255;
            }
        }
    }

    private static void DecodeT(ulong bits, Span<byte> rgba, bool opaque)
    {
        var r1 = Ext4((int)(((bits >> 59) & 3) << 2 | ((bits >> 56) & 3)));
        var g1 = Ext4((int)(bits >> 52) & 15);
        var b1 = Ext4((int)(bits >> 48) & 15);
        var r2 = Ext4((int)(bits >> 44) & 15);
        var g2 = Ext4((int)(bits >> 40) & 15);
        var b2 = Ext4((int)(bits >> 36) & 15);
        var d = Distances[(int)(((bits >> 34) & 3) << 1 | ((bits >> 32) & 1))];
        Span<int> paint = stackalloc int[12];
        Set(paint, 0, r1, g1, b1);
        Set(paint, 1, r2 + d, g2 + d, b2 + d);
        Set(paint, 2, r2, g2, b2);
        Set(paint, 3, r2 - d, g2 - d, b2 - d);
        Write(bits, paint, rgba, opaque);
    }

    private static void DecodeH(ulong bits, Span<byte> rgba, bool opaque)
    {
        var r1 = (int)(bits >> 59) & 15;
        var g1 = (int)(((bits >> 56) & 7) << 1 | ((bits >> 52) & 1));
        var b1 = (int)(((bits >> 51) & 1) << 3 | ((bits >> 47) & 7));
        var r2 = (int)(bits >> 43) & 15;
        var g2 = (int)(bits >> 39) & 15;
        var b2 = (int)(bits >> 35) & 15;
        var c1 = (r1 << 8) | (g1 << 4) | b1;
        var c2 = (r2 << 8) | (g2 << 4) | b2;
        var index = (int)(((bits >> 34) & 1) << 2 | ((bits >> 32) & 1) << 1) | (c1 >= c2 ? 1 : 0);
        var d = Distances[index];
        r1 = Ext4(r1);
        g1 = Ext4(g1);
        b1 = Ext4(b1);
        r2 = Ext4(r2);
        g2 = Ext4(g2);
        b2 = Ext4(b2);
        Span<int> paint = stackalloc int[12];
        Set(paint, 0, r1 + d, g1 + d, b1 + d);
        Set(paint, 1, r1 - d, g1 - d, b1 - d);
        Set(paint, 2, r2 + d, g2 + d, b2 + d);
        Set(paint, 3, r2 - d, g2 - d, b2 - d);
        Write(bits, paint, rgba, opaque);
    }

    private static void DecodePlanar(ulong bits, Span<byte> rgba)
    {
        var ro = Ext6((int)(bits >> 57) & 63);
        var go = Ext7((int)(((bits >> 56) & 1) << 6 | ((bits >> 49) & 63)));
        var bo = Ext6((int)(((bits >> 48) & 1) << 5 | ((bits >> 43) & 3) << 3 | ((bits >> 39) & 7)));
        var rh = Ext6((int)(((bits >> 34) & 31) << 1 | ((bits >> 32) & 1)));
        var gh = Ext7((int)(bits >> 25) & 127);
        var bh = Ext6((int)(bits >> 19) & 63);
        var rv = Ext6((int)(bits >> 13) & 63);
        var gv = Ext7((int)(bits >> 6) & 127);
        var bv = Ext6((int)bits & 63);
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var o = (y * 4 + x) * 4;
                rgba[o] = Clamp((x * (rh - ro) + y * (rv - ro) + 4 * ro + 2) >> 2);
                rgba[o + 1] = Clamp((x * (gh - go) + y * (gv - go) + 4 * go + 2) >> 2);
                rgba[o + 2] = Clamp((x * (bh - bo) + y * (bv - bo) + 4 * bo + 2) >> 2);
                rgba[o + 3] = 255;
            }
        }
    }

    private static void Set(Span<int> paint, int i, int r, int g, int b)
    {
        paint[i * 3] = r;
        paint[i * 3 + 1] = g;
        paint[i * 3 + 2] = b;
    }

    private static void Write(ulong bits, ReadOnlySpan<int> paint, Span<byte> rgba, bool opaque)
    {
        for (var x = 0; x < 4; x++)
        {
            for (var y = 0; y < 4; y++)
            {
                var p = x * 4 + y;
                var index = (int)(((bits >> (16 + p)) & 1) << 1 | ((bits >> p) & 1));
                var o = (y * 4 + x) * 4;
                if (!opaque && index == 2)
                {
                    rgba.Slice(o, 4).Clear();
                    continue;
                }

                rgba[o] = Clamp(paint[index * 3]);
                rgba[o + 1] = Clamp(paint[index * 3 + 1]);
                rgba[o + 2] = Clamp(paint[index * 3 + 2]);
                rgba[o + 3] = 255;
            }
        }
    }

    private static void DecodeEacAlpha(ReadOnlySpan<byte> block, Span<int> values)
    {
        var bits = BinaryPrimitives.ReadUInt64BigEndian(block);
        var baseValue = (int)(bits >> 56) & 255;
        var multiplier = (int)(bits >> 52) & 15;
        var table = (int)(bits >> 48) & 15;
        for (var x = 0; x < 4; x++)
        {
            for (var y = 0; y < 4; y++)
            {
                var p = x * 4 + y;
                var index = (int)(bits >> (45 - 3 * p)) & 7;
                values[y * 4 + x] = Math.Clamp(baseValue + EacTable[table, index] * multiplier, 0, 255);
            }
        }
    }

    private static void DecodeEac11(ReadOnlySpan<byte> block, Span<byte> values, bool signed)
    {
        var bits = BinaryPrimitives.ReadUInt64BigEndian(block);
        var raw = (int)(bits >> 56) & 255;
        var multiplier = (int)(bits >> 52) & 15;
        var table = (int)(bits >> 48) & 15;
        for (var x = 0; x < 4; x++)
        {
            for (var y = 0; y < 4; y++)
            {
                var p = x * 4 + y;
                var index = (int)(bits >> (45 - 3 * p)) & 7;
                var mod = EacTable[table, index];
                byte v;
                if (!signed)
                {
                    var value = raw * 8 + 4 + (multiplier == 0 ? mod : mod * multiplier * 8);
                    value = Math.Clamp(value, 0, 2047);
                    v = (byte)((value * 255 + 1023) / 2047);
                }
                else
                {
                    var b = Math.Max((sbyte)raw, (sbyte)-127);
                    var value = b * 8 + (multiplier == 0 ? mod : mod * multiplier * 8);
                    value = Math.Clamp(value, -1023, 1023);
                    v = (byte)Math.Clamp((int)MathF.Round((value / 1023f * 0.5f + 0.5f) * 255f), 0, 255);
                }

                values[y * 4 + x] = v;
            }
        }
    }

    private static int Ext4(int v) => v * 17;

    private static int Ext5(int v) => (v << 3) | (v >> 2);

    private static int Ext6(int v) => (v << 2) | (v >> 4);

    private static int Ext7(int v) => (v << 1) | (v >> 6);

    private static int Signed3(int v) => v >= 4 ? v - 8 : v;

    private static byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);
}
