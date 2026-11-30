using System.Collections.Immutable;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

public class RedactionTests
{
    /// <summary>1-px stripes: maximum detail, so any blur or mosaic is easy to measure.</summary>
    private static SKBitmap Stripes(int w, int h)
    {
        var bitmap = BitmapOps.Create(w, h, opaque: true);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            bitmap.SetPixel(x, y, ((x + y) & 1) == 0 ? SKColors.White : SKColors.Black);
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
            var v = b.GetPixel(x, y).Red;
            sum += v;
            sq += v * v;
            n++;
        }

        var mean = sum / n;
        return sq / n - mean * mean;
    }

    private static EditState With(params Redaction[] items) => EditState.Initial with { Redactions = [.. items] };

    [Theory]
    [InlineData(RedactionMode.Blur)]
    [InlineData(RedactionMode.Pixelate)]
    [InlineData(RedactionMode.Fill)]
    public void AreaIsHiddenAndOutsideUntouched(RedactionMode mode)
    {
        using var source = Stripes(200, 100);
        var state = With(new Redaction(0.25, 0.2, 0.5, 0.4) { Mode = mode });
        Assert.False(state.IsOrientationOnly);
        Assert.False(state.IsUnchanged);

        using var result = EditRenderer.Render(source, state, 1, null);
        var inside = new SKRectI(60, 30, 140, 50);
        Assert.True(Variance(source, inside) > 10000);
        Assert.True(Variance(result, inside) < 300, $"{mode}: {Variance(result, inside)}");
        if (mode == RedactionMode.Fill)
        {
            Assert.Equal(SKColors.Black, result.GetPixel(100, 40));
        }

        // Outside the area nothing changes.
        foreach (var (x, y) in new[] { (5, 5), (190, 95), (20, 50), (180, 10), (100, 5), (100, 95) })
        {
            Assert.Equal(source.GetPixel(x, y), result.GetPixel(x, y));
        }
    }

    [Fact]
    public void EllipseKeepsCorners()
    {
        using var source = Stripes(100, 100);
        using var result = EditRenderer.Render(source, With(new Redaction(0.1, 0.1, 0.8, 0.8) { Shape = RedactionShape.Ellipse, Mode = RedactionMode.Fill }), 1, null);
        Assert.Equal(SKColors.Black, result.GetPixel(50, 50));
        Assert.Equal(source.GetPixel(13, 13), result.GetPixel(13, 13)); // inside the box, outside the ellipse
    }

    [Fact]
    public void AreaFollowsRotationAndCrop()
    {
        using var source = Stripes(200, 100);
        // Left quarter of the upright image is filled; then rotate 90° clockwise → the area is at the top.
        var state = With(new Redaction(0, 0, 0.25, 1) { Mode = RedactionMode.Fill }) with { Orientation = new Orientation(1, false) };
        using var result = EditRenderer.Render(source, state, 1, null);
        Assert.Equal(100, result.Width);
        Assert.Equal(200, result.Height);
        Assert.Equal(SKColors.Black, result.GetPixel(50, 10));
        Assert.Equal(SKColors.Black, result.GetPixel(90, 45));
        Assert.True(Variance(result, new SKRectI(10, 60, 90, 190)) > 10000); // rest keeps its stripes

        // Crop after redaction: the black part stays black in the cropped result.
        var cropped = state with { Crop = new CropRect(0, 0, 100, 40) };
        using var c = EditRenderer.Render(source, cropped, 1, null);
        Assert.Equal(SKColors.Black, c.GetPixel(50, 20));
    }

    [Fact]
    public void OrientedRoundTrip()
    {
        var r = new Redaction(0.1, 0.2, 0.3, 0.15);
        for (var rot = 0; rot < 4; rot++)
        foreach (var flip in new[] { false, true })
        {
            var o = new Orientation(rot, flip);
            var back = r.ToOriented(o).FromOriented(o);
            Assert.Equal(r.X, back.X, 5);
            Assert.Equal(r.Y, back.Y, 5);
            Assert.Equal(r.Width, back.Width, 5);
            Assert.Equal(r.Height, back.Height, 5);
        }

        var rotated = r.ToOriented(new Orientation(1, false));
        Assert.Equal(0.15, rotated.Width, 5);
        Assert.Equal(0.3, rotated.Height, 5);
    }

    [Fact]
    public void PreviewAndExportMatch()
    {
        using var full = Stripes(400, 200);
        using var half = BitmapOps.Resize(full, 200, 100);
        var state = With(new Redaction(0.2, 0.2, 0.3, 0.3) { Mode = RedactionMode.Pixelate, Strength = 100 });
        using var a = EditRenderer.Render(full, state, 1, null);
        using var b = EditRenderer.Render(half, state, 0.5, null);
        Assert.Equal(400, a.Width);
        Assert.Equal(200, b.Width);
    }

    [Fact]
    public void NormalizeClampsIntoImage()
    {
        var r = new Redaction(0.9, -0.2, 0.5, 0.0001) { Strength = 500 }.Normalize();
        Assert.True(r.X + r.Width <= 1.0000001);
        Assert.True(r.Y >= 0);
        Assert.True(r.Height >= Redaction.MinSize);
        Assert.Equal(100, r.Strength);
        Assert.True(EditState.Initial.Redactions.IsEmpty);
        Assert.True(EditState.Initial.IsUnchanged);
    }
}
