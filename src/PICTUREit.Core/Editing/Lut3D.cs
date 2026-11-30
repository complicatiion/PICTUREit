using System.Runtime.CompilerServices;
using SkiaSharp;

namespace PICTUREit.Core.Editing;

/// <summary>
/// 3D color lookup table, N×N×N RGB entries (0 … 1), red changes fastest – the order of .cube files.
/// </summary>
public sealed class Lut3D
{
    public int Size { get; }

    /// <summary>Index ((b·N + g)·N + r)·3.</summary>
    public float[] Data { get; }

    public string? Title { get; set; }

    public Lut3D(int size, float[] data)
    {
        if (size < 2 || size > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(size));
        }

        if (data.Length != size * size * size * 3)
        {
            throw new ArgumentException("LUT data has the wrong length.", nameof(data));
        }

        Size = size;
        Data = data;
    }

    public static Lut3D Identity(int size = 33) => FromFunction(size, (r, g, b) => (r, g, b));

    public static Lut3D FromFunction(int size, Func<float, float, float, (float R, float G, float B)> function)
    {
        var data = new float[size * size * size * 3];
        var max = size - 1f;
        Parallel.For(0, size, b =>
        {
            for (var g = 0; g < size; g++)
            {
                for (var r = 0; r < size; r++)
                {
                    var (or, og, ob) = function(r / max, g / max, b / max);
                    var i = ((b * size + g) * size + r) * 3;
                    data[i] = or;
                    data[i + 1] = og;
                    data[i + 2] = ob;
                }
            }
        });
        return new Lut3D(size, data);
    }

    /// <summary>Trilinear lookup.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (float R, float G, float B) Sample(float r, float g, float b)
    {
        var n = Size;
        var max = n - 1;
        var fr = Math.Clamp(r, 0f, 1f) * max;
        var fg = Math.Clamp(g, 0f, 1f) * max;
        var fb = Math.Clamp(b, 0f, 1f) * max;
        var r0 = Math.Min((int)fr, max - 1);
        var g0 = Math.Min((int)fg, max - 1);
        var b0 = Math.Min((int)fb, max - 1);
        var dr = fr - r0;
        var dg = fg - g0;
        var db = fb - b0;
        var d = Data;
        var i000 = ((b0 * n + g0) * n + r0) * 3;
        var i100 = i000 + 3;
        var i010 = i000 + n * 3;
        var i110 = i010 + 3;
        var i001 = i000 + n * n * 3;
        var i101 = i001 + 3;
        var i011 = i001 + n * 3;
        var i111 = i011 + 3;

        float Lerp3(int c)
        {
            var c00 = d[i000 + c] + (d[i100 + c] - d[i000 + c]) * dr;
            var c10 = d[i010 + c] + (d[i110 + c] - d[i010 + c]) * dr;
            var c01 = d[i001 + c] + (d[i101 + c] - d[i001 + c]) * dr;
            var c11 = d[i011 + c] + (d[i111 + c] - d[i011 + c]) * dr;
            var c0 = c00 + (c10 - c00) * dg;
            var c1 = c01 + (c11 - c01) * dg;
            return c0 + (c1 - c0) * db;
        }

        return (Lerp3(0), Lerp3(1), Lerp3(2));
    }

    /// <summary>Resamples to another size (export as 33/64/65).</summary>
    public Lut3D Resize(int size) => size == Size ? this : FromFunction(size, Sample);

    /// <summary>Mix with the identity: strength 0 = no effect, 1 = full LUT.</summary>
    public Lut3D WithStrength(float strength) => strength >= 0.999f
        ? this
        : FromFunction(Size, (r, g, b) =>
        {
            var (lr, lg, lb) = Sample(r, g, b);
            return (r + (lr - r) * strength, g + (lg - g) * strength, b + (lb - b) * strength);
        });

    /// <summary>Applies the LUT to a premultiplied BGRA bitmap in place (transparent pixels keep their alpha).
    /// Cancellation stops the work without throwing; the bitmap is then only partly processed.</summary>
    public unsafe void ApplyInPlace(SKBitmap bitmap, CancellationToken token = default)
    {
        if (bitmap.ColorType != SKColorType.Bgra8888)
        {
            throw new ArgumentException("BGRA bitmap expected.", nameof(bitmap));
        }

        var basePtr = bitmap.GetPixels();
        var rowBytes = bitmap.RowBytes;
        var width = bitmap.Width;
        var lut = this;
        Parallel.For(0, bitmap.Height, (y, loop) =>
        {
            if (token.IsCancellationRequested)
            {
                loop.Stop();
                return;
            }

            var row = (byte*)basePtr + (long)y * rowBytes;
            for (var x = 0; x < width; x++)
            {
                var p = row + x * 4;
                int a = p[3];
                if (a == 0)
                {
                    continue;
                }

                float b, g, r;
                if (a == 255)
                {
                    b = p[0] / 255f;
                    g = p[1] / 255f;
                    r = p[2] / 255f;
                }
                else
                {
                    var inv = 1f / a;
                    b = Math.Min(1f, p[0] * inv);
                    g = Math.Min(1f, p[1] * inv);
                    r = Math.Min(1f, p[2] * inv);
                }

                var (or, og, ob) = lut.Sample(r, g, b);
                var scale = a == 255 ? 255f : a;
                p[0] = (byte)Math.Clamp((int)(ob * scale + 0.5f), 0, 255);
                p[1] = (byte)Math.Clamp((int)(og * scale + 0.5f), 0, 255);
                p[2] = (byte)Math.Clamp((int)(or * scale + 0.5f), 0, 255);
            }
        });
    }

    /// <summary>Largest difference to the identity (0 = neutral LUT).</summary>
    public float DistanceFromIdentity()
    {
        var max = 0f;
        var m = Size - 1f;
        for (var b = 0; b < Size; b++)
        for (var g = 0; g < Size; g++)
        for (var r = 0; r < Size; r++)
        {
            var i = ((b * Size + g) * Size + r) * 3;
            max = Math.Max(max, Math.Abs(Data[i] - r / m));
            max = Math.Max(max, Math.Abs(Data[i + 1] - g / m));
            max = Math.Max(max, Math.Abs(Data[i + 2] - b / m));
        }

        return max;
    }
}
