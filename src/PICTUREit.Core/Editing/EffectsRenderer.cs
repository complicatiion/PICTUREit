using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>
/// The "Effects" tab: clarity, blur (field, iris, tilt-shift; optional bokeh), glow, chromatic aberration, pixelate, posterize and grain.
/// Radii scale with the bitmap, so the small preview and the full export look the same. All effects run on the CPU with Skia.
/// </summary>
public static class EffectsRenderer
{
    /// <summary>Applies the effects; returns the same or a new bitmap (the input is disposed when replaced).
    /// On cancellation it stops early without throwing – the caller checks the token and discards the result.</summary>
    /// <param name="scale">Bitmap size relative to the full image (grain keeps its full-resolution size).</param>
    /// <param name="subjectMask">Subject mask (Alpha8, same size) for <see cref="Effects.ProtectSubject"/>; null = none.</param>
    public static SKBitmap Apply(SKBitmap bitmap, Effects fx, double scale, CancellationToken token = default, SKBitmap? subjectMask = null)
    {
        if (fx.IsNeutral)
        {
            return bitmap;
        }

        var size = Math.Min(bitmap.Width, bitmap.Height);
        if (fx.Clarity != 0)
        {
            bitmap = Replace(bitmap, Clarity(bitmap, fx.Clarity / 100f, Math.Max(1, size * 0.012f)));
        }

        if (token.IsCancellationRequested)
        {
            return bitmap; // caller checks the token and discards the result
        }

        if (fx.Blur > 0)
        {
            bitmap = ApplyBlur(bitmap, fx, size, fx.ProtectSubject ? subjectMask : null, token);
        }

        if (token.IsCancellationRequested)
        {
            return bitmap; // caller checks the token and discards the result
        }

        if (fx.Glow > 0)
        {
            Glow(bitmap, fx.Glow / 100f, Math.Max(1, size * 0.02f));
        }

        if (fx.ChromaticAberration > 0)
        {
            var (acx, acy) = fx.CenterOnFocus ? ((float)fx.LensFocus.X, (float)fx.LensFocus.Y) : (0.5f, 0.5f);
            bitmap = Replace(bitmap, Aberration(bitmap, fx.ChromaticAberration / 100f * 0.008f, acx, acy, fx.AberrationColors,
                fx.CenterOnFocus ? fx : null));
        }

        if (fx.Pixelate > 0)
        {
            bitmap = Replace(bitmap, Pixelate(bitmap, 1 + (int)(fx.Pixelate / 100f * size * 0.05f)));
        }

        if (fx.Posterize > 0)
        {
            Posterize(bitmap, (int)Math.Round(32 - fx.Posterize / 100f * 29));
        }

        if (fx.Grain > 0)
        {
            Grain(bitmap, fx.Grain / 100f, scale);
        }

        return bitmap;
    }

    /// <summary>Blur of the Effects tab: Gaussian (or boosted lens blur), bokeh discs, spin; masked by the focus area and the subject.</summary>
    private static unsafe SKBitmap ApplyBlur(SKBitmap bitmap, Effects fx, int size, SKBitmap? subject, CancellationToken token = default)
    {
        var w = bitmap.Width;
        var h = bitmap.Height;
        var sigma = Sigma(fx.Blur, size, 0.03f);
        // Halo-free input: the subject is replaced by the surrounding background before blurring.
        using var filled = subject is not null ? LocalRenderer.FillSubject(bitmap, subject) : null;
        var input = filled ?? bitmap;
        SKBitmap blurred;
        if (fx.BlurMode == BlurMode.Spin)
        {
            blurred = Spin(input, fx);
            if (!fx.MoreFoci.IsDefaultOrEmpty)
            {
                foreach (var spot in fx.MoreFoci)
                {
                    var next = Spin(blurred, fx.WithFocus(spot));
                    blurred.Dispose();
                    blurred = next;
                }
            }
        }
        else if (fx.BlurMode == BlurMode.Zoom)
        {
            blurred = MotionBlur.Zoom(input, (float)fx.FocusX * w, (float)fx.FocusY * h, fx.Blur / 100f * 0.45f, token);
        }
        else if (fx.BlurMode == BlurMode.Motion)
        {
            blurred = MotionBlur.Directional(input, fx.Blur / 100f * Math.Max(w, h) * 0.12f, fx.FocusAngle, token);
        }
        else
        {
            blurred = fx.Bokeh > 0 ? LensBlur(input, sigma, fx.Bokeh / 100f) : Blur(input, sigma);
            if (fx.LensBokeh)
            {
                LocalRenderer.AddBokeh(blurred, input, subject, sigma * 2.2f, Math.Max(0.35f, fx.Bokeh / 100f));
            }
        }

        if (fx.BlurMode == BlurMode.Field && subject is null)
        {
            return Replace(bitmap, blurred);
        }

        var m = subject is null ? null : (byte*)subject.GetPixels();
        var mRow = subject?.RowBytes ?? 0;
        BlendMasked(bitmap, blurred, (x, y) =>
        {
            var k = fx.BlurMode == BlurMode.Field ? 1f : fx.BlurMask(x, y, w, h);
            return m is null ? k : k * (1 - m[(long)y * mRow + x] / 255f);
        });
        blurred.Dispose();
        return bitmap;
    }

