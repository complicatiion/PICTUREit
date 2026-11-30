using PICTUREit.Core.Conversion;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Looks;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

/// <summary>0.0.7: perspective redaction, custom resize, focus plane / spin, subject protection, automotive looks, render cache.</summary>
public class V007Tests
{
    private static SKBitmap Checker(int w, int h, int cell = 1)
    {
        var bitmap = BitmapOps.Create(w, h, opaque: true);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            bitmap.SetPixel(x, y, ((x / cell + y / cell) & 1) == 0 ? SKColors.White : SKColors.Black);
        }

        return bitmap;
    }

    private static double Variance(SKBitmap b, SKRectI r)
    {
        double sum = 0, sq = 0;
        var n = 0;
        for (var y = r.Top; y < r.Bottom; y++)
        for (var x = r.Left; x < r.Right; x++)
        {
            var v = b.GetPixel(x, y).Green;
            sum += v;
            sq += v * v;
            n++;
        }

        var mean = sum / n;
        return sq / n - mean * mean;
    }

    private static readonly SKPoint[] Quad = [new(0.2f, 0.25f), new(0.75f, 0.15f), new(0.8f, 0.7f), new(0.25f, 0.8f)];

    [Fact]
    public void SquareToQuadMapsTheCorners()
    {
        var m = Redaction.SquareToQuad(Quad);
        var unit = new[] { new SKPoint(0, 0), new SKPoint(1, 0), new SKPoint(1, 1), new SKPoint(0, 1) };
        for (var i = 0; i < 4; i++)
        {
            var p = m.MapPoint(unit[i]);
            Assert.Equal(Quad[i].X, p.X, 3);
            Assert.Equal(Quad[i].Y, p.Y, 3);
        }

        Assert.True(m.TryInvert(out var inv));
        var back = inv.MapPoint(m.MapPoint(new SKPoint(0.3f, 0.6f)));
        Assert.Equal(0.3f, back.X, 3);
        Assert.Equal(0.6f, back.Y, 3);
    }

    [Theory]
    [InlineData(RedactionMode.Blur)]
    [InlineData(RedactionMode.Pixelate)]
    [InlineData(RedactionMode.Fill)]
    public void QuadHidesInsideOnly(RedactionMode mode)
    {
        using var source = Checker(200, 200);
        var area = new Redaction(0, 0, 1, 1) { Mode = mode }.WithQuad(Quad);
        Assert.True(area.IsQuad);
        var state = EditState.Initial with { Redactions = [area] };
        using var result = EditRenderer.Render(source, state, 1, null);

        Assert.True(Variance(result, new SKRectI(90, 80, 120, 110)) < 500, mode.ToString());
        // Outside the quad (but inside its bounding box) the pixels stay.
        foreach (var (x, y) in new[] { (42, 34), (150, 150), (5, 5), (195, 195) })
        {
            Assert.Equal(source.GetPixel(x, y), result.GetPixel(x, y));
        }
    }

    [Fact]
    public void HiddenAreaIsNotRenderedAndQuadSurvivesRotation()
    {
        using var source = Checker(120, 80);
        var area = new Redaction(0, 0, 1, 1).WithQuad(Quad) with { Hidden = true };
        using var result = EditRenderer.Render(source, EditState.Initial with { Redactions = [area] }, 1, null);
        Assert.Equal(source.GetPixel(60, 40), result.GetPixel(60, 40));

        var o = Orientation.Identity.RotateClockwise();
        var round = area.ToOriented(o).FromOriented(o);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(area.Quad[i].X, round.Quad[i].X, 3);
            Assert.Equal(area.Quad[i].Y, round.Quad[i].Y, 3);
        }

        Assert.False(area.ToRectangle().IsQuad);
    }

    [Theory]
    [InlineData(ResizeKind.LongestSide, 1000, 1000, 500)]
    [InlineData(ResizeKind.Width, 800, 800, 400)]
    [InlineData(ResizeKind.Height, 250, 500, 250)]
    [InlineData(ResizeKind.Percent, 25, 500, 250)]
    public void CustomResize(ResizeKind kind, int size, int w, int h)
    {
        var preset = ConversionPreset.ToJpeg with { Resize = kind, Size = size, MaxSide = 0 };
        Assert.Equal((w, h), preset.TargetSize(2000, 1000));
    }

    [Fact]
    public void CustomResizeNeverEnlargesExceptPercent()
    {
        Assert.Null((ConversionPreset.ToJpeg with { Resize = ResizeKind.Width, Size = 4000, MaxSide = 0 }).TargetSize(2000, 1000));
        Assert.Equal((3000, 1500), (ConversionPreset.ToJpeg with { Resize = ResizeKind.Percent, Size = 150, MaxSide = 0 }).TargetSize(2000, 1000));
        Assert.Equal(1000, (ConversionPreset.ToJpeg with { Resize = ResizeKind.Percent, Size = 5000 }).Normalize().Size);
    }

    [Fact]
    public void FocusPlaneIsSharpBelowTheLineAndBlurredAbove()
    {
        var fx = new Effects { Blur = 50, BlurMode = BlurMode.FocusPlane, FocusX = 0.5, FocusY = 0.6, FocusSize = 0.3 };
        Assert.Equal(0, fx.BlurMask(100, 150, 200, 200));          // below the sharp line
        Assert.Equal(1, fx.BlurMask(100, 5, 200, 200), 3);          // far above
        var mid = fx.BlurMask(100, 105, 200, 200);
        Assert.InRange(mid, 0.05f, 0.95f);
    }

    [Fact]
    public void SpinIsStrongestInsideTheEllipse()
    {
        var fx = new Effects { Blur = 50, BlurMode = BlurMode.Spin, FocusSize = 0.4, FocusAspect = 0.5 };
        Assert.Equal(1, fx.BlurMask(100, 100, 200, 200), 3);
        Assert.Equal(0, fx.BlurMask(100, 140, 200, 200));             // outside vertically (aspect 0.5)
        Assert.True(fx.BlurMask(130, 100, 200, 200) > 0);             // inside horizontally

        using var source = Checker(160, 160, 4);
        var state = EditState.Initial with { Fx = fx with { FocusSize = 0.6, FocusAspect = 1 } };
        using var result = EditRenderer.Render(source, state, 1, null);
        Assert.True(Variance(result, new SKRectI(95, 75, 115, 85)) < Variance(source, new SKRectI(95, 75, 115, 85)) * 0.8);
        Assert.Equal(source.GetPixel(1, 1), result.GetPixel(1, 1)); // corner untouched
    }

    [Fact]
    public void ProtectedSubjectStaysSharpWithoutHalo()
    {
        var bmp = BitmapOps.Create(300, 200, true);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(new SKColor(30, 160, 40));
            using var p = new SKPaint { Color = new SKColor(230, 20, 20) };
            c.DrawRect(100, 60, 100, 80, p);
        }

        var mask = new SubjectMask { Items = [MaskItem.Shape(MaskItemKind.Rectangle, 100 / 300.0, 0.3, 100 / 300.0, 0.4)], Feather = 0 };
        var fx = new Effects { Blur = 80, ProtectSubject = true, LensBokeh = true };
        using var protectedResult = EditRenderer.Render(bmp, EditState.Initial with { Mask = mask, Fx = fx }, 1, null);
        using var plain = EditRenderer.Render(bmp, EditState.Initial with { Mask = mask, Fx = fx with { ProtectSubject = false } }, 1, null);

        // Subject centre unchanged; just outside the subject no red bleeds in when protected.
        Assert.Equal(bmp.GetPixel(150, 100), protectedResult.GetPixel(150, 100));
        var outside = protectedResult.GetPixel(92, 100);
        Assert.True(outside.Red < 90 && outside.Green > 110, outside.ToString());
        Assert.True(plain.GetPixel(92, 100).Red > outside.Red);
        bmp.Dispose();
    }

    [Fact]
    public void AutomotiveLooksExistAndUnderglowNeedsAMask()
    {
        var auto = StyleLibrary.All.Where(p => StyleLibrary.IsAutomotive(p.Style.Kind)).ToList();
        Assert.True(auto.Count >= 7);
        Assert.Contains(auto, p => StyleLibrary.NeedsMask(p.Style.Kind));
        Assert.True(Luts.BuiltinLuts.All.Count(l => Luts.BuiltinLuts.CategoryOf(l.Key) == "Automotive") >= 10);
    }

    [Fact]
    public void ChromeBoostSharpensBrightNeutralDetailOnly()
    {
        using var metal = BitmapOps.Create(120, 60, true);
        for (var y = 0; y < 60; y++)
        for (var x = 0; x < 120; x++)
        {
            var v = (byte)(((x / 2 + y / 2) & 1) == 0 ? 235 : 190);
            metal.SetPixel(x, y, x < 60 ? new SKColor(v, v, v) : new SKColor(v, 20, 20)); // left chrome, right red paint
        }

        var style = StyleLibrary.Find("chromeboost")!.Style with { OnlySubject = false };
        using var result = EditRenderer.Render(metal, EditState.Initial with { Style = style }, 1, null);
        Assert.True(Variance(result, new SKRectI(10, 10, 50, 50)) > Variance(metal, new SKRectI(10, 10, 50, 50)) * 1.1);
    }

    [Fact]
    public void RenderCacheGivesTheSameResult()
    {
        using var source = Checker(160, 100, 3);
        var mask = new SubjectMask { Items = [MaskItem.Shape(MaskItemKind.Rectangle, 0.3, 0.3, 0.4, 0.4)] };
        var a = EditState.Initial with { Mask = mask, Local = new LocalAdjust { Blur = 60 }, Redactions = [new Redaction(0.05, 0.05, 0.2, 0.2)] };
        var b = a with { Adjust = new Adjustments { Exposure = 20 } };
        using var cache = new RenderCache();
        using var first = EditRenderer.TryRender(source, a, 1, null, cache: cache)!;
        using var cached = EditRenderer.TryRender(source, b, 1, null, cache: cache)!;
        using var fresh = EditRenderer.TryRender(source, b, 1, null)!;
        Assert.NotNull(cache.TryGet(source, b));
        for (var y = 0; y < 100; y += 7)
        for (var x = 0; x < 160; x += 7)
        {
            Assert.Equal(fresh.GetPixel(x, y), cached.GetPixel(x, y));
        }

        Assert.Null(cache.TryGet(source, a with { Local = new LocalAdjust { Blur = 30 } }));
    }
}
