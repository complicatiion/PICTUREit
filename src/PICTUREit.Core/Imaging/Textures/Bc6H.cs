namespace PICTUREit.Core.Imaging.Textures;

/// <summary>BC6H (BPTC float) decoder, written from the Direct3D 11 format specification (bit layouts per mode).</summary>
internal static class Bc6H
{
    // Fields: 0..3 = R w,x,y,z · 4..7 = G · 8..11 = B
    private sealed record Mode(int BaseBits, int DR, int DG, int DB, bool Transformed, int Regions, (int Field, int Bit)[] Layout);

    private static readonly Dictionary<int, Mode> Modes = Build();

    private static Dictionary<int, Mode> Build()
    {
        Mode M(int b, int r, int g, int bl, bool t, int reg, string layout) => new(b, r, g, bl, t, reg, Parse(layout));
        return new Dictionary<int, Mode>
        {
            [0] = M(10, 5, 5, 5, true, 2, "gy4 by4 bz4 rw9:0 gw9:0 bw9:0 rx4:0 gz4 gy3:0 gx4:0 bz0 gz3:0 bx4:0 bz1 by3:0 ry4:0 bz2 rz4:0 bz3"),
            [1] = M(7, 6, 6, 6, true, 2, "gy5 gz4 gz5 rw6:0 bz0 bz1 by4 gw6:0 by5 bz2 gy4 bw6:0 bz3 bz5 bz4 rx5:0 gy3:0 gx5:0 gz3:0 bx5:0 by3:0 ry5:0 rz5:0"),
            [2] = M(11, 5, 4, 4, true, 2, "rw9:0 gw9:0 bw9:0 rx4:0 rw10 gy3:0 gx3:0 gw10 bz0 gz3:0 bx3:0 bw10 bz1 by3:0 ry4:0 bz2 rz4:0 bz3"),
            [6] = M(11, 4, 5, 4, true, 2, "rw9:0 gw9:0 bw9:0 rx3:0 rw10 gz4 gy3:0 gx4:0 gw10 gz3:0 bx3:0 bw10 bz1 by3:0 ry3:0 bz0 bz2 rz3:0 gy4 bz3"),
            [10] = M(11, 4, 4, 5, true, 2, "rw9:0 gw9:0 bw9:0 rx3:0 rw10 by4 gy3:0 gx3:0 gw10 bz0 gz3:0 bx4:0 bw10 by3:0 ry3:0 bz1 bz2 rz3:0 bz4 bz3"),
            [14] = M(9, 5, 5, 5, true, 2, "rw8:0 by4 gw8:0 gy4 bw8:0 bz4 rx4:0 gz4 gy3:0 gx4:0 bz0 gz3:0 bx4:0 bz1 by3:0 ry4:0 bz2 rz4:0 bz3"),
            [18] = M(8, 6, 5, 5, true, 2, "rw7:0 gz4 by4 gw7:0 bz2 gy4 bw7:0 bz3 bz4 rx5:0 gy3:0 gx4:0 bz0 gz3:0 bx4:0 bz1 by3:0 ry5:0 rz5:0"),
            [22] = M(8, 5, 6, 5, true, 2, "rw7:0 bz0 by4 gw7:0 gy5 gy4 bw7:0 gz5 bz4 rx4:0 gz4 gy3:0 gx5:0 gz3:0 bx4:0 bz1 by3:0 ry4:0 bz2 rz4:0 bz3"),
            [26] = M(8, 5, 5, 6, true, 2, "rw7:0 bz1 by4 gw7:0 by5 gy4 bw7:0 bz5 bz4 rx4:0 gz4 gy3:0 gx4:0 bz0 gz3:0 bx5:0 by3:0 ry4:0 bz2 rz4:0 bz3"),
            [30] = M(6, 6, 6, 6, false, 2, "rw5:0 gz4 bz0 bz1 by4 gw5:0 gy5 by5 bz2 gy4 bw5:0 gz5 bz3 bz5 bz4 rx5:0 gy3:0 gx5:0 gz3:0 bx5:0 by3:0 ry5:0 rz5:0"),
            [3] = M(10, 10, 10, 10, false, 1, "rw9:0 gw9:0 bw9:0 rx9:0 gx9:0 bx9:0"),
            [7] = M(11, 9, 9, 9, true, 1, "rw9:0 gw9:0 bw9:0 rx8:0 rw10 gx8:0 gw10 bx8:0 bw10"),
            [11] = M(12, 8, 8, 8, true, 1, "rw9:0 gw9:0 bw9:0 rx7:0 rw10:11 gx7:0 gw10:11 bx7:0 bw10:11"),
            [15] = M(16, 4, 4, 4, true, 1, "rw9:0 gw9:0 bw9:0 rx3:0 rw10:15 gx3:0 gw10:15 bx3:0 bw10:15")
        };
    }

