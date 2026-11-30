using PICTUREit.Core.Imaging;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

public class OrientationTests
{
    [Fact]
    public void ExifRoundTrip()
    {
        for (var i = 1; i <= 8; i++)
        {
            Assert.Equal(i, Orientation.FromExif(i).ToExif());
        }
    }

    [Fact]
    public void FourClockwiseRotationsAreIdentity()
    {
        var o = Orientation.Identity;
        for (var i = 0; i < 4; i++)
        {
            o = o.RotateClockwise();
        }

        Assert.True(o.IsIdentity);
    }

    [Fact]
    public void FlipTwiceIsIdentity()
    {
        Assert.True(Orientation.Identity.FlipHorizontal().FlipHorizontal().IsIdentity);
        Assert.True(Orientation.FromExif(6).FlipVertical().FlipVertical().ToExif() == 6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void InverseUndoes(int exif)
    {
        var o = Orientation.FromExif(exif);
        Assert.True(o.Then(o.Inverse()).IsIdentity);
    }

    [Fact]
    public void RotatingExif6ClockwiseGives3()
    {
        // Stored image needs 90° CW (6); the user rotates 90° CW once more → 180° (3).
        Assert.Equal(3, Orientation.FromExif(6).RotateClockwise().ToExif());
        Assert.Equal(1, Orientation.FromExif(8).RotateClockwise().ToExif());
    }

    [Fact]
    public void ApplyRotatesPixels()
    {
        using var source = TestImages.Gradient(4, 2);
        using var cw = new Orientation(1, false).ApplyTo(source);
        Assert.Equal(2, cw.Width);
        Assert.Equal(4, cw.Height);
        // Top-left (red) moves to top-right after 90° clockwise.
        Assert.Equal(new SKColor(255, 0, 0), cw.GetPixel(1, 0));

        using var flipped = new Orientation(0, true).ApplyTo(source);
        Assert.Equal(new SKColor(255, 0, 0), flipped.GetPixel(3, 0));
    }

    [Fact]
    public void ApplyMatchesExifMeaningForTranspose()
    {
        using var source = TestImages.Gradient(4, 2);
        // EXIF 5 = transpose: (x, y) → (y, x).
        using var t = Orientation.FromExif(5).ApplyTo(source);
        Assert.Equal(source.GetPixel(3, 1), t.GetPixel(1, 3));
        Assert.Equal(source.GetPixel(2, 0), t.GetPixel(0, 2));
    }
}
