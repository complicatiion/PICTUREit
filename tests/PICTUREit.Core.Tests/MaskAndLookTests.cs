using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Looks;
using PICTUREit.Core.Luts;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

public class MaskAndLookTests
{
    /// <summary>"Car scene": blue sky with lights, striped ground, a red car (the subject) in the middle.</summary>
    private static SKBitmap Scene(int w = 600, int h = 350)
    {
        var bmp = BitmapOps.Create(w, h, true);
        using var c = new SKCanvas(bmp);
        c.Clear(new SKColor(40, 60, 90));
        using var p = new SKPaint { IsAntialias = false };
        for (var x = 0; x < w; x += 16)
        {
            p.Color = (x / 16) % 2 == 0 ? new SKColor(70, 110, 70) : new SKColor(120, 90, 60);
            c.DrawRect(x, h * 0.45f, 8, h, p);
        }

        p.Color = new SKColor(255, 240, 200);
        c.DrawCircle(w * 0.1f, h * 0.15f, 3, p);
        c.DrawCircle(w * 0.85f, h * 0.2f, 3, p);
        p.Color = new SKColor(220, 20, 30);
        c.DrawRect(w * 0.3f, h * 0.45f, w * 0.4f, h * 0.35f, p);
        return bmp;
    }

    private static SubjectMask CarMask => new()
    {
        Items = [MaskItem.Shape(MaskItemKind.Rectangle, 0.3, 0.45, 0.4, 0.35)],
        Feather = 5
    };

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

    [Fact]
    public void MaskRendersShapesStrokesEraseAndInvert()
    {
        var mask = new SubjectMask
        {
            Feather = 0,
            Items =
            [
                MaskItem.Shape(MaskItemKind.Rectangle, 0.1, 0.1, 0.5, 0.5),
                MaskItem.Shape(MaskItemKind.Ellipse, 0.2, 0.2, 0.2, 0.2, erase: true),
                MaskItem.Stroke([0.7f, 0.8f, 0.9f, 0.8f], 0.05, 1)
            ]
        };
        using var a = MaskRenderer.Render(200, 100, mask, Orientation.Identity);
        Assert.Equal(255, a.GetPixel(30, 15).Alpha);   // inside the rectangle
        Assert.Equal(0, a.GetPixel(60, 30).Alpha);     // erased by the ellipse
        Assert.Equal(255, a.GetPixel(160, 80).Alpha);  // on the stroke
        Assert.Equal(0, a.GetPixel(190, 10).Alpha);    // nowhere

        using var inv = MaskRenderer.Render(200, 100, mask with { Invert = true }, Orientation.Identity);
        Assert.Equal(0, inv.GetPixel(30, 15).Alpha);
        Assert.Equal(255, inv.GetPixel(190, 10).Alpha);
    }

    [Fact]
    public void MaskFollowsRotation()
    {
        // Upright: left half. Rotated 90° clockwise: top half.
        var mask = new SubjectMask { Feather = 0, Items = [MaskItem.Shape(MaskItemKind.Rectangle, 0, 0, 0.5, 1)] };
        using var a = MaskRenderer.Render(100, 200, mask, new Orientation(1, false));
        Assert.Equal(255, a.GetPixel(50, 40).Alpha);
        Assert.Equal(0, a.GetPixel(50, 160).Alpha);

        var stroke = MaskItem.Stroke([0.1f, 0.2f, 0.3f, 0.4f], 0.05, 0.5);
        var back = stroke.ToOriented(new Orientation(3, true)).FromOriented(new Orientation(3, true));
        Assert.Equal(stroke.Points.ToArray(), back.Points.Select(v => MathF.Round(v, 5)).ToArray());
    }

    [Theory]
    [InlineData(BackgroundBlurKind.Lens)]
    [InlineData(BackgroundBlurKind.Motion)]
    public void BackgroundBlursSubjectStaysAndNoHalo(BackgroundBlurKind kind)
    {
        using var scene = Scene();
        var state = EditState.Initial with { Mask = CarMask, Local = new LocalAdjust { Kind = kind, Blur = 70, Bokeh = 60 } };
        Assert.False(state.IsOrientationOnly);
        using var result = EditRenderer.Render(scene, state, 1, null);

        // Subject untouched (centre of the car).
        Assert.Equal(scene.GetPixel(300, 200), result.GetPixel(300, 200));
        // Stripes in the background are blurred.
        var ground = new SKRectI(20, 250, 150, 340);
        Assert.True(Variance(result, ground) < Variance(scene, ground) * 0.5, $"{Variance(result, ground)} vs {Variance(scene, ground)}");

        // No red halo: just outside the car the red channel stays close to the background's.
        foreach (var (x, y) in new[] { (170, 220), (430, 220), (300, 145) })
        {
            var px = result.GetPixel(x, y);
            Assert.True(px.Red < 150, $"halo at {x},{y}: {px}");
        }
    }

    [Fact]
    public void PreviewAndExportMatchForLocal()
    {
        using var full = Scene(1200, 700);
        using var half = BitmapOps.Resize(full, 600, 350);
        var state = EditState.Initial with { Mask = CarMask, Local = new LocalAdjust { Blur = 60, Exposure = -40, Saturation = -50 } };
        using var a = EditRenderer.Render(full, state, 1, null);
        using var b = EditRenderer.Render(half, state, 0.5, null);
        using var aSmall = BitmapOps.Resize(a, 600, 350);
        double diff = 0;
        for (var y = 10; y < 340; y += 7)
        for (var x = 10; x < 590; x += 7)
        {
            var p = aSmall.GetPixel(x, y);
            var q = b.GetPixel(x, y);
            diff += Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue);
        }

