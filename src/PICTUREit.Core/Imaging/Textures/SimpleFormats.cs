using System.Buffers.Binary;
using System.Text;

namespace PICTUREit.Core.Imaging.Textures;

/// <summary>Own decoders for simple raster formats: TGA, QOI, PCX, Netpbm (PBM/PGM/PPM/PAM/PFM), SGI, Radiance HDR.</summary>
public static class SimpleFormats
{
    private static TextureImage Single(string container, TextureFormat format, TextureSurface surface) =>
        new((_, _, _) => surface) { Container = container, Format = format, Width = surface.Width, Height = surface.Height };

    private static TextureFormat Info(string name, bool alpha, bool hdr = false) =>
        new() { Name = name, Family = name, BytesPerBlock = 4, HasAlpha = alpha, Kind = hdr ? PixelKind.Hdr : PixelKind.Ldr };

    private static void CheckSize(long width, long height)
    {
        TextureLimits.CheckSize(width, height);
    }

    // ---------------- TGA ----------------

    public static TextureImage ReadTga(byte[] d)
    {
        if (d.Length < 18)
        {
            throw new ImageDecodeException("truncated");
        }

        int idLength = d[0], colorMapType = d[1], imageType = d[2];
        int cmFirst = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(3)), cmLength = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(5)), cmBits = d[7];
        int width = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(12)), height = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(14));
        TextureLimits.CheckCompressed(width, height, d.Length);
        int bits = d[16], descriptor = d[17];
        CheckSize(width, height);
        var rle = imageType is 9 or 10 or 11;
        var baseType = imageType & 7;
        if (baseType is not (1 or 2 or 3))
        {
            throw new ImageDecodeException("unsupported-format: TGA type " + imageType);
        }

        var pos = 18 + idLength;
        var palette = Array.Empty<byte>();
        if (colorMapType == 1)
        {
            var entryBytes = (cmBits + 7) / 8;
            palette = new byte[(cmFirst + cmLength) * 4];
            for (var i = 0; i < cmLength; i++)
            {
                ReadTgaPixel(d, pos + i * entryBytes, cmBits, palette.AsSpan((cmFirst + i) * 4, 4), false);
            }

            pos += cmLength * entryBytes;
        }

        var pixelBytes = (bits + 7) / 8;
        var alphaBits = descriptor & 15;
        var output = new byte[width * height * 4];
        var count = width * height;
        Span<byte> px = stackalloc byte[4];
        var index = 0;
        void Decode(int offset, Span<byte> target)
        {
            if (baseType == 1)
            {
                var entry = pixelBytes == 1 ? d[offset] : BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(offset));
                if (entry * 4 + 4 <= palette.Length)
                {
                    palette.AsSpan(entry * 4, 4).CopyTo(target);
                }
            }
            else if (baseType == 3)
            {
                target[0] = target[1] = target[2] = d[offset];
                target[3] = bits == 16 ? d[offset + 1] : (byte)255;
            }
            else
            {
                ReadTgaPixel(d, offset, bits, target, alphaBits > 0);
            }
        }

        while (index < count && pos < d.Length)
        {
            if (rle)
            {
                var header = d[pos++];
                var run = (header & 0x7F) + 1;
                if ((header & 0x80) != 0)
                {
                    if (pos + pixelBytes > d.Length)
                    {
                        break;
                    }

                    Decode(pos, px);
                    pos += pixelBytes;
                    for (var i = 0; i < run && index < count; i++, index++)
                    {
                        px.CopyTo(output.AsSpan(index * 4, 4));
                    }
                }
                else
                {
                    for (var i = 0; i < run && index < count && pos + pixelBytes <= d.Length; i++, index++)
                    {
                        Decode(pos, output.AsSpan(index * 4, 4));
                        pos += pixelBytes;
                    }
                }
            }
            else
            {
                if (pos + pixelBytes > d.Length)
                {
                    break;
                }

                Decode(pos, output.AsSpan(index * 4, 4));
                pos += pixelBytes;
                index++;
            }
        }

        // Origin: bit 5 = top, bit 4 = right.
        var flipY = (descriptor & 0x20) == 0;
        var flipX = (descriptor & 0x10) != 0;
        if (flipY || flipX)
        {
            var copy = new byte[output.Length];
            for (var y = 0; y < height; y++)
            {
                var sy = flipY ? height - 1 - y : y;
                for (var x = 0; x < width; x++)
                {
                    var sx = flipX ? width - 1 - x : x;
                    output.AsSpan((sy * width + sx) * 4, 4).CopyTo(copy.AsSpan((y * width + x) * 4, 4));
                }
            }

            output = copy;
        }

        // Many 32-bit TGAs declare alpha bits but store 0 everywhere: then treat as opaque.
        var hasAlpha = (alphaBits > 0 || (baseType == 1 && cmBits == 32)) && AnyNonZeroAlpha(output);
        if (!hasAlpha)
        {
            for (var i = 3; i < output.Length; i += 4)
            {
                output[i] = 255;
            }
        }

        var name = baseType switch { 1 => "TGA (palette)", 3 => "TGA (grey)", _ => $"TGA {bits} bit" } + (rle ? " RLE" : "");
        return Single("TGA", Info(name, hasAlpha), new TextureSurface { Width = width, Height = height, Rgba8 = output });
    }

    private static bool AnyNonZeroAlpha(byte[] rgba)
    {
        for (var i = 3; i < rgba.Length; i += 4)
        {
            if (rgba[i] != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static void ReadTgaPixel(byte[] d, int offset, int bits, Span<byte> o, bool alpha)
    {
        switch (bits)
        {
            case 15:
            case 16:
            {
                var v = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(offset));
                o[0] = (byte)(((v >> 10) & 31) * 255 / 31);
                o[1] = (byte)(((v >> 5) & 31) * 255 / 31);
                o[2] = (byte)((v & 31) * 255 / 31);
                o[3] = bits == 16 && alpha ? (v & 0x8000) != 0 ? (byte)255 : (byte)0 : (byte)255;
                break;
            }
            case 24:
                o[0] = d[offset + 2];
                o[1] = d[offset + 1];
                o[2] = d[offset];
                o[3] = 255;
                break;
            case 32:
                o[0] = d[offset + 2];
                o[1] = d[offset + 1];
                o[2] = d[offset];
                o[3] = d[offset + 3];
                break;
            default:
                o[0] = o[1] = o[2] = d[offset];
                o[3] = 255;
                break;
        }
    }

    // ---------------- QOI ----------------

    public static bool IsQoi(ReadOnlySpan<byte> d) => d.Length >= 22 && d[0] == 'q' && d[1] == 'o' && d[2] == 'i' && d[3] == 'f';

    public static TextureImage ReadQoi(byte[] d)
    {
        TextureLimits.CheckCompressed(BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(4)), BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(8)), d.Length, 62);
        var width = (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(4));
        var height = (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(8));
        var channels = d[12];
        CheckSize(width, height);
        var output = new byte[width * height * 4];
        Span<byte> index = stackalloc byte[256];
        byte r = 0, g = 0, b = 0, a = 255;
        var pos = 14;
        var run = 0;
        for (var i = 0; i < width * height; i++)
        {
            if (run > 0)
            {
                run--;
            }
            else if (pos < d.Length - 8)
            {
                var op = d[pos++];
                if (op == 0xFE)
                {
                    r = d[pos++];
                    g = d[pos++];
                    b = d[pos++];
                }
                else if (op == 0xFF)
                {
                    r = d[pos++];
                    g = d[pos++];
                    b = d[pos++];
                    a = d[pos++];
                }
                else
                {
                    switch (op >> 6)
                    {
                        case 0:
                            r = index[op * 4];
                            g = index[op * 4 + 1];
                            b = index[op * 4 + 2];
                            a = index[op * 4 + 3];
                            break;
                        case 1:
                            r += (byte)(((op >> 4) & 3) - 2);
                            g += (byte)(((op >> 2) & 3) - 2);
                            b += (byte)((op & 3) - 2);
                            break;
                        case 2:
                        {
                            var b2 = d[pos++];
                            var vg = (op & 0x3F) - 32;
                            r += (byte)(vg - 8 + ((b2 >> 4) & 15));
                            g += (byte)vg;
                            b += (byte)(vg - 8 + (b2 & 15));
                            break;
                        }
                        default:
                            run = op & 0x3F;
                            break;
                    }
                }

                var h = (r * 3 + g * 5 + b * 7 + a * 11) % 64;
                index[h * 4] = r;
                index[h * 4 + 1] = g;
                index[h * 4 + 2] = b;
                index[h * 4 + 3] = a;
            }

            output[i * 4] = r;
            output[i * 4 + 1] = g;
            output[i * 4 + 2] = b;
            output[i * 4 + 3] = a;
        }

        return Single("QOI", Info(channels == 4 ? "QOI RGBA" : "QOI RGB", channels == 4), new TextureSurface { Width = width, Height = height, Rgba8 = output });
    }

    // ---------------- PCX ----------------

    public static bool IsPcx(ReadOnlySpan<byte> d) => d.Length > 128 && d[0] == 0x0A && d[2] == 1 && d[3] is 1 or 2 or 4 or 8;

    public static TextureImage ReadPcx(byte[] d)
    {
        int bits = d[3];
        int xMin = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(4)), yMin = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(6));
        int xMax = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(8)), yMax = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(10));
        int planes = d[65], bytesPerLine = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(66));
        var width = xMax - xMin + 1;
        var height = yMax - yMin + 1;
        TextureLimits.CheckCompressed(width, height, d.Length, 64);
        CheckSize(width, height);
        var scan = new byte[bytesPerLine * planes];
        var output = new byte[width * height * 4];
        var pos = 128;
        byte[]? vgaPalette = null;
        if (bits == 8 && planes == 1 && d.Length >= 769 && d[^769] == 0x0C)
        {
            vgaPalette = d.AsSpan(d.Length - 768, 768).ToArray();
        }

        for (var y = 0; y < height; y++)
        {
            var n = 0;
            while (n < scan.Length && pos < d.Length)
            {
                var b = d[pos++];
                if ((b & 0xC0) == 0xC0 && pos < d.Length)
                {
                    var count = b & 0x3F;
                    var value = d[pos++];
                    for (var i = 0; i < count && n < scan.Length; i++)
                    {
                        scan[n++] = value;
                    }
                }
                else
                {
                    scan[n++] = b;
                }
            }

            for (var x = 0; x < width; x++)
            {
                var o = (y * width + x) * 4;
                output[o + 3] = 255;
                if (bits == 8 && planes >= 3)
                {
                    output[o] = scan[x];
                    output[o + 1] = scan[bytesPerLine + x];
                    output[o + 2] = scan[2 * bytesPerLine + x];
                    if (planes == 4)
                    {
                        output[o + 3] = scan[3 * bytesPerLine + x];
                    }
                }
                else if (bits == 8)
                {
                    var i = scan[x];
                    if (vgaPalette is not null)
                    {
                        output[o] = vgaPalette[i * 3];
                        output[o + 1] = vgaPalette[i * 3 + 1];
                        output[o + 2] = vgaPalette[i * 3 + 2];
                    }
                    else
                    {
                        output[o] = output[o + 1] = output[o + 2] = i;
                    }
                }
                else
                {
                    // 1/2/4 bit planar (EGA): combine bits of every plane into a palette index.
                    var index = 0;
                    for (var p = 0; p < planes; p++)
                    {
                        var bitIndex = x * bits;
                        var v = (scan[p * bytesPerLine + bitIndex / 8] >> (8 - bits - bitIndex % 8)) & ((1 << bits) - 1);
                        index |= v << (p * bits);
                    }

                    if (planes * bits == 1)
                    {
                        output[o] = output[o + 1] = output[o + 2] = index != 0 ? (byte)255 : (byte)0;
                    }
                    else
                    {
                        output[o] = d[16 + index * 3];
                        output[o + 1] = d[16 + index * 3 + 1];
                        output[o + 2] = d[16 + index * 3 + 2];
                    }
                }
            }
        }

        return Single("PCX", Info($"PCX {bits * planes} bit", planes == 4), new TextureSurface { Width = width, Height = height, Rgba8 = output });
    }

    // ---------------- Netpbm ----------------

    public static bool IsNetpbm(ReadOnlySpan<byte> d) => d.Length > 3 && d[0] == 'P' && d[1] is (byte)'1' or (byte)'2' or (byte)'3' or (byte)'4' or (byte)'5' or (byte)'6' or (byte)'7' or (byte)'F' or (byte)'f';

    public static TextureImage ReadNetpbm(byte[] d)
    {
        var type = (char)d[1];
        var pos = 2;
        string Token()
        {
            while (pos < d.Length)
            {
                if (d[pos] == '#')
                {
                    while (pos < d.Length && d[pos] != '\n')
                    {
                        pos++;
                    }
                }
                else if (char.IsWhiteSpace((char)d[pos]))
                {
                    pos++;
                }
                else
                {
                    break;
                }
            }

            var start = pos;
            while (pos < d.Length && !char.IsWhiteSpace((char)d[pos]))
            {
                pos++;
            }

            return Encoding.ASCII.GetString(d, start, pos - start);
        }

        int width, height, depth, maxValue;
        var tupleType = "";
        if (type == '7')
        {
            width = height = depth = maxValue = 0;
            while (true)
            {
                var token = Token();
                if (token is "ENDHDR" or "")
                {
                    break;
                }

                switch (token)
                {
                    case "WIDTH": width = int.Parse(Token()); break;
                    case "HEIGHT": height = int.Parse(Token()); break;
                    case "DEPTH": depth = int.Parse(Token()); break;
                    case "MAXVAL": maxValue = int.Parse(Token()); break;
                    case "TUPLTYPE": tupleType = Token(); break;
                }
            }
        }
        else
        {
            width = int.Parse(Token());
            height = int.Parse(Token());
            maxValue = type is '1' or '4' ? 1 : type is 'F' or 'f' ? 1 : int.Parse(Token());
            depth = type is '3' or '6' or 'F' ? 3 : 1;
            if (type is 'F' or 'f')
            {
                Token(); // scale (sign = endianness) is read below
            }
        }

        TextureLimits.CheckCompressed(width, height, d.Length, 8);
        pos++; // single whitespace after the header

        if (type is 'F' or 'f')
        {
            // PFM: floats, bottom-to-top; negative scale = little endian.
            var header = Encoding.ASCII.GetString(d, 0, Math.Min(d.Length, 128)).Split((char[])['\n', ' ', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var little = header.Length > 3 && double.TryParse(header[3], System.Globalization.CultureInfo.InvariantCulture, out var scale) && scale < 0;
            var channels = type == 'F' ? 3 : 1;
            var f = new float[width * height * 4];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var o = ((height - 1 - y) * width + x) * 4;
                    for (var c = 0; c < channels; c++)
                    {
                        var i = pos + ((y * width + x) * channels + c) * 4;
                        if (i + 4 > d.Length)
                        {
                            break;
                        }

                        var v = little ? BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(i)) : BinaryPrimitives.ReadSingleBigEndian(d.AsSpan(i));
                        f[o + c] = v;
                    }

                    if (channels == 1)
                    {
                        f[o + 1] = f[o + 2] = f[o];
                    }

                    f[o + 3] = 1;
                }
            }

            return Single("PFM", Info("PFM float", false, hdr: true), new TextureSurface { Width = width, Height = height, RgbaF = f });
        }

        var output = new byte[width * height * 4];
        var ascii = type is '1' or '2' or '3';
        var wide = maxValue > 255;
        Span<int> values = stackalloc int[4];
        for (var i = 0; i < width * height; i++)
        {
            var o = i * 4;
            output[o + 3] = 255;
            if (type is '1' or '4')
            {
                int bit;
                if (type == '1')
                {
                    bit = int.Parse(Token());
                }
                else
                {
                    var rowBytes = (width + 7) / 8;
                    var y = i / width;
                    var x = i % width;
                    var index = pos + y * rowBytes + x / 8;
                    bit = index < d.Length ? (d[index] >> (7 - x % 8)) & 1 : 0;
                }

                output[o] = output[o + 1] = output[o + 2] = bit == 1 ? (byte)0 : (byte)255;
                continue;
            }

            values.Clear();
            for (var c = 0; c < depth && c < 4; c++)
            {
                if (ascii)
                {
                    values[c] = int.Parse(Token());
                }
                else
                {
                    var index = pos + (i * depth + c) * (wide ? 2 : 1);
                    values[c] = index + (wide ? 1 : 0) < d.Length ? wide ? BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(index)) : d[index] : 0;
                }

                values[c] = values[c] * 255 / Math.Max(1, maxValue);
            }

            switch (depth)
            {
                case 1: output[o] = output[o + 1] = output[o + 2] = (byte)values[0]; break;
                case 2: output[o] = output[o + 1] = output[o + 2] = (byte)values[0]; output[o + 3] = (byte)values[1]; break;
                default:
                    output[o] = (byte)values[0];
                    output[o + 1] = (byte)values[1];
                    output[o + 2] = (byte)values[2];
                    if (depth >= 4)
                    {
                        output[o + 3] = (byte)values[3];
                    }

                    break;
            }
        }

        var name = type switch { '1' or '4' => "PBM", '2' or '5' => "PGM", '3' or '6' => "PPM", _ => "PAM " + tupleType };
        return Single(name.Split(' ')[0], Info(name.Trim(), depth is 2 or 4), new TextureSurface { Width = width, Height = height, Rgba8 = output });
    }

    // ---------------- SGI ----------------

    public static bool IsSgi(ReadOnlySpan<byte> d) => d.Length > 512 && BinaryPrimitives.ReadUInt16BigEndian(d) == 474;

    public static TextureImage ReadSgi(byte[] d)
    {
        var rle = d[2] == 1;
        var bpc = d[3];
        int width = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(6)), height = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(8));
        TextureLimits.CheckCompressed(width, height, d.Length);
        int channels = Math.Max(1, (int)BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(10)));
        CheckSize(width, height);
        var output = new byte[width * height * 4];
        for (var i = 3; i < output.Length; i += 4)
        {
            output[i] = 255;
        }

        for (var c = 0; c < channels && c < 4; c++)
        {
            for (var y = 0; y < height; y++)
            {
                var row = new byte[width];
                if (rle)
                {
                    var tableIndex = y + c * height;
                    var start = (int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(512 + tableIndex * 4));
                    var pos = start;
                    var x = 0;
                    while (x < width && pos < d.Length)
                    {
                        var b = d[pos];
                        pos += bpc;
                        var count = b & 0x7F;
                        if (count == 0)
                        {
                            break;
                        }

                        if ((b & 0x80) != 0)
                        {
                            for (var i = 0; i < count && x < width && pos < d.Length; i++, pos += bpc)
                            {
                                row[x++] = d[pos];
                            }
                        }
                        else if (pos < d.Length)
                        {
                            var v = d[pos];
                            pos += bpc;
                            for (var i = 0; i < count && x < width; i++)
                            {
                                row[x++] = v;
                            }
                        }
                    }
                }
                else
                {
                    var start = 512 + ((c * height + y) * width) * bpc;
                    for (var x = 0; x < width && start + x * bpc < d.Length; x++)
                    {
                        row[x] = d[start + x * bpc];
                    }
                }

                var oy = height - 1 - y;
                for (var x = 0; x < width; x++)
                {
                    var o = (oy * width + x) * 4;
                    if (channels < 3)
                    {
                        if (c == 0)
                        {
                            output[o] = output[o + 1] = output[o + 2] = row[x];
                        }
                        else
                        {
                            output[o + 3] = row[x];
                        }
                    }
                    else
                    {
                        output[o + c] = row[x];
                    }
                }
            }
        }

        return Single("SGI", Info($"SGI {channels} ch", channels is 2 or 4), new TextureSurface { Width = width, Height = height, Rgba8 = output });
    }

    // ---------------- Radiance HDR ----------------

    public static bool IsRadiance(ReadOnlySpan<byte> d) =>
        d.Length > 10 && (d.StartsWith("#?RADIANCE"u8) || d.StartsWith("#?RGBE"u8));

    public static TextureImage ReadRadiance(byte[] d)
    {
        var pos = 0;
        string Line()
        {
            var start = pos;
            while (pos < d.Length && d[pos] != '\n')
            {
                pos++;
            }

            var line = Encoding.ASCII.GetString(d, start, pos - start);
            pos++;
            return line;
        }

        while (pos < d.Length && Line().Length > 0)
        {
        }

        var size = Line().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (size.Length < 4)
        {
            throw new ImageDecodeException("invalid-header");
        }

        var height = int.Parse(size[1]);
        var width = int.Parse(size[3]);
        TextureLimits.CheckCompressed(width, height, d.Length);
        var flipY = size[0] == "+Y";
        CheckSize(width, height);
        var f = new float[width * height * 4];
        var scan = new byte[width * 4];
        for (var y = 0; y < height; y++)
        {
            if (width >= 8 && width < 32768 && pos + 4 <= d.Length && d[pos] == 2 && d[pos + 1] == 2 && (d[pos + 2] & 0x80) == 0)
            {
                pos += 4;
                for (var c = 0; c < 4; c++)
                {
                    var x = 0;
                    while (x < width && pos < d.Length)
                    {
                        int count = d[pos++];
                        if (count > 128)
                        {
                            count -= 128;
                            var v = pos < d.Length ? d[pos++] : (byte)0;
                            for (var i = 0; i < count && x < width; i++)
                            {
                                scan[(x++) * 4 + c] = v;
                            }
                        }
                        else
                        {
                            for (var i = 0; i < count && x < width && pos < d.Length; i++)
                            {
                                scan[(x++) * 4 + c] = d[pos++];
                            }
                        }
                    }
                }
            }
            else
            {
                var n = Math.Min(width * 4, d.Length - pos);
                Array.Copy(d, pos, scan, 0, Math.Max(0, n));
                pos += width * 4;
            }

            var oy = flipY ? height - 1 - y : y;
            for (var x = 0; x < width; x++)
            {
                var e = scan[x * 4 + 3];
                var o = (oy * width + x) * 4;
                if (e == 0)
                {
                    f[o] = f[o + 1] = f[o + 2] = 0;
                }
                else
                {
                    var scale = MathF.Pow(2, e - 136);
                    f[o] = scan[x * 4] * scale;
                    f[o + 1] = scan[x * 4 + 1] * scale;
                    f[o + 2] = scan[x * 4 + 2] * scale;
                }

                f[o + 3] = 1;
            }
        }

        return Single("HDR", Info("Radiance RGBE", false, hdr: true), new TextureSurface { Width = width, Height = height, RgbaF = f });
    }
}
