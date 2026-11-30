using System.Diagnostics;
using PICTUREit.Core.Editing;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace PICTUREit.Core.Tests;

/// <summary>0.1.4: flare parts and presets, rain, dirt, light behind the subject, HSL per colour, partial recipes.</summary>
public sealed class V014Tests(ITestOutputHelper output)
{
    private static SKBitmap Dark(int w = 240, int h = 160)
    {
        var b = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        b.Erase(new SKColor(25, 28, 40));
        return b;
    }

    private static long Diff(SKBitmap a, SKBitmap b)
    {
        long sum = 0;
        for (var y = 0; y < a.Height; y += 2)
        {
            for (var x = 0; x < a.Width; x += 2)
            {
                var p = a.GetPixel(x, y);
                var q = b.GetPixel(x, y);
                sum += Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue);
            }
        }

        return sum;
    }

    [Fact]
    public void ElevenPresetsAllDifferent()
    {
        Assert.Equal(11, FlarePresets.All.Count);
        Assert.Equal(FlarePresets.All.Count, FlarePresets.All.Select(p => p.Id).Distinct().Count());
        var renders = FlarePresets.All.Select(p =>
        {
            var b = Dark();
            FlareRenderer.Apply(b, p.Values with { X = 0.3, Y = 0.3 });
            return b;
        }).ToList();
        for (var i = 0; i < renders.Count; i++)
        {
            for (var j = i + 1; j < renders.Count; j++)
            {
                Assert.True(Diff(renders[i], renders[j]) > 20000, $"{FlarePresets.All[i].Id} ~ {FlarePresets.All[j].Id}");
            }
        }

        // Spark and headlight must look clearly different now.
        var spark = renders[FlarePresets.All.ToList().FindIndex(p => p.Id == "spark")];
        var head = renders[FlarePresets.All.ToList().FindIndex(p => p.Id == "headlight")];
        var d = Diff(spark, head);
        output.WriteLine($"spark vs headlight: {d}");
        Assert.True(d > 30000, d.ToString());
        renders.ForEach(r => r.Dispose());
    }

    [Theory]
    [InlineData("Glow")]
    [InlineData("Ring")]
    [InlineData("Rays")]
    [InlineData("Streak")]
    [InlineData("Ghosts")]
    [InlineData("Dirt")]
    [InlineData("Rain")]
    public void EveryPartChangesThePicture(string part)
    {
        var base0 = new LensFlare { PresetId = "test", Glow = 0, Ring = 0, Rays = 0, Streak = 0, Ghosts = 0, Dirt = 0, Rain = 0, CoreSize = 10 };
        var with = part switch
        {
            "Glow" => base0 with { Glow = 100 },
            "Ring" => base0 with { Ring = 100 },
            "Rays" => base0 with { Rays = 100, RayCount = 8 },
            "Streak" => base0 with { Streak = 100, StreakBlur = 60 },
            "Ghosts" => base0 with { Ghosts = 6 },
            "Dirt" => base0 with { Glow = 100, Dirt = 100, DirtGrunge = 80, DirtKind = DirtKind.Dust },
            _ => base0 with { Rain = 100, RainLightOnly = false }
        };
        using var a = Dark();
        using var b = Dark();
        FlareRenderer.Apply(a, part == "Dirt" ? base0 with { Glow = 100 } : base0);
        FlareRenderer.Apply(b, with);
        Assert.True(Diff(a, b) > 500, part);
    }

    [Fact]
    public void BlurSoftensRaysAndStreak()
    {
        var sharp = new LensFlare { PresetId = "t", Glow = 0, Ring = 0, Ghosts = 0, Rays = 100, RayCount = 4, RayBlur = 0, Streak = 100, StreakBlur = 0 };
        using var a = Dark();
        using var b = Dark();
        FlareRenderer.Apply(a, sharp);
        FlareRenderer.Apply(b, sharp with { RayBlur = 100, StreakBlur = 100 });
        Assert.True(Diff(a, b) > 1000);
    }

    [Fact]
    public void LightBehindTheSubjectIsCovered()
    {
        using var mask = new SKBitmap(new SKImageInfo(240, 160, SKColorType.Alpha8, SKAlphaType.Premul));
        mask.Erase(SKColors.Transparent);
        using (var c = new SKCanvas(mask))
        using (var p = new SKPaint { Color = SKColors.White })
        {
            c.DrawRect(40, 20, 80, 80, p);
        }

        var flare = FlarePresets.Get("sun")! with { X = 0.33, Y = 0.37, BehindSubject = true, Dirt = 0 };
        using var open = Dark();
        using var covered = Dark();
        FlareRenderer.Apply(open, flare with { BehindSubject = false });
        FlareRenderer.Apply(covered, flare, default, mask);
        Assert.True(open.GetPixel(80, 60).Red > covered.GetPixel(80, 60).Red + 60);
        Assert.Equal(new SKColor(25, 28, 40), covered.GetPixel(80, 60));
    }

    [Fact]
    public void OwnAxisMovesTheReflections()
    {
        var flare = new LensFlare { PresetId = "t", Glow = 0, Ring = 0, Rays = 0, Streak = 0, Ghosts = 8, GhostIntensity = 100, CoreSize = 10 };
        using var centre = Dark();
        using var axis = Dark();
        FlareRenderer.Apply(centre, flare);
        FlareRenderer.Apply(axis, flare with { UseAxis = true, AxisX = 0.9, AxisY = 0.1 });
        Assert.True(Diff(centre, axis) > 2000);
    }

    [Fact]
    public void BrightestSpotIsFound()
    {
        using var b = Dark(100, 60);
        using (var c = new SKCanvas(b))
        using (var p = new SKPaint { Color = SKColors.White })
        {
            c.DrawCircle(80, 15, 4, p);
        }

        var (x, y) = FlareSpot.Brightest(b);
        Assert.InRange(x, 0.75, 0.85);
        Assert.InRange(y, 0.18, 0.32);
    }

    /// <summary>Stability: every preset at 12 MP, with all parts at their maximum, without exceptions and in reasonable time.</summary>
    [Fact]
    public void PresetsAtFullSize()
    {
        using var big = Dark(4000, 3000);
        foreach (var preset in FlarePresets.All)
        {
            using var copy = big.Copy();
            var sw = Stopwatch.StartNew();
            FlareRenderer.Apply(copy, preset.Values with { X = 0.4, Y = 0.35 });
            output.WriteLine($"{preset.Id}: {sw.ElapsedMilliseconds} ms");
            Assert.True(sw.ElapsedMilliseconds < 20000, preset.Id);
        }

        using var max = big.Copy();
        var all = new LensFlare
        {
            PresetId = "max", Size = 200, Rays = 100, RayCount = 64, Streak = 100, StreakStyle = StreakStyle.Lines, Ghosts = 16, GhostFringe = 100,
            GhostBlur = 100, Dirt = 100, DirtGrunge = 100, DirtDensity = 200, Rain = 100, RainSize = 300, RainBlur = 100
        };
        FlareRenderer.Apply(max, all);
    }

    [Fact]
    public void OldFlareJsonStillLoads()
    {
        const string json = """{"Name":"Old","Parts":"All","Flare":{"PresetId":"sun","X":0.2,"Y":0.3,"Intensity":70,"Ghosts":5,"Streak":20,"Rays":40,"Dirt":10}}""";
        var recipe = EditRecipe.FromJson(json)!;
        Assert.Equal("sun", recipe.Flare.PresetId);
        Assert.Equal(100, recipe.Flare.RayLength);
        Assert.Equal(RayStyle.Wedges, recipe.Flare.RayStyle);
    }

    /// <summary>Registration: icons "path,0" without quotes (quoted = placeholder icon); per-user copies removed by the setup.</summary>
    [Fact]
    public void SetupIconsUnquotedAndUserShadowsRemoved()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "build", "installer", "pictureit.iss")))
        {
            dir = dir.Parent;
        }

        var root = dir!.FullName;
        var iss = File.ReadAllText(Path.Combine(root, "build", "installer", "pictureit.iss"));
        Assert.DoesNotContain("'\"' + Exe + '\",0'", iss);
        Assert.Contains("RemoveUserShadows();", iss);
        Assert.Contains("'FriendlyTypeName'", iss);
        foreach (var file in new[] { "FileAssociations.cs", "ShellMenu.cs" })
        {
            var cs = File.ReadAllText(Path.Combine(root, "src", "PICTUREit.Platform.Windows", "Shell", file));
            Assert.DoesNotContain("\\\"{exePath}\\\",0", cs);
        }
    }

    [Fact]
    public void HslTurnsRedButLeavesGreyAndBlue()
    {
        var mix = HslMix.None with { Red = new HslBand(Hue: 100, Saturation: -50) };
        var (r, g, b) = mix.Apply(0.9f, 0.1f, 0.1f);
        Assert.True(g > 0.2f || r < 0.85f);
        Assert.Equal((0.5f, 0.5f, 0.5f), mix.Apply(0.5f, 0.5f, 0.5f));
        Assert.Equal((0.1f, 0.2f, 0.9f), mix.Apply(0.1f, 0.2f, 0.9f));
        Assert.True(HslMix.None.IsNeutral && !mix.IsNeutral);
    }

    [Fact]
    public void HslInRecipesAndRender()
    {
        var state = EditState.Initial with { Adjust = Adjustments.None with { Hsl = HslMix.None with { Blue = new HslBand(Saturation: -100) } } };
        Assert.True(state.Adjust.HasColor);
        var back = EditRecipe.FromJson(EditRecipe.From(state, RecipeParts.All).ToJson())!;
        Assert.Equal(-100, back.Adjust.Hsl.Blue.Saturation);
        using var src = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Bgra8888, SKAlphaType.Premul));
        src.Erase(new SKColor(30, 60, 230));
        using var result = EditRenderer.Render(src, state, 1, null);
        var px = result.GetPixel(4, 4);
        Assert.True(Math.Abs(px.Red - px.Blue) < 60, px.ToString());
    }

    [Fact]
    public void RecipePartsOnly()
    {
        var recipe = new EditRecipe { Name = "x", Adjust = Adjustments.None with { Warmth = 40 }, Fx = Effects.None with { Grain = 30 } };
        var colourOnly = (recipe with { Parts = recipe.Parts & RecipeParts.Adjust }).ApplyTo(EditState.Initial);
        Assert.Equal(40, colourOnly.Adjust.Warmth);
        Assert.Equal(0, colourOnly.Fx.Grain);
        var effectsOnly = (recipe with { Parts = recipe.Parts & RecipeParts.Effects }).ApplyTo(EditState.Initial);
        Assert.Equal(0, effectsOnly.Adjust.Warmth);
        Assert.Equal(30, effectsOnly.Fx.Grain);
    }
}
