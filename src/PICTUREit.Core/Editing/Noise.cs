namespace PICTUREit.Core.Editing;

/// <summary>Small value-noise / fBm (own code) for grunge edges and irregular dirt.</summary>
public sealed class Noise
{
    private readonly int[] _perm = new int[512];

    public Noise(int seed)
    {
        var rnd = new Random(seed);
        var p = Enumerable.Range(0, 256).ToArray();
        for (var i = 255; i > 0; i--)
        {
            var j = rnd.Next(i + 1);
            (p[i], p[j]) = (p[j], p[i]);
        }

        for (var i = 0; i < 512; i++)
        {
            _perm[i] = p[i & 255];
        }
    }

    private float Hash(int x, int y) => _perm[(_perm[x & 255] + y) & 511] / 255f;

    /// <summary>Smooth value noise 0 … 1.</summary>
    public float Value(float x, float y)
    {
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var fx = x - x0;
        var fy = y - y0;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        var a = Hash(x0, y0);
        var b = Hash(x0 + 1, y0);
        var c = Hash(x0, y0 + 1);
        var d = Hash(x0 + 1, y0 + 1);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    /// <summary>Fractal noise 0 … 1 (four octaves).</summary>
    public float Fbm(float x, float y)
    {
        float sum = 0, amp = 0.5f, total = 0;
        for (var o = 0; o < 4; o++)
        {
            sum += Value(x, y) * amp;
            total += amp;
            x *= 2.03f;
            y *= 2.03f;
            amp *= 0.5f;
        }

        return sum / total;
    }
}
