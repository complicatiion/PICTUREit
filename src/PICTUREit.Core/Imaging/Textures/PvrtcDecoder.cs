using System.Buffers.Binary;

namespace PICTUREit.Core.Imaging.Textures;

/// <summary>
/// PVRTC 1 (2 and 4 bits per pixel) decoder, written from the published format description: two low-resolution colour
/// images (A, B) are bilinearly upscaled and blended per pixel with the stored modulation values. Blocks are in Morton order.
/// </summary>
public static class PvrtcDecoder
{
    /// <summary>Decodes a whole PVRTC image into RGBA8 (width × height × 4).</summary>
    public static void Decode(ReadOnlySpan<byte> data, int width, int height, bool twoBpp, Span<byte> rgba)
    {
        var bw = twoBpp ? 8 : 4;
        const int bh = 4;
        var blocksX = Math.Max(2, (width + bw - 1) / bw);
        var blocksY = Math.Max(2, (height + bh - 1) / bh);

        var colorA = new int[blocksX * blocksY * 4];
        var colorB = new int[blocksX * blocksY * 4];
        var modulation = new uint[blocksX * blocksY];
        var flags = new bool[blocksX * blocksY];
        for (var by = 0; by < blocksY; by++)
        {
            for (var bx = 0; bx < blocksX; bx++)
            {
                var offset = (int)Twiddle(bx, by, blocksX, blocksY) * 8;
                if (offset + 8 > data.Length)
                {
                    continue;
                }

                var mod = BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
                var color = BinaryPrimitives.ReadUInt32LittleEndian(data[(offset + 4)..]);
                var i = by * blocksX + bx;
                modulation[i] = mod;
                flags[i] = (color & 1) != 0;
                // Colour A: low half (blue has 4 bits, bit 0 is the mode flag); colour B: high half.
                UnpackLow((int)(color & 0xFFFF), colorA.AsSpan(i * 4, 4));
                UnpackHigh((int)(color >> 16), colorB.AsSpan(i * 4, 4));
            }
        }

        Span<int> a = stackalloc int[4];
        Span<int> b = stackalloc int[4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                Interpolate(colorA, x, y, bw, bh, blocksX, blocksY, a);
                Interpolate(colorB, x, y, bw, bh, blocksX, blocksY, b);
                var bxi = x / bw;
                var byi = y / bh;
                var block = byi * blocksX + bxi;
                var (mod, punch) = Modulation(modulation, flags, block, x % bw, y % bh, twoBpp, blocksX, blocksY, bxi, byi);
                var o = (y * width + x) * 4;
                // a/b are 5-bit colour (alpha 4-bit) scaled by the interpolation weight sum (bw * bh).
                var scale = bw * bh * 8;
                for (var ch = 0; ch < 3; ch++)
                {
                    var v = (a[ch] * (8 - mod) + b[ch] * mod) * 255 / (scale * 31);
                    rgba[o + ch] = (byte)Math.Clamp(v, 0, 255);
                }

                var alpha = (a[3] * (8 - mod) + b[3] * mod) * 255 / (scale * 15);
                rgba[o + 3] = punch ? (byte)0 : (byte)Math.Clamp(alpha, 0, 255);
            }
        }
    }

    private static void UnpackHigh(int c, Span<int> o)
    {
        if ((c & 0x8000) != 0)
        {
            o[0] = (c >> 10) & 31;
            o[1] = (c >> 5) & 31;
            o[2] = c & 31;
            o[3] = 15;
        }
        else
        {
            o[0] = Ext4((c >> 8) & 15);
            o[1] = Ext4((c >> 4) & 15);
            o[2] = Ext4(c & 15);
            o[3] = ((c >> 12) & 7) << 1;
        }
    }

    private static void UnpackLow(int c, Span<int> o)
    {
        if ((c & 0x8000) != 0)
        {
            o[0] = (c >> 10) & 31;
            o[1] = (c >> 5) & 31;
            o[2] = Ext4((c >> 1) & 15);
            o[3] = 15;
        }
        else
        {
            o[0] = Ext4((c >> 8) & 15);
            o[1] = Ext4((c >> 4) & 15);
            var b3 = (c >> 1) & 7;
            o[2] = (b3 << 2) | (b3 >> 1);
            o[3] = ((c >> 12) & 7) << 1;
        }
    }

    private static int Ext4(int v) => (v << 1) | (v >> 3);

    private static void Interpolate(int[] colors, int x, int y, int bw, int bh, int blocksX, int blocksY, Span<int> result)
    {
        var px = x - bw / 2;
        var py = y - bh / 2;
        var x0 = FloorDiv(px, bw);
        var y0 = FloorDiv(py, bh);
        var fx = px - x0 * bw;
        var fy = py - y0 * bh;
        var x1 = x0 + 1;
        var y1 = y0 + 1;
        x0 = Wrap(x0, blocksX);
        x1 = Wrap(x1, blocksX);
        y0 = Wrap(y0, blocksY);
        y1 = Wrap(y1, blocksY);
        for (var ch = 0; ch < 4; ch++)
        {
            var p = colors[(y0 * blocksX + x0) * 4 + ch];
            var q = colors[(y0 * blocksX + x1) * 4 + ch];
            var r = colors[(y1 * blocksX + x0) * 4 + ch];
            var s = colors[(y1 * blocksX + x1) * 4 + ch];
            result[ch] = p * (bw - fx) * (bh - fy) + q * fx * (bh - fy) + r * (bw - fx) * fy + s * fx * fy;
        }
    }

    private static (int Mod, bool Punch) Modulation(uint[] modulation, bool[] flags, int block, int x, int y, bool twoBpp,
        int blocksX, int blocksY, int bx, int by)
    {
        var bits = modulation[block];
        var flag = flags[block];
        if (!twoBpp)
        {
            var code = (int)(bits >> ((y * 4 + x) * 2)) & 3;
            if (!flag)
            {
                return (code switch { 0 => 0, 1 => 3, 2 => 5, _ => 8 }, false);
            }

            return code switch { 0 => (0, false), 1 => (4, false), 2 => (4, true), _ => (8, false) };
        }

        if (!flag)
        {
            return (((bits >> (y * 8 + x)) & 1) != 0 ? 8 : 0, false);
        }

        // Interpolated 2bpp mode: values stored on a checkerboard; the others are averaged from their neighbours.
        // Bit 0 and bit 20 select the filter (both, horizontal, vertical); bit 20 also stands in for bit 0.
        var filter = (bits & 1) == 0 ? 0 : ((bits >> 20) & 1) == 0 ? 1 : 2;
        if (((x ^ y) & 1) == 0)
        {
            return (Stored2Bpp(Fix(bits), x, y), false);
        }

        int Value(int dx, int dy)
        {
            var nx = x + dx;
            var ny = y + dy;
            var nbx = bx;
            var nby = by;
            if (nx < 0) { nx += 8; nbx = Wrap(bx - 1, blocksX); }
            if (nx >= 8) { nx -= 8; nbx = Wrap(bx + 1, blocksX); }
            if (ny < 0) { ny += 4; nby = Wrap(by - 1, blocksY); }
            if (ny >= 4) { ny -= 4; nby = Wrap(by + 1, blocksY); }
            var neighbour = nby * blocksX + nbx;
            var m = modulation[neighbour];
            return flags[neighbour] ? Stored2Bpp(Fix(m), nx, ny) : (((m >> (ny * 8 + nx)) & 1) != 0 ? 8 : 0);
        }

        return filter switch
        {
            1 => ((Value(-1, 0) + Value(1, 0) + 1) / 2, false),
            2 => ((Value(0, -1) + Value(0, 1) + 1) / 2, false),
            _ => ((Value(-1, 0) + Value(1, 0) + Value(0, -1) + Value(0, 1) + 2) / 4, false)
        };
    }

    private static uint Fix(uint bits) => bits | ((bits >> 20) & 1);

    private static int Stored2Bpp(uint bits, int x, int y)
    {
        var index = (y * 8 + x) / 2;
        var code = (int)(bits >> (index * 2)) & 3;
        return code switch { 0 => 0, 1 => 3, 2 => 5, _ => 8 };
    }

    private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    private static int Wrap(int v, int n) => ((v % n) + n) % n;

    /// <summary>Morton index (Y in the even bits), longer side's extra bits appended.</summary>
    internal static uint Twiddle(int x, int y, int width, int height)
    {
        var minBits = Math.Min(Log2(width), Log2(height));
        uint result = 0;
        for (var i = 0; i < minBits; i++)
        {
            result |= (uint)(((y >> i) & 1) << (2 * i));
            result |= (uint)(((x >> i) & 1) << (2 * i + 1));
        }

        var rest = width > height ? x >> minBits : y >> minBits;
        return result | (uint)(rest << (2 * minBits));
    }

    private static int Log2(int v)
    {
        var r = 0;
        while ((1 << (r + 1)) <= v)
        {
            r++;
        }

        return r;
    }
}
