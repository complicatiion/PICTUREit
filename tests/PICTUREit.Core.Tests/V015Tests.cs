using System.Collections.Immutable;
using PICTUREit.Core.Cli;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Settings;
using PICTUREit.Core.Storage;
using PICTUREit.Core.Slideshow;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace PICTUREit.Core.Tests;

/// <summary>0.1.5: flare layers, balanced lens blur, real depth, mask opacity, slideshow (transitions, timeline, video frames).</summary>
public sealed class V015Tests(ITestOutputHelper output)
{
    private static SKBitmap Dark(int w = 240, int h = 160)
    {
        var b = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        b.Erase(new SKColor(25, 28, 40));
        return b;
    }

    private static SKBitmap Pattern(int w = 240, int h = 160)
    {
        var b = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                b.SetPixel(x, y, ((x / 6) + (y / 6)) % 2 == 0 ? new SKColor(230, 230, 230) : new SKColor(20, 20, 20));
            }
        }

        return b;
    }

    private static long Diff(SKBitmap a, SKBitmap b, SKRectI? area = null)
    {
        var r = area ?? new SKRectI(0, 0, a.Width, a.Height);
        long sum = 0;
        for (var y = r.Top; y < r.Bottom; y += 2)
        {
            for (var x = r.Left; x < r.Right; x += 2)
            {
                var p = a.GetPixel(x, y);
                var q = b.GetPixel(x, y);
                sum += Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue);
            }
        }

        return sum;
    }

    private static readonly LensFlare Sun = FlarePresets.All[0].Values;

    // ------------------------------------------------------------------------------------------------ flare layers

    [Fact]
    public void LegacySingleFlareBecomesTheFirstLayer()
    {
        var old = EditState.Initial with { Flare = Sun with { X = 0.3, Y = 0.3 } };
        Assert.Single(old.FlareLayers);
        Assert.True(old.HasVisibleFlares);
        var two = old.WithFlares([.. old.FlareLayers, Sun with { X = 0.7, Y = 0.6 }]);
        Assert.Equal(2, two.FlareLayers.Length);
        Assert.True(two.Flare.IsNeutral); // the legacy field is dropped once layers are written
    }

    [Fact]
    public void TwoFlaresDrawMoreThanOneAndHiddenDrawsNothing()
    {
        using var src = Dark();
        var one = EditState.Initial.WithFlares([Sun with { X = 0.25, Y = 0.3 }]);
        var two = one.WithFlares([.. one.FlareLayers, Sun with { X = 0.75, Y = 0.7 }]);
        var hidden = one.WithFlares([Sun with { X = 0.25, Y = 0.3, Visible = false }]);
        using var r1 = EditRenderer.Render(src, one, 1, null);
        using var r2 = EditRenderer.Render(src, two, 1, null);
        using var rh = EditRenderer.Render(src, hidden, 1, null);
        var right = new SKRectI(150, 80, 240, 160);
        Assert.True(Diff(r1, r2, right) > 20000, "second light missing");
        Assert.Equal(0, Diff(src, rh));
        Assert.True(hidden.IsUnchanged);
    }

    [Fact]
    public void RecipeKeepsAllFlareLayers()
    {
        var state = EditState.Initial.WithFlares([Sun with { X = 0.2, Y = 0.2, Name = "Links" }, Sun with { X = 0.8, Y = 0.3, Visible = false }]);
        var recipe = EditRecipe.From(state, RecipeParts.Style, "two");
        var back = EditRecipe.FromJson(recipe.ToJson())!;
        var applied = back.ApplyTo(EditState.Initial);
        Assert.Equal(2, applied.FlareLayers.Length);
        Assert.Equal("Links", applied.FlareLayers[0].Name);
        Assert.False(applied.FlareLayers[1].Visible);

        // A 0.1.4 recipe with the single "Flare" still works.
        var legacy = EditRecipe.FromJson("""{ "Name": "old", "Parts": "Style", "Flare": { "PresetId": "sun", "Intensity": 80 } }""")!;
        Assert.Single(legacy.ApplyTo(EditState.Initial).FlareLayers);
    }

    // ------------------------------------------------------------------------------------------------ lens blur

    [Fact]
    public void LensBlurIsBalanced()
    {
        // Old curve: linear up to 5 %. New: curve, at most 2.8 %, much finer in the middle.
        var half = LocalRenderer.BlurSize(LocalAdjust.None with { Blur = 50 }, 6000);
        var full = LocalRenderer.BlurSize(LocalAdjust.None with { Blur = 100 }, 6000);
        output.WriteLine($"50 → {half:0} px, 100 → {full:0} px");
        Assert.InRange(full, 160, 175);
        Assert.InRange(half, 45, 65);
        Assert.True(half < 0.05f * 6000 / 2);
    }

    [Fact]
    public void RealDepthGrowsTheBlurAlongTheGradient()
    {
        using var src = Pattern();
        var local = LocalAdjust.None with { Blur = 60, Bokeh = 0, Gradient = true, GradientX1 = 0.5, GradientY1 = 0, GradientX2 = 0.5, GradientY2 = 1 };
        var state = EditState.Initial with { Local = local }; // empty mask: everything is background
        using var fade = EditRenderer.Render(src, state with { Local = local with { ProgressiveDepth = false } }, 1, null);
        using var depth = EditRenderer.Render(src, state, 1, null);
        var middle = new SKRectI(0, 60, 240, 100);
        var d = Diff(fade, depth, middle);
        output.WriteLine($"fade vs real depth (middle): {d}");
        Assert.True(d > 5000, d.ToString());
    }

    [Fact]
    public void MaskStrokeOpacityMarksPartly()
    {
        var stroke = MaskItem.Stroke([0.2f, 0.5f, 0.8f, 0.5f], 0.2, 1);
        using var full = MaskRenderer.Render(200, 100, SubjectMask.Empty with { Items = [stroke] }, Orientation.Identity);
        using var half = MaskRenderer.Render(200, 100, SubjectMask.Empty with { Items = [stroke with { Flow = 0.4 }] }, Orientation.Identity);
        var a = full.GetPixel(100, 50).Alpha;
        var b = half.GetPixel(100, 50).Alpha;
        output.WriteLine($"full {a}, 40 % {b}");
        Assert.True(b < a * 0.7 && b > 0, $"{a} {b}");
    }

    // ------------------------------------------------------------------------------------------------ slideshow

    [Fact]
    public void TransitionsStartOldAndEndNew()
    {
        foreach (var kind in Enum.GetValues<SlideTransition>().Where(k => k is not SlideTransition.Random))
        {
            var start = TransitionMath.At(kind, 0);
            var end = TransitionMath.At(kind, 1);
            if (kind != SlideTransition.None)
            {
                Assert.True(start.From.Opacity >= 0.99 && Math.Abs(start.From.Dx) < 1e-9 && Math.Abs(start.From.Dy) < 1e-9, kind + " start");
                Assert.True(start.Flash < 1e-9, kind + " flash at start");
            }

            var visible = end.To.Opacity >= 0.99 && Math.Abs(end.To.Dx) < 1e-9 && Math.Abs(end.To.Dy) < 1e-9 && Math.Abs(end.To.Scale - 1) < 1e-9;
            var wipeDone = end.To.Wipe is not { } w || TransitionMath.WipeAlpha(w, 1) >= 0.99;
            Assert.True(visible && wipeDone && end.Flash < 1e-9, kind + " end");
        }

        // Random: fixed per index, always a real transition.
        for (var i = 0; i < 40; i++)
        {
            var r = TransitionMath.Resolve(SlideTransition.Random, i);
            Assert.Equal(r, TransitionMath.Resolve(SlideTransition.Random, i));
            Assert.NotEqual(SlideTransition.Random, r);
            Assert.NotEqual(SlideTransition.None, r);
        }
    }

    [Fact]
    public void TimelineLengthAndTransitionFrames()
    {
        var options = new SlideshowOptions { Duration = 3, TransitionDuration = 1, Transition = SlideTransition.WipeLeft };
        var timeline = new SlideTimeline(3, options);
        Assert.Equal(12.6, timeline.Total, 3); // fade in 0.8 + 3 × 3 + 2 × 1 + fade out 0.8
        Assert.Equal(378, timeline.FrameCount(30));
        Assert.Null(timeline.At(0.8 + 1.5).To);
        var mid = timeline.At(0.8 + 3 + 0.5);
        Assert.Equal(0, mid.From);
        Assert.Equal(1, mid.To);
        Assert.Equal(0.5, mid.T, 3);
        Assert.Equal(0, timeline.At(0).Fade, 3);
        Assert.Equal(2, timeline.At(timeline.Total - 0.1).From);

        var noTransitions = new SlideTimeline(3, options with { TransitionsEnabled = false });
        Assert.Equal(9, noTransitions.Total, 3);
        Assert.Null(noTransitions.At(3.5).To);
        Assert.Equal(1, noTransitions.At(3.5).From);
    }

    private sealed class FrameSink : IVideoSink
    {
        public int Frames;
        public long LastIndex = -1;
        public List<double> Brightness { get; } = [];
        public bool Finished;

        public void WriteFrame(ReadOnlySpan<byte> bgra, long frameIndex)
        {
            Frames++;
            Assert.Equal(LastIndex + 1, frameIndex);
            LastIndex = frameIndex;
            long sum = 0;
            for (var i = 0; i < bgra.Length; i += 4 * 17)
            {
                sum += bgra[i] + bgra[i + 1] + bgra[i + 2];
            }

            Brightness.Add(sum / (bgra.Length / (4.0 * 17)) / 3);
        }

        public void Finish() => Finished = true;

        public void Dispose()
        {
        }
    }

    [Fact]
    public void VideoFramesFollowTheTimeline()
    {
        var folder = TestImages.TempFolder();
        var colors = new[] { SKColors.Red, SKColors.Lime, SKColors.Blue };
        var files = new List<string>();
        for (var i = 0; i < colors.Length; i++)
        {
            using var b = new SKBitmap(new SKImageInfo(320, 200, SKColorType.Bgra8888, SKAlphaType.Premul));
            b.Erase(colors[i]);
            var path = Path.Combine(folder, $"slide{i + 1}.png");
            using (var data = SKImage.FromBitmap(b).Encode(SKEncodedImageFormat.Png, 100))
            using (var f = File.Create(path))
            {
                data.SaveTo(f);
            }

            files.Add(path);
        }

        File.WriteAllText(Path.Combine(folder, "notes.txt"), "not a picture");
        var found = SlideshowSources.FromFolder(folder, false);
        Assert.Equal(files, found);

        var options = new SlideshowOptions { Duration = 1, TransitionDuration = 0.5, Transition = SlideTransition.Random, KenBurns = true, ShowFileName = true };
        var video = new SlideshowVideoOptions { Width = 160, Height = 90, Fps = 10 };
        var sink = new FrameSink();
        SlideshowVideo.Render(found, options, video, sink);
        var expected = new SlideTimeline(3, options).FrameCount(10);
        Assert.Equal(expected, sink.Frames);
        Assert.True(sink.Finished);
        Assert.True(sink.Brightness[0] < 5, "starts black");
        Assert.True(sink.Brightness[sink.Frames / 2] > 40, "pictures visible");
    }

    [Fact]
    public void SlideshowCommandLineAndSettings()
    {
        var cli = CommandLine.Parse(["--slideshow", @"D:\Fotos"]);
        Assert.Equal(CliAction.Slideshow, cli.Action);
        Assert.True(cli.IsBatch); // no main window needed
        Assert.Single(cli.Files);

        var root = TestImages.TempFolder();
        var paths = AppPaths.ForRoot(root);
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile, """{ "SlideDuration": 500, "SlideTransitionDuration": 0, "SlideTransition": "Heart", "SlideBackground": "x" }""");
        var s = new SettingsStore(paths).Load();
        Assert.Equal(60, s.SlideDuration);
        Assert.Equal(0.3, s.SlideTransitionDuration, 3);
        Assert.Equal("Crossfade", s.SlideTransition);
        Assert.Equal("Black", s.SlideBackground);
        Assert.Equal(4, new AppSettings().SlideshowOptions().Duration);
    }

    [Fact]
    public void FolderSlideshowVerbInSetupAndApp()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "build", "installer", "pictureit.iss")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var iss = File.ReadAllText(Path.Combine(dir!.FullName, "build", "installer", "pictureit.iss"));
        Assert.Contains(@"Directory\shell\PICTUREit.Slideshow", iss);
        Assert.Contains(@"Directory\Background\shell\PICTUREit.Slideshow", iss);
        Assert.Contains("--slideshow \"%V\"", iss);
        var menu = File.ReadAllText(Path.Combine(dir.FullName, "src", "PICTUREit.Platform.Windows", "Shell", "ShellMenu.cs"));
        Assert.Contains("--slideshow", menu);
    }
}
