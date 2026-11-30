using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Luts;
using PICTUREit.Core.Storage;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

public class EditingTests
{
    [Fact]
    public void NeutralAdjustmentsAreIdentity()
    {
        var (r, g, b) = ColorPipeline.Apply(Adjustments.None, 0.3f, 0.6f, 0.9f);
        Assert.Equal(0.3f, r, 4);
        Assert.Equal(0.6f, g, 4);
        Assert.Equal(0.9f, b, 4);
        Assert.Null(EditRenderer.BuildColorLut(Adjustments.None, null, 1));
    }

    [Fact]
    public void ExposureBrightens()
    {
        var (r, _, _) = ColorPipeline.Apply(new Adjustments { Exposure = 50 }, 0.4f, 0.4f, 0.4f);
        Assert.True(r > 0.5f);
        var (grey, _, _) = ColorPipeline.Apply(new Adjustments { Saturation = -100 }, 1f, 0f, 0f);
        Assert.Equal(0.2126f, grey, 3);
    }

    [Fact]
    public void IdentityLutKeepsPixels()
    {
        using var bitmap = TestImages.Gradient(32, 16, alpha: true);
        using var copy = bitmap.Copy();
        Lut3D.Identity(17).ApplyInPlace(copy);
        for (var y = 0; y < 16; y++)
        for (var x = 0; x < 32; x++)
        {
            var a = bitmap.GetPixel(x, y);
            var b = copy.GetPixel(x, y);
            Assert.InRange(Math.Abs(a.Red - b.Red), 0, 2);
            Assert.InRange(Math.Abs(a.Green - b.Green), 0, 2);
            Assert.Equal(a.Alpha, b.Alpha);
        }
    }

    [Fact]
    public void CancelledRenderReturnsNullWithoutException()
    {
        using var bitmap = TestImages.Gradient(256, 128);
        var state = EditState.Initial with
        {
            Adjust = new Adjustments { Exposure = 30, Sharpness = 50 },
            Fx = new Effects { Blur = 40, Grain = 20 }
        };
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Null(EditRenderer.TryRender(bitmap, state, 1, Lut3D.Identity(17), true, cts.Token));

        // Cancelled while the LUT runs: no OperationCanceledException leaves the parallel loop.
        var copy = bitmap.Copy();
        Lut3D.Identity(17).ApplyInPlace(copy, cts.Token);
        copy.Dispose();

        using var done = EditRenderer.TryRender(bitmap, state, 1, null);
        Assert.NotNull(done);
    }

    [Fact]
    public void RenderCropsAndRotates()
    {
        using var bitmap = TestImages.Gradient(64, 32);
        var state = EditState.Initial with { Orientation = new Orientation(1, false), Crop = new CropRect(0, 0, 32, 40) };
        using var result = EditRenderer.Render(bitmap, state, 1, null);
        Assert.Equal(32, result.Width);
        Assert.Equal(40, result.Height);

        // Preview at half size gives half the pixels.
        using var preview = EditRenderer.Render(BitmapOps.Resize(bitmap, 32, 16), state, 0.5, null);
        Assert.Equal(16, preview.Width);
        Assert.Equal(20, preview.Height);
    }

    [Fact]
    public void VignetteDarkensCornersAndSharpenKeepsSize()
    {
        using var bitmap = BitmapOps.Create(100, 60, opaque: true);
        bitmap.Erase(new SKColor(200, 200, 200));
        var state = EditState.Initial with { Adjust = new Adjustments { Vignette = 60, Sharpness = 50 } };
        using var result = EditRenderer.Render(bitmap, state, 1, null);
        Assert.Equal(100, result.Width);
        using var v = bitmap.Copy();
        EditRenderer.ApplyVignette(v, 0.6f);
        Assert.True(v.GetPixel(0, 0).Red < 140, "vignette only: " + v.GetPixel(0, 0));
        Assert.True(result.GetPixel(0, 0).Red < 160, "full: " + result.GetPixel(0, 0) + " center " + result.GetPixel(50, 30));
        Assert.InRange(result.GetPixel(50, 30).Red, 195, 205);
    }

    [Fact]
    public void StraightenedCropStaysInside()
    {
        var max = CropMath.MaxCentered(400, 300, 10);
        Assert.True(CropMath.Valid(400, 300, 10, max));
        Assert.False(CropMath.Valid(400, 300, 10, CropRect.Full(400, 300)));

        // Dragging outside is stopped at the edge.
        var small = new CropRect(max.CenterX - 50, max.CenterY - 40, 100, 80);
        var constrained = CropMath.Constrain(400, 300, 10, small, small with { X = small.X - 400 });
        Assert.True(CropMath.Valid(400, 300, 10, constrained));
        Assert.True(constrained.X < small.X);
        Assert.True(constrained.X > small.X - 400);
    }