    /// <summary>"rw9:0" = bits 0…9 of field rw in stream order; "rw10:11" = bit 11 first, then bit 10 (reversed).</summary>
    private static (int, int)[] Parse(string layout)
    {
        var list = new List<(int, int)>();
        foreach (var token in layout.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var channel = token[0] switch { 'r' => 0, 'g' => 4, _ => 8 };
            var endpoint = token[1] switch { 'w' => 0, 'x' => 1, 'y' => 2, _ => 3 };
            var field = channel + endpoint;
            var range = token[2..].Split(':');
            var hi = int.Parse(range[0]);
            var lo = range.Length > 1 ? int.Parse(range[1]) : hi;
            if (hi >= lo)
            {
                for (var b = lo; b <= hi; b++)
                {
                    list.Add((field, b));
                }
            }
            else
            {
                for (var b = lo; b >= hi; b--)
                {
                    list.Add((field, b));
                }
            }
        }

        return list.ToArray();
    }

    public static void Decode(ReadOnlySpan<byte> block, Span<float> rgba, bool signed)
    {
        var bits = new BcnDecoder.BitReader(block);
        var modeBits = bits.Read(2);
        if (modeBits >= 2)
        {
            modeBits |= bits.Read(3) << 2;
        }

        if (!Modes.TryGetValue(modeBits, out var mode))
        {
            for (var i = 0; i < 16; i++)
            {
                rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = 0;
                rgba[i * 4 + 3] = 1;
            }

            return;
        }

        Span<int> f = stackalloc int[12];
        foreach (var (field, bit) in mode.Layout)
        {
            f[field] |= bits.Read(1) << bit;
        }

        var partition = mode.Regions == 2 ? bits.Read(5) : 0;
        var endpointCount = mode.Regions * 2;
        Span<int> deltaBits = [mode.DR, mode.DG, mode.DB];
        for (var ch = 0; ch < 3; ch++)
        {
            var w = f[ch * 4];
            if (signed)
            {
                f[ch * 4] = SignExtend(w, mode.BaseBits);
            }

            for (var e = 1; e < endpointCount; e++)
            {
                var v = f[ch * 4 + e];
                if (mode.Transformed)
                {
                    v = SignExtend(v, deltaBits[ch]);
                    v = (w + v) & ((1 << mode.BaseBits) - 1);
                    if (signed)
                    {
                        v = SignExtend(v, mode.BaseBits);
                    }
                }
                else if (signed)
                {
                    v = SignExtend(v, mode.BaseBits);
                }

                f[ch * 4 + e] = v;
            }
        }

        for (var i = 0; i < 12; i++)
        {
            f[i] = Unquantize(f[i], mode.BaseBits, signed);
        }

        var indexBits = mode.Regions == 2 ? 3 : 4;
        var weights = BcnDecoder.WeightTable(indexBits);
        for (var i = 0; i < 16; i++)
        {
            var anchor = i == 0 || (mode.Regions == 2 && i == BcnDecoder.Anchor2[partition]);
            var index = bits.Read(indexBits - (anchor ? 1 : 0));
            var region = mode.Regions == 2 ? BcnDecoder.Subset(2, partition, i) : 0;
            var w = weights[index];
            for (var ch = 0; ch < 3; ch++)
            {
                var a = f[ch * 4 + region * 2];
                var b = f[ch * 4 + region * 2 + 1];
                var v = ((64 - w) * a + w * b + 32) >> 6;
                rgba[i * 4 + ch] = (float)Finish(v, signed);
            }

            rgba[i * 4 + 3] = 1f;
        }
    }

    private static int SignExtend(int v, int bits) => (v << (32 - bits)) >> (32 - bits);

    private static int Unquantize(int v, int bits, bool signed)
    {
        if (!signed)
        {
            if (bits >= 15)
            {
                return v;
            }

            if (v == 0)
            {
                return 0;
            }

            if (v == (1 << bits) - 1)
            {
                return 0xFFFF;
            }

            return ((v << 16) + 0x8000) >> bits;
        }

        if (bits >= 16)
        {
            return v;
        }

        var negative = v < 0;
        if (negative)
        {
            v = -v;
        }

        int u;
        if (v == 0)
        {
            u = 0;
        }
        else if (v >= (1 << (bits - 1)) - 1)
        {
            u = 0x7FFF;
        }
        else
        {
            u = ((v << 15) + 0x4000) >> (bits - 1);
        }

        return negative ? -u : u;
    }

    private static Half Finish(int v, bool signed)
    {
        ushort h;
        if (!signed)
        {
            h = (ushort)((v * 31) >> 6);
        }
        else
        {
            h = v < 0 ? (ushort)(0x8000 | ((-v * 31) >> 5)) : (ushort)((v * 31) >> 5);
        }

        return BitConverter.UInt16BitsToHalf(h);
    }
}
