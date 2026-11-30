using System.Globalization;
using System.Text;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Core.Luts;

public enum LutFileFormat
{
    /// <summary>Adobe/Resolve .cube (3D, size of the LUT).</summary>
    Cube,

    /// <summary>Hald CLUT PNG (level 8 = 64³, 512×512).</summary>
    Hald,

    /// <summary>Unity strip: N slices side by side (N²×N), green grows upward (texture origin bottom-left).</summary>
    UnityStrip,

    /// <summary>Unreal Engine strip: 16 slices (256×16), green grows downward.</summary>
    UnrealStrip
}

public sealed class LutFormatException(string message) : Exception(message);

/// <summary>Reads and writes LUTs: .cube (1D/3D), Hald CLUT and Unity/Unreal LUT strips (PNG).</summary>
public static class LutFormats
{
    public static readonly IReadOnlySet<string> ImportExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".cube", ".png" };

    /// <summary>Loads any supported LUT file (format detected from extension and image size).</summary>
    public static Lut3D Load(string path)
    {
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".cube", StringComparison.OrdinalIgnoreCase))
        {
            return ParseCube(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path));
        }

        if (string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase))
        {
            using var decoded = ImageDecoder.Decode(path, new DecodeOptions { ApplyOrientation = false, ReadMetadata = false });
            var lut = FromImage(decoded.Bitmap);
            lut.Title ??= Path.GetFileNameWithoutExtension(path);
            return lut;
        }

        throw new LutFormatException("unsupported");
    }

    // ------------------------------------------------------------------------------------------------ .cube

    public static Lut3D ParseCube(string text, string? fallbackTitle = null)
    {
        int size3 = 0, size1 = 0;
        string? title = null;
        float[] min = [0, 0, 0], max = [1, 1, 1];
        var values = new List<float>(35_937 * 3);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var keyword = parts[0].ToUpperInvariant();
            switch (keyword)
            {
                case "TITLE":
                    title = line[5..].Trim().Trim('"');
                    continue;
                case "LUT_3D_SIZE":
                    size3 = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    continue;
                case "LUT_1D_SIZE":
                    size1 = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    continue;
                case "DOMAIN_MIN":
                    min = [F(parts[1]), F(parts[2]), F(parts[3])];
                    continue;
                case "DOMAIN_MAX":
                    max = [F(parts[1]), F(parts[2]), F(parts[3])];
                    continue;
                case "LUT_3D_INPUT_RANGE":
                case "LUT_1D_INPUT_RANGE":
                    min = [F(parts[1]), F(parts[1]), F(parts[1])];
                    max = [F(parts[2]), F(parts[2]), F(parts[2])];
                    continue;
            }

            if (char.IsLetter(line[0]))
            {
                // Unknown keyword (e.g. from newer writers) – ignored.
                continue;
            }

            if (parts.Length < 3)
            {
                throw new LutFormatException("bad-line");
            }

            values.Add(F(parts[0]));
            values.Add(F(parts[1]));
            values.Add(F(parts[2]));
        }

        if (size3 > 0)
        {
            if (size3 < 2 || size3 > 256 || values.Count != size3 * size3 * size3 * 3)
            {
                throw new LutFormatException("size");
            }

            // Output values are not rescaled (DOMAIN describes the input); clamp to 0 … 1.
            var data = values.Select(v => Math.Clamp(v, 0f, 1f)).ToArray();
            var lut = new Lut3D(size3, data) { Title = title ?? fallbackTitle };
            if (min.Any(v => v != 0) || max.Any(v => v != 1))
            {
                // Input domain other than 0 … 1: resample so that 0 … 1 maps to the domain.
                var source = lut;
                lut = Lut3D.FromFunction(size3, (r, g, b) => source.Sample(
                    (r - min[0]) / Math.Max(1e-6f, max[0] - min[0]),
                    (g - min[1]) / Math.Max(1e-6f, max[1] - min[1]),
                    (b - min[2]) / Math.Max(1e-6f, max[2] - min[2])));
                lut.Title = title ?? fallbackTitle;
            }

            return lut;
        }

        if (size1 > 0)
        {
            if (size1 < 2 || size1 > 65536 || values.Count != size1 * 3)
            {
                throw new LutFormatException("size");
            }

            var curve = values.ToArray();
            float Curve(float v, int channel)
            {
                var pos = Math.Clamp((v - min[channel]) / Math.Max(1e-6f, max[channel] - min[channel]), 0f, 1f) * (size1 - 1);
                var i = Math.Min((int)pos, size1 - 2);
                var t = pos - i;
                return Math.Clamp(curve[i * 3 + channel] + (curve[(i + 1) * 3 + channel] - curve[i * 3 + channel]) * t, 0f, 1f);
            }

            var lut = Lut3D.FromFunction(33, (r, g, b) => (Curve(r, 0), Curve(g, 1), Curve(b, 2)));
            lut.Title = title ?? fallbackTitle;
            return lut;
        }

        throw new LutFormatException("no-size");
    }

    public static string WriteCube(Lut3D lut, string? title = null)
    {
        var sb = new StringBuilder(lut.Size * lut.Size * lut.Size * 30 + 200);
        sb.Append("# Created with PICTUREit\n");
        sb.Append("TITLE \"").Append((title ?? lut.Title ?? "PICTUREit LUT").Replace("\"", "'")).Append("\"\n");
        sb.Append("LUT_3D_SIZE ").Append(lut.Size.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("DOMAIN_MIN 0.0 0.0 0.0\nDOMAIN_MAX 1.0 1.0 1.0\n");
        var d = lut.Data;
        for (var i = 0; i < d.Length; i += 3)
        {
            sb.Append(d[i].ToString("0.000000", CultureInfo.InvariantCulture)).Append(' ')
                .Append(d[i + 1].ToString("0.000000", CultureInfo.InvariantCulture)).Append(' ')
                .Append(d[i + 2].ToString("0.000000", CultureInfo.InvariantCulture)).Append('\n');
        }

        return sb.ToString();
    }

    private static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------------------------------------ images

    /// <summary>Detects Hald CLUT (square, side = L³) or a strip (width = N², height = N).</summary>
    public static unsafe Lut3D FromImage(SKBitmap bitmap)
    {
        var w = bitmap.Width;
        var h = bitmap.Height;
        using var straight = ToUnpremul(bitmap);
        var p = (byte*)straight.GetPixels();
        var rowBytes = straight.RowBytes;
        (float R, float G, float B) Pixel(int x, int y)
        {
            var px = p + (long)y * rowBytes + x * 4;
            return (px[2] / 255f, px[1] / 255f, px[0] / 255f);
        }

        if (w == h)
        {
            for (var level = 2; level <= 16; level++)
            {
                if (level * level * level != w)
                {
                    continue;
                }

                var n = level * level;
                var data = new float[n * n * n * 3];
                for (var i = 0; i < n * n * n; i++)
                {
                    var (r, g, b) = Pixel(i % w, i / w);
                    data[i * 3] = r;
                    data[i * 3 + 1] = g;
                    data[i * 3 + 2] = b;
                }

                return new Lut3D(n, data);
            }
        }

        if (h >= 2 && w == h * h)
        {
            // Strip: Unreal has green growing downward (top-left is black), Unity upward (top-left is green).
            var greenUp = Pixel(0, 0).G > Pixel(0, h - 1).G;
            var n = h;
            var data = new float[n * n * n * 3];
            for (var b = 0; b < n; b++)
            for (var g = 0; g < n; g++)
            for (var r = 0; r < n; r++)
            {
                var y = greenUp ? n - 1 - g : g;
                var (or, og, ob) = Pixel(b * n + r, y);
                var i = ((b * n + g) * n + r) * 3;
                data[i] = or;
                data[i + 1] = og;
                data[i + 2] = ob;
            }

            return new Lut3D(n, data);
        }

        throw new LutFormatException("image-size");
    }

    /// <summary>Hald CLUT image of the given level (cube size level², image side level³).</summary>
    public static unsafe SKBitmap ToHald(Lut3D lut, int level = 8)
    {
        var n = level * level;
        var side = level * level * level;
        var source = lut.Size == n ? lut : lut.Resize(n);
        var bitmap = BitmapOps.Create(side, side, opaque: true);
        var p = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        for (var i = 0; i < n * n * n; i++)
        {
            var px = p + (long)(i / side) * rowBytes + (i % side) * 4;
            Store(px, source.Data, i * 3);
        }

        return bitmap;
    }

    /// <summary>Strip image (N² × N) for Unity (green up) or Unreal (green down).</summary>
    public static unsafe SKBitmap ToStrip(Lut3D lut, int size, bool greenUp)
    {
        var source = lut.Size == size ? lut : lut.Resize(size);
        var bitmap = BitmapOps.Create(size * size, size, opaque: true);
        var p = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        for (var b = 0; b < size; b++)
        for (var g = 0; g < size; g++)
        for (var r = 0; r < size; r++)
        {
            var y = greenUp ? size - 1 - g : g;
            var px = p + (long)y * rowBytes + (b * size + r) * 4;
            Store(px, source.Data, ((b * size + g) * size + r) * 3);
        }

        return bitmap;
    }

    private static unsafe void Store(byte* px, float[] data, int i)
    {
        px[0] = (byte)Math.Clamp((int)(data[i + 2] * 255f + 0.5f), 0, 255);
        px[1] = (byte)Math.Clamp((int)(data[i + 1] * 255f + 0.5f), 0, 255);
        px[2] = (byte)Math.Clamp((int)(data[i] * 255f + 0.5f), 0, 255);
        px[3] = 255;
    }

    private static SKBitmap ToUnpremul(SKBitmap source)
    {
        var target = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        using var pixmap = source.PeekPixels();
        pixmap.ReadPixels(target.Info, target.GetPixels(), target.RowBytes, 0, 0);
        return target;
    }

    /// <summary>Writes a LUT in the chosen format; returns the file extension used.</summary>
    public static void Save(Lut3D lut, string path, LutFileFormat format, int cubeSize = 33)
    {
        switch (format)
        {
            case LutFileFormat.Cube:
                File.WriteAllText(path, WriteCube(lut.Resize(cubeSize)));
                break;
            case LutFileFormat.Hald:
                WritePng(ToHald(lut, 8), path);
                break;
            case LutFileFormat.UnityStrip:
                WritePng(ToStrip(lut, 32, greenUp: true), path);
                break;
            case LutFileFormat.UnrealStrip:
                WritePng(ToStrip(lut, 16, greenUp: false), path);
                break;
        }
    }

    private static void WritePng(SKBitmap bitmap, string path)
    {
        using (bitmap)
        {
            File.WriteAllBytes(path, ImageEncoder.Encode(bitmap, OutputFormat.Png));
        }
    }

    public static string Extension(LutFileFormat format) => format == LutFileFormat.Cube ? ".cube" : ".png";
}