    [Fact]
    public void PowerOfTwoHelpers()
    {
        Assert.Equal(512, CropMath.FloorPowerOfTwo(700));
        Assert.Equal(1024, CropMath.NearestPowerOfTwo(800));
        Assert.Equal(512, CropMath.NearestPowerOfTwo(700));
        Assert.Equal(new CropRect(1, 2, 12, 8), CropMath.Snap(new CropRect(1.2, 2.4, 13.9, 7.1), 4));
    }

    [Fact]
    public void AutoEnhanceBrightensDarkImage()
    {
        using var bitmap = BitmapOps.Create(50, 50, opaque: true);
        bitmap.Erase(new SKColor(40, 40, 40));
        for (var x = 0; x < 50; x++)
        {
            bitmap.SetPixel(x, 0, new SKColor((byte)(x * 2), (byte)(x * 2), (byte)(x * 2)));
        }

        var suggestion = AutoEnhance.Suggest(bitmap);
        Assert.True(suggestion.Brightness > 0);
    }

    [Fact]
    public void CubeRoundTrip()
    {
        var lut = BuiltinLuts.Build(BuiltinLuts.Find("Sepia")!, 17);
        var text = LutFormats.WriteCube(lut, "Sepia");
        var parsed = LutFormats.ParseCube(text);
        Assert.Equal(17, parsed.Size);
        Assert.Equal("Sepia", parsed.Title);
        Assert.Equal(lut.Data[300], parsed.Data[300], 4);
    }

    [Fact]
    public void Cube1DIsConverted()
    {
        var text = "LUT_1D_SIZE 2\n0 0 0\n0.5 1 1\n";
        var lut = LutFormats.ParseCube(text);
        var (r, g, _) = lut.Sample(1, 1, 1);
        Assert.Equal(0.5f, r, 3);
        Assert.Equal(1f, g, 3);
    }

    [Theory]
    [InlineData(LutFileFormat.Hald)]
    [InlineData(LutFileFormat.UnityStrip)]
    [InlineData(LutFileFormat.UnrealStrip)]
    [InlineData(LutFileFormat.Cube)]
    public void ImageLutsRoundTrip(LutFileFormat format)
    {
        var lut = BuiltinLuts.Build(BuiltinLuts.Find("TealOrange")!, 33);
        var path = Path.Combine(TestImages.TempFolder(), "lut" + LutFormats.Extension(format));
        LutFormats.Save(lut, path, format);
        var loaded = LutFormats.Load(path);
        // 8-bit images and resampling: compare a few colors within a small tolerance.
        foreach (var (r, g, b) in new[] { (0.1f, 0.2f, 0.3f), (0.8f, 0.5f, 0.2f), (0.5f, 0.5f, 0.5f), (1f, 0f, 1f) })
        {
            var expected = lut.Sample(r, g, b);
            var actual = loaded.Sample(r, g, b);
            Assert.InRange(Math.Abs(expected.R - actual.R), 0, 0.03);
            Assert.InRange(Math.Abs(expected.G - actual.G), 0, 0.03);
            Assert.InRange(Math.Abs(expected.B - actual.B), 0, 0.03);
        }
    }

    [Fact]
    public void LibraryImportExportPackage()
    {
        var paths = AppPaths.ForRoot(TestImages.TempFolder());
        var library = new LutLibrary(paths);
        var builtins = library.List();
        Assert.True(builtins.Count >= 10);

        var cube = Path.Combine(TestImages.TempFolder(), "My Look.cube");
        File.WriteAllText(cube, LutFormats.WriteCube(Lut3D.Identity(9), "My Look"));
        var entry = library.Import(cube);
        Assert.Equal(LutSource.User, entry.Source);
        Assert.Contains(library.List(), e => e.Id == entry.Id);

        var package = Path.Combine(TestImages.TempFolder(), "lib" + LutLibrary.PackageExtension);
        library.Export(library.List().Where(e => e.Source == LutSource.User || e.Name == "Sepia"), package);

        var other = new LutLibrary(AppPaths.ForRoot(TestImages.TempFolder()));
        var first = other.ImportPackage(package);
        Assert.Equal(2, first.Imported);
        var second = other.ImportPackage(package);
        Assert.Equal(2, second.Renamed);
        Assert.Equal(4, other.List().Count(e => e.Source == LutSource.User));
    }

    [Fact]
    public void ThumbnailCacheStoresAndTrims()
    {
        var folder = TestImages.TempFolder();
        var cache = new ThumbnailCache(folder, 1);
        using var bitmap = TestImages.Gradient(64, 64);
        var key = ThumbnailCache.Key("C:\\a.jpg", 1, DateTime.UtcNow, 160);
        cache.Put(key, bitmap);
        using var loaded = cache.TryGet(key);
        Assert.NotNull(loaded);
        Assert.Equal(64, loaded!.Width);
        Assert.True(cache.Trim() <= 1024 * 1024);
    }
}