    /// <summary>Rotational blur around the focus point in the space of the (tilted) ellipse – spinning wheels.</summary>
    private static unsafe SKBitmap Spin(SKBitmap source, Effects fx)
    {
        var w = source.Width;
        var h = source.Height;
        var result = source.Copy();
        var unit = Math.Max(w, h) / 2f;
        var outer = (float)Math.Max(0.01, fx.FocusSize) * unit;
        var cx = (float)fx.FocusX * w;
        var cy = (float)fx.FocusY * h;
        var a = (float)(fx.FocusAngle * Math.PI / 180);
        var ca = MathF.Cos(a);
        var sa = MathF.Sin(a);
        var aspect = (float)Math.Clamp(fx.FocusAspect, 0.2, 1);
        var maxAngle = fx.Blur / 100f * 40f * MathF.PI / 180f;
        const int samples = 32;
        var rotations = new (float Cos, float Sin)[samples];
        for (var i = 0; i < samples; i++)
        {
            var t = (i / (samples - 1f) - 0.5f) * maxAngle;
            rotations[i] = (MathF.Cos(t), MathF.Sin(t));
        }

        var x0 = Math.Max(0, (int)(cx - outer - 1));
        var x1 = Math.Min(w, (int)(cx + outer + 2));
        var y0 = Math.Max(0, (int)(cy - outer - 1));
        var y1 = Math.Min(h, (int)(cy + outer + 2));
        var src = (byte*)source.GetPixels();
        var dst = (byte*)result.GetPixels();
        var rowBytes = source.RowBytes;
        Parallel.For(y0, y1, y =>
        {
            Span<float> acc = stackalloc float[4];
            for (var x = x0; x < x1; x++)
            {
                float dx = x - cx, dy = y - cy;
                var u = dx * ca + dy * sa;
                var v = (-dx * sa + dy * ca) / aspect;
                if (u * u + v * v > outer * outer)
                {
                    continue;
                }

                acc.Clear();
                foreach (var (rc, rs) in rotations)
                {
                    var ru = u * rc - v * rs;
                    var rv = (u * rs + v * rc) * aspect;
                    var sx = Math.Clamp(cx + ru * ca - rv * sa, 0, w - 1);
                    var sy = Math.Clamp(cy + ru * sa + rv * ca, 0, h - 1);
                    var ix = (int)sx;
                    var iy = (int)sy;
                    var jx = Math.Min(w - 1, ix + 1);
                    var jy = Math.Min(h - 1, iy + 1);
                    var fx2 = sx - ix;
                    var fy2 = sy - iy;
                    var p00 = src + (long)iy * rowBytes + ix * 4;
                    var p10 = src + (long)iy * rowBytes + jx * 4;
                    var p01 = src + (long)jy * rowBytes + ix * 4;
                    var p11 = src + (long)jy * rowBytes + jx * 4;
                    for (var c = 0; c < 4; c++)
                    {
                        acc[c] += (p00[c] * (1 - fx2) + p10[c] * fx2) * (1 - fy2) + (p01[c] * (1 - fx2) + p11[c] * fx2) * fy2;
                    }
                }

                var d = dst + (long)y * rowBytes + x * 4;
                for (var c = 0; c < 4; c++)
                {
                    d[c] = (byte)(acc[c] / samples + 0.5f);
                }
            }
        });
        return result;
    }

    private static float Sigma(int amount, int size, float max) => Math.Max(0.5f, amount / 100f * size * max);

    private static SKBitmap Replace(SKBitmap old, SKBitmap result)
    {
        if (!ReferenceEquals(old, result))
        {
            old.Dispose();
        }

        return result;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>
    /// Gaussian blur that keeps the picture border clean (normalised at the edges, see the remark inside).
    /// </summary>
    public static unsafe SKBitmap Blur(SKBitmap source, float sigma)
    {
        if (sigma <= 0)
        {
            return source.Copy();
        }

        // Normalised Gaussian (like Photoshop): outside the picture counts as "no pixels", and every result is divided
        // by the share of the kernel that lay inside. Borders keep their colour and full opacity, without the doubled
        // structures of a mirrored edge or the streaks of a clamped one.
        var w = source.Width;
        var h = source.Height;
        var result = new SKBitmap(source.Info);
        using (var canvas = new SKCanvas(result))
        using (var filter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Decal))
        using (var paint = new SKPaint { ImageFilter = filter, BlendMode = SKBlendMode.Src })
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(source, 0, 0, paint);
        }

