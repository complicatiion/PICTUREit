using PICTUREit.Core.Cli;
using PICTUREit.Core.Conversion;
using PICTUREit.Core.Imaging;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

public sealed class ConversionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pictureit-conv-" + Guid.NewGuid().ToString("N"));

    public ConversionTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private string Write(string name, int w, int h, bool alpha = false, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = BitmapOps.Create(w, h, opaque: !alpha);
        using (var c = new SKCanvas(bitmap))
        {
            c.Clear(alpha ? SKColors.Transparent : SKColors.SteelBlue);
            using var p = new SKPaint { Color = SKColors.Orange, IsAntialias = true };
            c.DrawCircle(w / 2f, h / 2f, Math.Min(w, h) / 3f, p);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 95);
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Fact]
    public void WebpToJpegNextToSource()
    {
        var src = Write("photo.webp", 320, 200, format: SKEncodedImageFormat.Webp);
        var r = Converter.Convert(src, ConversionPreset.ToJpeg);
        Assert.Equal(ConversionStatus.Done, r.Status);
        Assert.Equal(Path.Combine(_dir, "photo.jpg"), r.Target);
        using var decoded = ImageDecoder.Decode(r.Target!);
        Assert.Equal(320, decoded.Bitmap.Width);
        Assert.True(File.Exists(src)); // original untouched

        // Second run: never overwrites.
        var again = Converter.Convert(src, ConversionPreset.ToJpeg);
        Assert.Equal(Path.Combine(_dir, "photo (2).jpg"), again.Target);
    }

    [Fact]
    public void SameFormatIsSkipped()
    {
        var src = Write("a.png", 50, 50);
        var r = Converter.Convert(src, ConversionPreset.ToPng);
        Assert.Equal(ConversionStatus.Skipped, r.Status);
        Assert.Equal(ConversionNote.SameFormat, r.Note);
    }

    [Fact]
    public void CompressScalesAndKeepsAlphaAsPng()
    {
        var big = Write("big.png", 3000, 1500);
        var web = Converter.Convert(big, ConversionPreset.Web);
        Assert.Equal(ConversionStatus.Done, web.Status);
        Assert.EndsWith("big_web.jpg", web.Target);
        using (var d = ImageDecoder.Decode(web.Target!))
        {
            Assert.Equal(1920, d.Bitmap.Width);
            Assert.Equal(960, d.Bitmap.Height);
        }

        var logo = Write("logo.png", 400, 400, alpha: true);
        var mail = Converter.Convert(logo, ConversionPreset.Mail);
        Assert.Equal(ConversionNote.KeptPngForAlpha, mail.Note);
        Assert.EndsWith("logo_mail.png", mail.Target);

        // Small images are never enlarged.
        var small = Write("small.png", 300, 200);
        var s = Converter.Convert(small, ConversionPreset.Web);
        using var sd = ImageDecoder.Decode(s.Target!);
        Assert.Equal(300, sd.Bitmap.Width);
    }

    [Fact]
    public void TransparentToJpegUsesBackground()
    {
        var logo = Write("t.png", 64, 64, alpha: true);
        var r = Converter.Convert(logo, ConversionPreset.ToJpeg with { Background = SKColors.Black });
        using var d = ImageDecoder.Decode(r.Target!);
        var corner = d.Bitmap.GetPixel(1, 1);
        Assert.True(corner.Red < 10 && corner.Green < 10 && corner.Blue < 10);
    }

    [Fact]
    public void BrokenAndUnknownFilesReportInsteadOfThrowing()
    {
        var broken = Path.Combine(_dir, "broken.jpg");
        File.WriteAllBytes(broken, [0xFF, 0xD8, 0xFF, 0x00, 1, 2, 3]);
        Assert.Equal(ConversionStatus.Failed, Converter.Convert(broken, ConversionPreset.ToPng).Status);

        var text = Path.Combine(_dir, "notes.txt");
        File.WriteAllText(text, "hello");
        Assert.Equal(ConversionNote.NotAnImage, Converter.Convert(text, ConversionPreset.ToPng).Note);
    }

    [Fact]
    public async Task BatchGivesDistinctTargetsForSameName()
    {
        var a = Write("x.webp", 40, 40, format: SKEncodedImageFormat.Webp);
        var b = Write("x.png", 40, 40);
        var results = await BatchConverter.RunAsync([a, b], ConversionPreset.ToJpeg, parallelism: 2);
        Assert.All(results, r => Assert.Equal(ConversionStatus.Done, r.Status));
        Assert.Equal(2, results.Select(r => r.Target).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public async Task BatchCancelMarksRest()
    {
        var files = Enumerable.Range(0, 6).Select(i => Write($"c{i}.png", 64, 64)).ToArray();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var results = await BatchConverter.RunAsync(files, ConversionPreset.ToJpeg, token: cts.Token);
        Assert.All(results, r => Assert.Equal(ConversionStatus.Canceled, r.Status));
        Assert.Empty(Directory.GetFiles(_dir, "*.jpg"));
    }

    [Fact]
    public void NamePattern()
    {
        var now = new DateTime(2026, 11, 12, 9, 5, 7);
        var preset = ConversionPreset.ToWebp with { NamePattern = "{name}_{date}_{time}_{format}", OutputFolder = _dir };
        var target = Converter.TargetPath(Path.Combine("C:", "x", "Bild.png"), preset, OutputFormat.Webp, _ => false, now);
        Assert.Equal(Path.Combine(_dir, "Bild_2026-11-12_09-05-07_webp.webp"), target);
        var unsafeName = Converter.TargetPath("a.png", preset with { NamePattern = "{name}:?*" }, OutputFormat.Png, _ => false, now);
        Assert.DoesNotContain("?", Path.GetFileName(unsafeName));
    }

    [Theory]
    [InlineData(new[] { "C:\\a.webp" }, CliAction.Open, null)]
    [InlineData(new[] { "--edit", "C:\\a.webp" }, CliAction.Edit, null)]
    [InlineData(new[] { "--convert", "png", "C:\\a.webp", "C:\\b.gif" }, CliAction.Convert, "png")]
    [InlineData(new[] { "--compress", "web", "C:\\a.jpg" }, CliAction.Compress, "web")]
    [InlineData(new[] { "--convert-dialog", "C:\\a.jpg" }, CliAction.ConvertDialog, null)]
    [InlineData(new[] { "--convert", "tiff", "C:\\a.jpg" }, CliAction.ConvertDialog, null)]
    [InlineData(new string[0], CliAction.Activate, null)]
    [InlineData(new[] { "--activate" }, CliAction.Activate, null)]
    public void ParsesCommandLine(string[] args, CliAction action, string? preset)
    {
        var cl = CommandLine.Parse(args);
        Assert.Equal(action, cl.Action);
        Assert.Equal(preset, cl.Preset?.Id);
    }

    [Fact]
    public void CommandLineOptionsAndMerging()
    {
        var cl = CommandLine.Parse(["--compress", "mail", "--quality", "60", "--max", "800", "--out", "D:\\out", "--strip-metadata", "--quiet", "--bogus", "f.jpg"]);
        Assert.Equal(60, cl.Preset!.Quality);
        Assert.Equal(800, cl.Preset.MaxSide);
        Assert.Equal("D:\\out", cl.Preset.OutputFolder);
        Assert.True(cl.Quiet);
        Assert.Contains("--bogus", cl.Errors);
        Assert.Single(cl.Files);

        var a = CommandLine.Parse(["--convert", "jpg", "a.webp"]);
        var b = CommandLine.Parse(["--convert", "jpg", "b.webp"]);
        var c = CommandLine.Parse(["--convert", "png", "c.webp"]);
        Assert.True(a.CanMergeWith(b));
        Assert.False(a.CanMergeWith(c));
        Assert.False(CommandLine.Parse(["a.jpg"]).CanMergeWith(CommandLine.Parse(["b.jpg"])));

        var abs = CommandLine.Absolutize(["--convert", "jpg", "rel.webp", "--out", "sub"], _dir);
        Assert.Equal(["--convert", "jpg", Path.Combine(_dir, "rel.webp"), "--out", Path.Combine(_dir, "sub")], abs);
    }
}
