using PICTUREit.Core.Imaging.Textures;
using SkiaSharp;

namespace PICTUREit.Core.Imaging.Analysis;

public enum ChannelMode
{
    Rgba,
    Rgb,
    Red,
    Green,
    Blue,
    Alpha,
    Luminance
}

/// <summary>How the analysis view shows a surface.</summary>
public sealed record AnalysisOptions
{
    public ChannelMode Channel { get; init; } = ChannelMode.Rgba;

    /// <summary>Exposure in EV (HDR surfaces, also usable on LDR to look into shadows).</summary>
    public float Exposure { get; init; }

    /// <summary>Treat the stored values as linear and encode them to sRGB for display.</summary>
    public bool ShowLinearAsSrgb { get; init; }

    /// <summary>Normal map: reconstruct Z from red/green (two-channel BC5/RG formats).</summary>
    public bool ReconstructNormalZ { get; init; }

    /// <summary>1 = normal, 3 = 3×3 tiling preview for seamless textures.</summary>
    public int Tiling { get; init; } = 1;

    public bool IsDefault => Channel == ChannelMode.Rgba && Exposure == 0 && !ShowLinearAsSrgb && !ReconstructNormalZ && Tiling == 1;
}

/// <summary>Renders a texture surface for the analysis view (channels, exposure, normal maps, tiling).</summary>
public static class AnalysisRenderer
{
    /// <summary>Upper bound for the tiled preview (longest side).</summary>
    public const int MaxTiledSize = 8192;

    public static unsafe SKBitmap Render(TextureSurface surface, AnalysisOptions options)
    {
        var w = surface.Width;
        var h = surface.Height;
        var tiles = Math.Clamp(options.Tiling, 1, 3);
        var bitmap = BitmapOps.Create(w, h);
        var dst = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        var gain = MathF.Pow(2, options.Exposure);
        var hdr = surface.RgbaF;
        var ldr = surface.Rgba8;

        Parallel.For(0, h, y =>
        {
            var row = dst + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                float r, g, b, a;
                if (hdr is not null)
                {
                    r = hdr[i] * gain;
                    g = hdr[i + 1] * gain;
                    b = hdr[i + 2] * gain;
                    a = hdr[i + 3];
                    // Linear HDR values are always encoded for display.
                    r = TextureImage.LinearToSrgb(Math.Clamp(Nan(r), 0, 1));
                    g = TextureImage.LinearToSrgb(Math.Clamp(Nan(g), 0, 1));
                    b = TextureImage.LinearToSrgb(Math.Clamp(Nan(b), 0, 1));
                }
                else
                {
                    r = ldr![i] / 255f;
                    g = ldr[i + 1] / 255f;
                    b = ldr[i + 2] / 255f;
                    a = ldr[i + 3] / 255f;
                    if (gain != 1)
                    {
                        r = TextureImage.LinearToSrgb(Math.Clamp(TextureImage.SrgbToLinear(r) * gain, 0, 1));
                        g = TextureImage.LinearToSrgb(Math.Clamp(TextureImage.SrgbToLinear(g) * gain, 0, 1));
                        b = TextureImage.LinearToSrgb(Math.Clamp(TextureImage.SrgbToLinear(b) * gain, 0, 1));
                    }

                    if (options.ShowLinearAsSrgb)
                    {
                        r = TextureImage.LinearToSrgb(r);
                        g = TextureImage.LinearToSrgb(g);
                        b = TextureImage.LinearToSrgb(b);
                    }
                }

                if (options.ReconstructNormalZ)
                {
                    var nx = r * 2 - 1;
                    var ny = g * 2 - 1;
                    var nz = MathF.Sqrt(Math.Max(0, 1 - nx * nx - ny * ny));
                    b = nz * 0.5f + 0.5f;
                }

                a = Math.Clamp(Nan(a), 0, 1);
                switch (options.Channel)
                {
                    case ChannelMode.Rgb:
                        a = 1;
                        break;
                    case ChannelMode.Red:
                        g = b = r;
                        a = 1;
                        break;
                    case ChannelMode.Green:
                        r = b = g;
                        a = 1;
                        break;
                    case ChannelMode.Blue:
                        r = g = b;
                        a = 1;
                        break;
                    case ChannelMode.Alpha:
                        r = g = b = a;
                        a = 1;
                        break;
                    case ChannelMode.Luminance:
                        r = g = b = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                        a = 1;
                        break;
                }

                var o = x * 4;
                row[o] = (byte)(Math.Clamp(b, 0, 1) * a * 255 + 0.5f);
                row[o + 1] = (byte)(Math.Clamp(g, 0, 1) * a * 255 + 0.5f);
                row[o + 2] = (byte)(Math.Clamp(r, 0, 1) * a * 255 + 0.5f);
                row[o + 3] = (byte)(a * 255 + 0.5f);
            }
        });
        bitmap.NotifyPixelsChanged();

        if (tiles == 1)
        {
            return bitmap;
        }

        // 3×3 tiling (scaled down when the result would be too large).
        var scale = Math.Min(1.0, MaxTiledSize / (double)(Math.Max(w, h) * tiles));
        var tw = Math.Max(1, (int)(w * scale));
        var th = Math.Max(1, (int)(h * scale));
        var tiled = BitmapOps.Create(tw * tiles, th * tiles);
        using (var canvas = new SKCanvas(tiled))
        using (var paint = new SKPaint { FilterQuality = scale < 1 ? SKFilterQuality.Medium : SKFilterQuality.None })
        {
            canvas.Clear(SKColors.Transparent);
            for (var ty = 0; ty < tiles; ty++)
            {
                for (var tx = 0; tx < tiles; tx++)
                {
                    canvas.DrawBitmap(bitmap, new SKRect(tx * tw, ty * th, (tx + 1) * tw, (ty + 1) * th), paint);
                }
            }
        }

        bitmap.Dispose();
        return tiled;
    }

    private static float Nan(float v) => float.IsNaN(v) ? 0 : v;

    /// <summary>Straight-alpha RGBA8 surface from a premultiplied BGRA bitmap (for ordinary images in the analysis view).</summary>
    public static unsafe TextureSurface FromBitmap(SKBitmap bitmap)
    {
        var w = bitmap.Width;
        var h = bitmap.Height;
        var rgba = new byte[w * h * 4];
        var src = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        for (var y = 0; y < h; y++)
        {
            var row = src + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var a = row[x * 4 + 3];
                var i = (y * w + x) * 4;
                if (a == 0)
                {
                    continue;
                }

                rgba[i] = (byte)Math.Min(255, row[x * 4 + 2] * 255 / a);
                rgba[i + 1] = (byte)Math.Min(255, row[x * 4 + 1] * 255 / a);
                rgba[i + 2] = (byte)Math.Min(255, row[x * 4] * 255 / a);
                rgba[i + 3] = a;
            }
        }

        return new TextureSurface { Width = w, Height = h, Rgba8 = rgba };
    }

    /// <summary>Pixel value text for the inspector: 8-bit, float and hex (LDR) or float (HDR).</summary>
    public static (string Rgba8, string Float, string Hex) Describe(TextureSurface surface, int x, int y)
    {
        var (r, g, b, a) = surface.Pixel(x, y);
        var f = FormattableString.Invariant($"{r:0.000}  {g:0.000}  {b:0.000}  {a:0.000}");
        if (surface.Pixel8(x, y) is { } p)
        {
            return ($"{p.R}  {p.G}  {p.B}  {p.A}", f, $"#{p.R:X2}{p.G:X2}{p.B:X2}{p.A:X2}");
        }

        return ("", f, "");
    }
}