        using var weight = new SKBitmap(new SKImageInfo(w, h, SKColorType.Alpha8, SKAlphaType.Premul));
        using (var full = new SKBitmap(new SKImageInfo(w, h, SKColorType.Alpha8, SKAlphaType.Premul)))
        {
            full.Erase(SKColors.White);
            using var canvas = new SKCanvas(weight);
            using var filter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Decal);
            using var paint = new SKPaint { ImageFilter = filter, BlendMode = SKBlendMode.Src };
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(full, 0, 0, paint);
        }

        var wt = (byte*)weight.GetPixels();
        var wRow = weight.RowBytes;
        if (result.ColorType == SKColorType.RgbaF32)
        {
            // Float buffer (lens blur keeps highlights above 1): divide all four channels by the weight.
            var fp = (float*)result.GetPixels();
            var fRow = result.RowBytes / 4;
            Parallel.For(0, h, y =>
            {
                var row = fp + (long)y * fRow;
                var wrow = wt + (long)y * wRow;
                for (var x = 0; x < w; x++)
                {
                    var k = wrow[x];
                    if (k >= 254)
                    {
                        continue;
                    }

                    var f = 255f / Math.Max(1, (int)k);
                    for (var c = 0; c < 4; c++)
                    {
                        row[x * 4 + c] *= f;
                    }
                }
            });
            return result;
        }

        var r = (byte*)result.GetPixels();
        var rowBytes = result.RowBytes;
        Parallel.For(0, h, y =>
        {
            var row = r + (long)y * rowBytes;
            var wrow = wt + (long)y * wRow;
            for (var x = 0; x < w; x++)
            {
                var k = wrow[x];
                if (k >= 254)
                {
                    continue; // inside: the kernel lies completely in the picture
                }

                var f = 255f / Math.Max(1, (int)k);
                var px = row + x * 4;
                var a = Math.Min(255f, px[3] * f);
                px[3] = (byte)(a + 0.5f);
                for (var c = 0; c < 3; c++)
                {
                    px[c] = (byte)Math.Min(a, px[c] * f + 0.5f);
                }
            }
        });
        return result;
    }

    /// <summary>target = lerp(target, other, mask(x, y)).</summary>
    private static unsafe void BlendMasked(SKBitmap target, SKBitmap other, Func<int, int, float> mask)
    {
        var t = (byte*)target.GetPixels();
        var o = (byte*)other.GetPixels();
        var rowBytes = target.RowBytes;
        var w = target.Width;
        Parallel.For(0, target.Height, y =>
        {
            var tr = t + (long)y * rowBytes;
            var or = o + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var m = mask(x, y);
                if (m <= 0)
                {
                    continue;
                }

                for (var c = 0; c < 4; c++)
                {
                    var i = x * 4 + c;
                    tr[i] = (byte)(tr[i] + (or[i] - tr[i]) * m + 0.5f);
                }
            }
        });
    }

    /// <summary>Local contrast: unsharp mask with a large radius (positive) or a soft blend with the blur (negative).</summary>
    private static unsafe SKBitmap Clarity(SKBitmap source, float amount, float sigma)
    {
        using var blurred = Blur(source, sigma);
        var result = source.Copy();
        var r = (byte*)result.GetPixels();
        var b = (byte*)blurred.GetPixels();
        var rowBytes = result.RowBytes;
        var w = result.Width;
        Parallel.For(0, result.Height, y =>
        {
            var rr = r + (long)y * rowBytes;
            var br = b + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var p = rr + x * 4;
                var q = br + x * 4;
                // Midtone weight keeps black and white clean.
                var l = (p[0] + p[1] + p[2]) / 765f;
                var weight = 1 - MathF.Abs(l * 2 - 1);
                var k = amount * (amount > 0 ? 0.9f : 0.7f) * weight;
                for (var c = 0; c < 3; c++)
                {
                    var v = p[c] + (p[c] - q[c]) * k;
                    p[c] = (byte)Math.Clamp(v, 0, p[3]);
                }
            }
        });
        return result;
    }

    /// <summary>Bokeh-like lens blur: bright areas are boosted before blurring, so highlights bloom into soft discs.</summary>
    internal static unsafe SKBitmap LensBlur(SKBitmap source, float sigma, float strength)
    {
        var lut = new float[256];
        for (var i = 0; i < 256; i++)
        {
            var v = i / 255f;
            lut[i] = MathF.Pow(v, 2.2f) * (1 + 3 * strength * MathF.Pow(v, 6));
        }

        // Linear, boosted values in a float buffer (keeps the highlights beyond 1 through the blur).
        var w = source.Width;
        var h = source.Height;
        var linear = new SKBitmap(new SKImageInfo(w, h, SKColorType.RgbaF32, SKAlphaType.Premul));
        var src = (byte*)source.GetPixels();
        var dst = (float*)linear.GetPixels();
        var srcRow = source.RowBytes;
        var dstRow = linear.RowBytes / 4;
        Parallel.For(0, h, y =>
        {
            var s = src + (long)y * srcRow;
            var d = dst + (long)y * dstRow;
            for (var x = 0; x < w; x++)
            {
                d[x * 4] = lut[s[x * 4 + 2]];
                d[x * 4 + 1] = lut[s[x * 4 + 1]];
                d[x * 4 + 2] = lut[s[x * 4]];
                d[x * 4 + 3] = s[x * 4 + 3] / 255f;
            }
        });

        using var blurred = Blur(linear, sigma);
        linear.Dispose();
        var result = new SKBitmap(source.Info);
        var b = (float*)blurred.GetPixels();
        var r = (byte*)result.GetPixels();
        var resultRow = result.RowBytes;
        Parallel.For(0, h, y =>
        {
            var s = b + (long)y * dstRow;
            var d = r + (long)y * resultRow;
            for (var x = 0; x < w; x++)
            {
                var a = Math.Clamp(s[x * 4 + 3], 0, 1);
                for (var c = 0; c < 3; c++)
                {
                    var v = MathF.Pow(Math.Max(0, s[x * 4 + c]), 1 / 2.2f);
                    d[x * 4 + (2 - c)] = (byte)(Math.Clamp(v, 0, a) * 255 + 0.5f);
                }

                d[x * 4 + 3] = (byte)(a * 255 + 0.5f);
            }
        });
        return result;
    }

    /// <summary>Bloom: blurred highlights added with "screen".</summary>
    private static unsafe void Glow(SKBitmap bitmap, float amount, float sigma)
    {
        using var highlights = bitmap.Copy();
        var h = (byte*)highlights.GetPixels();
        var rowBytes = highlights.RowBytes;
        var w = highlights.Width;
        Parallel.For(0, highlights.Height, y =>
        {
            var row = h + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var p = row + x * 4;
                var l = (p[0] * 0.0722f + p[1] * 0.7152f + p[2] * 0.2126f) / 255f;
                var k = SmoothStep(0.55f, 0.95f, l);
                p[0] = (byte)(p[0] * k);
                p[1] = (byte)(p[1] * k);
                p[2] = (byte)(p[2] * k);
            }
        });
        using var blurred = Blur(highlights, sigma);
        var t = (byte*)bitmap.GetPixels();
        var b = (byte*)blurred.GetPixels();
        Parallel.For(0, bitmap.Height, y =>
        {
            var tr = t + (long)y * rowBytes;
            var br = b + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                for (var c = 0; c < 3; c++)
                {
                    var i = x * 4 + c;
                    var g = br[i] * amount * 1.4f;
                    var v = 255 - (255 - tr[i]) * (255 - Math.Min(255, g)) / 255f;
                    tr[i] = (byte)Math.Min(tr[x * 4 + 3], v);
                }
            }
        });
    }

    /// <summary>Red scaled outwards, blue inwards from the centre (bilinear sampling).</summary>
    /// <summary>Channel shift per colour pair: +1 = pushed outwards, −1 = pulled inwards (B, G, R).</summary>
    private static (int B, int G, int R) Shifts(AberrationColors colors) => colors switch
    {
        AberrationColors.RedCyan => (-1, -1, 1),
        AberrationColors.BlueYellow => (1, -1, -1),
        AberrationColors.GreenMagenta => (-1, 1, -1),
        AberrationColors.RedGreen => (0, -1, 1),
        _ => (1, 0, -1)
    };

    /// <param name="lens">With the lens focus: no fringes inside its inner edge, full from the outer edge on.</param>
    private static unsafe SKBitmap Aberration(SKBitmap source, float strength, float centerX = 0.5f, float centerY = 0.5f,
        AberrationColors colors = AberrationColors.RedBlue, Effects? lens = null)
    {
        var result = source.Copy();
        var s = (byte*)source.GetPixels();
        var r = (byte*)result.GetPixels();
        var rowBytes = source.RowBytes;
        var w = source.Width;
        var h = source.Height;
        var cx = (w - 1) * centerX;
        var cy = (h - 1) * centerY;
        var (sb, sg, sr) = Shifts(colors);
        // Pairs with two channels on one side split the shift so the fringe width stays comparable.
        var shift = new[] { sb * strength, sg * strength, sr * strength };
        Parallel.For(0, h, y =>
        {
            var row = r + (long)y * rowBytes;
            for (var x = 0; x < w; x++)
            {
                var a = row[x * 4 + 3];
                var m = lens?.LensMask(x, y, w, h) ?? 1f;
                if (m <= 0)
                {
                    continue;
                }

                for (var c = 0; c < 3; c++)
                {
                    if (shift[c] == 0)
                    {
                        continue;
                    }

                    var f = 1 + shift[c] * m;
                    row[x * 4 + c] = Math.Min(Sample(s, rowBytes, w, h, cx + (x - cx) * f, cy + (y - cy) * f, c), a);
                }
            }
        });
        return result;
    }

    private static unsafe byte Sample(byte* p, int rowBytes, int w, int h, float x, float y, int channel)
    {
        x = Math.Clamp(x, 0, w - 1);
        y = Math.Clamp(y, 0, h - 1);
        var x0 = (int)x;
        var y0 = (int)y;
        var x1 = Math.Min(x0 + 1, w - 1);
        var y1 = Math.Min(y0 + 1, h - 1);
        var fx = x - x0;
        var fy = y - y0;
        float V(int xx, int yy) => p[(long)yy * rowBytes + xx * 4 + channel];
        var top = V(x0, y0) + (V(x1, y0) - V(x0, y0)) * fx;
        var bottom = V(x0, y1) + (V(x1, y1) - V(x0, y1)) * fx;
        return (byte)(top + (bottom - top) * fy + 0.5f);
    }

    private static SKBitmap Pixelate(SKBitmap source, int block)
    {
        if (block <= 1)
        {
            return source;
        }

        var w = Math.Max(1, source.Width / block);
        var h = Math.Max(1, source.Height / block);
        using var small = source.Resize(new SKImageInfo(w, h, source.ColorType, source.AlphaType), SKFilterQuality.Medium);
        var result = new SKBitmap(source.Info);
        using var canvas = new SKCanvas(result);
        using var paint = new SKPaint { FilterQuality = SKFilterQuality.None };
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(small, new SKRect(0, 0, source.Width, source.Height), paint);
        return result;
    }

    private static unsafe void Posterize(SKBitmap bitmap, int levels)
    {
        levels = Math.Clamp(levels, 2, 64);
        var table = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            table[i] = (byte)(Math.Round(Math.Round(i / 255.0 * (levels - 1)) / (levels - 1) * 255));
        }

        var p = (byte*)bitmap.GetPixels();
        var count = (long)bitmap.RowBytes * bitmap.Height;
        for (long i = 0; i < count; i += 4)
        {
            var a = p[i + 3];
            p[i] = Math.Min(table[p[i]], a);
            p[i + 1] = Math.Min(table[p[i + 1]], a);
            p[i + 2] = Math.Min(table[p[i + 2]], a);
        }
    }

    /// <summary>Monochrome film grain, strongest in the midtones; deterministic (same result for preview and export position).</summary>
    private static unsafe void Grain(SKBitmap bitmap, float amount, double scale)
    {
        var p = (byte*)bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        var w = bitmap.Width;
        var inv = scale <= 0 ? 1 : 1 / scale;
        Parallel.For(0, bitmap.Height, y =>
        {
            var row = p + (long)y * rowBytes;
            var fy = (int)(y * inv);
            for (var x = 0; x < w; x++)
            {
                var px = row + x * 4;
                var l = (px[0] + px[1] + px[2]) / 765f;
                var weight = 0.35f + 0.65f * (1 - MathF.Abs(l * 2 - 1));
                var n = (Hash((int)(x * inv), fy) - 0.5f) * amount * 60 * weight;
                var a = px[3];
                px[0] = (byte)Math.Clamp(px[0] + n, 0, a);
                px[1] = (byte)Math.Clamp(px[1] + n, 0, a);
                px[2] = (byte)Math.Clamp(px[2] + n, 0, a);
            }
        });
    }

    private static float Hash(int x, int y)
    {
        var h = (uint)(x * 374761393 + y * 668265263);
        h = (h ^ (h >> 13)) * 1274126177;
        h ^= h >> 16;
        return (h & 0xFFFFFF) / 16777215f;
    }
}