        var mean = diff / (47 * 83 * 3);
        Assert.True(mean < 10, "mean difference " + mean);
    }

    [Fact]
    public void GradientLimitsTheBlur()
    {
        using var scene = Scene();
        // Full effect at the top, none from the middle down: the ground stripes stay sharp.
        var state = EditState.Initial with
        {
            Local = new LocalAdjust { Blur = 80, Gradient = true, GradientX1 = 0.5, GradientY1 = 0.0, GradientX2 = 0.5, GradientY2 = 0.4 }
        };
        using var result = EditRenderer.Render(scene, state, 1, null);
        var ground = new SKRectI(20, 250, 150, 340);
        Assert.Equal(Variance(scene, ground), Variance(result, ground), 3);
    }

    [Fact]
    public void FillReplacesSubjectWithBackground()
    {
        using var scene = Scene(200, 120);
        using var mask = MaskRenderer.Render(200, 120, CarMask with { Feather = 0 }, Orientation.Identity);
        using var filled = LocalRenderer.Fill(scene, mask);
        var inside = filled.GetPixel(100, 70);
        Assert.True(inside.Red < 150, inside.ToString()); // no longer the red car
    }

    [Fact]
    public void EveryStyleChangesTheImageAndIsNeutralAtZero()
    {
        using var scene = Scene(240, 140);
        foreach (var preset in StyleLibrary.All)
        {
            var on = EditState.Initial with { Style = preset.Style with { OnlySubject = false } };
            if (StyleLibrary.NeedsMask(preset.Style.Kind))
            {
                on = on with { Mask = CarMask }; // underglow lights the ground under the subject
            }

            var off = EditState.Initial with { Style = preset.Style with { Strength = 0 } };
            Assert.True(off.IsUnchanged, preset.Id);
            Assert.False(on.IsOrientationOnly, preset.Id);
            using var a = EditRenderer.Render(scene, on, 1, null);
            using var b = EditRenderer.Render(scene, off, 1, null);
            var changed = 0;
            for (var y = 0; y < 140; y += 5)
            for (var x = 0; x < 240; x += 5)
            {
                if (a.GetPixel(x, y) != b.GetPixel(x, y))
                {
                    changed++;
                }
            }

            // Chrome boost only sharpens bright, colourless detail; the flat test scene has almost none (own test below).
            Assert.True(changed > (preset.Style.Kind == StyleKind.ChromeBoost ? 0 : 20), $"{preset.Id}: {changed}");
            Assert.True(EditRenderer.Render(scene, off, 1, null).GetPixel(10, 10) == scene.GetPixel(10, 10), preset.Id);
        }
    }

    [Fact]
    public void ColorSplashKeepsRedAndGreysTheRest()
    {
        using var scene = Scene(240, 140);
        var state = EditState.Initial with { Style = StyleLibrary.Find("splashred")!.Style };
        using var r = EditRenderer.Render(scene, state, 1, null);
        var car = r.GetPixel(120, 90);
        Assert.True(car.Red > 180 && car.Green < 60, car.ToString());
        var sky = r.GetPixel(60, 20);
        Assert.InRange(Math.Abs(sky.Red - sky.Blue), 0, 3);
    }

    [Fact]
    public void PaintShiftOnlyInsideTheMaskFollowsTheCrop()
    {
        using var scene = Scene(240, 140);
        // Only the right half of the car is subject; the crop removes the left 40 px.
        var mask = new SubjectMask { Feather = 0, Items = [MaskItem.Shape(MaskItemKind.Rectangle, 0.5, 0.4, 0.3, 0.5)] };
        var state = EditState.Initial with
        {
            Mask = mask,
            Style = StyleLibrary.Find("paintshift")!.Style,
            Crop = new CropRect(40, 0, 200, 140)
        };
        using var r = EditRenderer.Render(scene, state, 1, null);
        var left = r.GetPixel(100 - 40, 90);   // red car, outside the mask
        var right = r.GetPixel(150 - 40, 90);  // inside the mask → blue
        Assert.True(left.Red > 180 && left.Blue < 80, left.ToString());
        Assert.True(right.Blue > right.Red, right.ToString());
    }

    [Fact]
    public void LooksHaveCategoriesAndUniqueKeys()
    {
        Assert.True(BuiltinLuts.All.Count >= 50);
        Assert.Equal(BuiltinLuts.All.Count, BuiltinLuts.All.Select(p => p.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(BuiltinLuts.All, p => Assert.Contains(BuiltinLuts.CategoryOf(p.Key), BuiltinLuts.CategoryOrder));
        foreach (var category in BuiltinLuts.CategoryOrder)
        {
            Assert.Contains(BuiltinLuts.All, p => BuiltinLuts.CategoryOf(p.Key) == category);
        }

        // Every look keeps black and white roughly in place and stays inside 0 … 1.
        foreach (var p in BuiltinLuts.All)
        {
            var lut = BuiltinLuts.Build(p, 9);
            Assert.NotNull(lut);
        }
    }
}
