using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

/// <summary>0.0.9: clean blur at the picture border, soft edge for redact blur.</summary>
public class V009Tests
{
    private static SKBitmap Gradient(int w = 300, int h = 200)
    {
        var bmp = BitmapOps.Create(w, h, opaque: true);
        using var c = new SKCanvas(bmp);
        using var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(w, 0), [SKColors.Red, SKColors.Blue], SKShaderTileMode.Clamp);
        using var p = new SKPaint { Shader = sh };
        c.DrawRect(0, 0, w, h, p);
        return bmp;
    }

    [Fact]
    public void BlurKeepsTheBorderCleanAndOpaque()
    {
        using var source = Gradient();
        using var flat = BitmapOps.Create(300, 200, opaque: true);
        flat.Erase(new SKColor(120, 130, 140));
        using var b = EffectsRenderer.Blur(flat, 25);
        // A flat picture stays flat up to the very corner: no dark or bright rim.
        foreach (var (x, y) in new[] { (0, 0), (299, 0), (0, 199), (299, 199), (150, 0), (0, 100) })
        {
            var c = b.GetPixel(x, y);
            Assert.InRange(c.Red, 118, 122);
            Assert.InRange(c.Blue, 138, 142);
            Assert.Equal(255, c.Alpha);
        }

        // A gradient keeps its colour at the border (one-sided average), no fade towards black or transparency.
        using var g = EffectsRenderer.Blur(source, 25);
        Assert.True(g.GetPixel(0, 100).Red > 220);
        Assert.True(g.GetPixel(299, 100).Blue > 220);
    }

    [Fact]
    public void LensBlurIsCleanAtTheBorderToo()
    {
        using var flat = BitmapOps.Create(240, 160, opaque: true);
        flat.Erase(new SKColor(90, 90, 90));
        using var b = EffectsRenderer.LensBlur(flat, 20, 0.6f);
        Assert.InRange(b.GetPixel(0, 0).Red, 88, 92);
        Assert.Equal(255, b.GetPixel(0, 0).Alpha);
    }

    [Fact]
    public void MotionBlurLeavesOutSamplesBeyondTheBorder()
    {
        using var flat = BitmapOps.Create(200, 100, opaque: true);
        flat.Erase(new SKColor(70, 140, 210));
        using var m = MotionBlur.Directional(flat, 60, 0);
        Assert.Equal(flat.GetPixel(0, 50), m.GetPixel(0, 50));
        Assert.Equal(flat.GetPixel(199, 50), m.GetPixel(199, 50));
    }

    [Fact]
    public void RedactSoftEdgeFadesOutsideAndHidesInside()
    {
        using var source = BitmapOps.Create(300, 200, opaque: true);
        using (var c = new SKCanvas(source))
        {
            c.Clear(new SKColor(40, 60, 100));
            using var white = new SKPaint { Color = SKColors.White };
            for (var x = 0; x < 300; x += 10)
            {
                c.DrawRect(x, 0, 3, 200, white);
            }
        }

        var hard = new Redaction(0.3, 0.3, 0.4, 0.4);
        using var a = EditRenderer.Render(source, EditState.Initial with { Redactions = [hard] }, 1, null);
        using var b = EditRenderer.Render(source, EditState.Initial with { Redactions = [hard with { Feather = 80 }] }, 1, null);

        // Inside: hidden in both.
        Assert.Equal(a.GetPixel(150, 100), b.GetPixel(150, 100));
        // Just outside: untouched without soft edge, blended with it.
        var outside = 0;
        for (var x = 80; x < 88; x++)
        {
            outside += a.GetPixel(x, 100) == source.GetPixel(x, 100) ? 0 : 1;
            Assert.Equal(source.GetPixel(x, 5), b.GetPixel(x, 5)); // far away stays
        }

        Assert.Equal(0, outside);
        var changed = Enumerable.Range(80, 8).Count(x => b.GetPixel(x, 100) != source.GetPixel(x, 100));
        Assert.True(changed >= 4, changed.ToString());
        Assert.Equal(100, (hard with { Feather = 500 }).Normalize().Feather);
    }
}
