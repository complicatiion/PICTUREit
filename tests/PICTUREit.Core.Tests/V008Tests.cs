using PICTUREit.Core.Cli;
using PICTUREit.Core.Collage;
using PICTUREit.Core.Conversion;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Looks;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

/// <summary>0.0.8: placed looks, motion blurs, more focus areas, aberration colours, paint blur, recipes, batch, collage.</summary>
public class V008Tests
{
    private static SKBitmap Scene(int w = 240, int h = 160)
    {
        var bmp = BitmapOps.Create(w, h, opaque: true);
        using var c = new SKCanvas(bmp);
        using var shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(w, h), [SKColors.SteelBlue, SKColors.OrangeRed], SKShaderTileMode.Clamp);
        using var p = new SKPaint { Shader = shader };
        c.DrawRect(0, 0, w, h, p);
        using var white = new SKPaint { Color = SKColors.White };
        for (var x = 8; x < w; x += 16)
        {
            c.DrawRect(x, 0, 3, h, white);
        }

        return bmp;
    }

    private static int Diff(SKBitmap a, SKBitmap b, SKRectI r)
    {
        var n = 0;
        for (var y = r.Top; y < r.Bottom; y++)
        for (var x = r.Left; x < r.Right; x++)
        {
            var p = a.GetPixel(x, y);
            var q = b.GetPixel(x, y);
            if (Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue) > 12)
            {
                n++;
            }
        }

        return n;
    }

    [Fact]
    public void PresetsHaveKnownCategoriesAndPlacedLooksHaveGeometry()
    {
        foreach (var p in StyleLibrary.All)
        {
            Assert.Contains(p.Category, StyleLibrary.CategoryOrder);
            Assert.Equal(p.Style.IsPlaced, p.Style.Geometry is not null);
        }

        Assert.True(StyleLibrary.All.Count(p => p.Category == "TwoTone") >= 6);
        Assert.True(StyleLibrary.All.Count(p => p.Category == "Duotone") >= 5);
        Assert.True(StyleLibrary.All.Count(p => p.Category == "Jdm") >= 5);
        Assert.True(StyleLibrary.All.Count(p => p.Category == "Motion") >= 6);
        Assert.Equal(StyleLibrary.All.Count, StyleLibrary.All.Select(p => p.Id).Distinct().Count());
    }

    [Theory]
    [InlineData("zoomblur")]
    [InlineData("speedblur")]
    [InlineData("focusblur")]
    [InlineData("tunnel")]
    public void PlacedMotionKeepsTheFocusSharp(string id)
    {
        using var source = Scene();
        var style = StyleLibrary.Find(id)!.Style with { X = 0.5, Y = 0.5, Size = 0.3, Feather = 0.2, Angle = 0 };
        using var result = EditRenderer.Render(source, EditState.Initial with { Style = style }, 1, null);
        // The centre stays, the far parts change.
        Assert.True(Diff(source, result, new SKRectI(112, 74, 128, 86)) < 20, id);
        Assert.True(Diff(source, result, new SKRectI(0, 0, 40, 30)) > 100, id);
    }

    [Fact]
    public void LeakFollowsItsPosition()
    {
        using var source = Scene();
        var leak = StyleLibrary.Find("leakwarm")!.Style with { X = 0.15, Y = 0.2, Size = 0.4, Feather = 0.8 };
        using var left = EditRenderer.Render(source, EditState.Initial with { Style = leak }, 1, null);
        using var right = EditRenderer.Render(source, EditState.Initial with { Style = leak with { X = 0.85 } }, 1, null);
        Assert.True(Diff(source, left, new SKRectI(20, 20, 50, 45)) > Diff(source, left, new SKRectI(190, 20, 220, 45)));
        Assert.True(Diff(source, right, new SKRectI(190, 20, 220, 45)) > Diff(source, right, new SKRectI(20, 20, 50, 45)));
    }

    [Theory]
    [InlineData(StyleBlend.Screen)]
    [InlineData(StyleBlend.Multiply)]
    [InlineData(StyleBlend.Overlay)]
    [InlineData(StyleBlend.SoftLight)]
    [InlineData(StyleBlend.Color)]
    public void GradientBlendModes(StyleBlend blend)
    {
        Assert.InRange(StyleRenderer.BlendOne(0.5f, 0.5f, blend), 0f, 1f);
        Assert.Equal(blend == StyleBlend.Screen ? 1f : blend == StyleBlend.Multiply ? 0f : StyleRenderer.BlendOne(1f, 0f, blend), StyleRenderer.BlendOne(1f, 0f, blend), 3);
        using var source = Scene();
        var g = StyleLibrary.Find("gradsunset")!.Style with { Blend = blend, Strength = 80 };
        using var result = EditRenderer.Render(source, EditState.Initial with { Style = g }, 1, null);
        Assert.True(Diff(source, result, new SKRectI(0, 0, 240, 160)) > 1000);
    }

    [Theory]
    [InlineData(BlurMode.Zoom)]
    [InlineData(BlurMode.Motion)]
    public void NewBlurModesAreSharpInFocus(BlurMode mode)
    {
        using var source = Scene();
        var fx = new Effects { Blur = 70, BlurMode = mode, FocusX = 0.5, FocusY = 0.5, FocusSize = 0.25, FocusFeather = 0.2, FocusAngle = 0 };
        using var result = EditRenderer.Render(source, EditState.Initial with { Fx = fx }, 1, null);
        Assert.True(Diff(source, result, new SKRectI(112, 76, 128, 84)) < 10);
        Assert.True(Diff(source, result, new SKRectI(0, 0, 60, 20)) > 200);
    }

    [Fact]
    public void MoreFociAreAllSharp()
    {
        var fx = new Effects { Blur = 60, BlurMode = BlurMode.Iris, FocusX = 0.2, FocusY = 0.5, FocusSize = 0.2, FocusFeather = 0.3 };
        var two = fx with { MoreFoci = [new FocusSpot(0.8, 0.5, 0.2, 0.3, 0, 1)] };
        Assert.Equal(1, fx.BlurMask(192, 80, 240, 160), 3);
        Assert.Equal(0, two.BlurMask(192, 80, 240, 160), 3);
        Assert.Equal(0, two.BlurMask(48, 80, 240, 160), 3);
        Assert.Equal(1, two.BlurMask(120, 10, 240, 160), 3);

        // Spin: every area spins (max), so both centres are fully in the effect.
        var spin = two with { BlurMode = BlurMode.Spin };
        Assert.Equal(1, spin.BlurMask(48, 80, 240, 160), 3);
        Assert.Equal(1, spin.BlurMask(192, 80, 240, 160), 3);

        var swapped = two.WithFocus(two.MoreFoci[0]);
        Assert.Equal(0.8, swapped.FocusX, 6);
    }

    [Fact]
    public void AberrationColourPairsDiffer()
    {
        using var source = Scene();
        var results = Enum.GetValues<AberrationColors>().Select(c =>
            EditRenderer.Render(source, EditState.Initial with { Fx = new Effects { ChromaticAberration = 100, AberrationColors = c } }, 1, null)).ToList();
        try
        {
            for (var i = 1; i < results.Count; i++)
            {
                Assert.True(Diff(results[0], results[i], new SKRectI(0, 0, 240, 160)) > 50, Enum.GetValues<AberrationColors>()[i].ToString());
            }
        }
        finally
        {
            results.ForEach(r => r.Dispose());
        }
    }

    [Fact]
    public void PaintBlurOnlyWherePainted()
    {
        using var source = Scene();
        var paint = new BlurPaint { Strength = 80, Feather = 0, Items = [MaskItem.Stroke([0.05f, 0.2f, 0.45f, 0.2f], 0.15, 1)] };
        using var result = EditRenderer.Render(source, EditState.Initial with { Paint = paint }, 1, null);
        Assert.True(Diff(source, result, new SKRectI(20, 26, 100, 38)) > 300);
        Assert.Equal(0, Diff(source, result, new SKRectI(150, 100, 230, 150)));

        // Low flow blurs less than full flow.
        var soft = paint with { Items = [paint.Items[0] with { Flow = 0.2 }] };
        using var weak = EditRenderer.Render(source, EditState.Initial with { Paint = soft }, 1, null);
        Assert.True(Diff(source, weak, new SKRectI(20, 26, 100, 38)) < Diff(source, result, new SKRectI(20, 26, 100, 38)));
        Assert.False((EditState.Initial with { Paint = paint }).IsUnchanged);
    }

    [Fact]
    public void RecipeCopiesOnlyItsPartsAndRoundTrips()
    {
        var state = EditState.Initial with
        {
            Adjust = new Adjustments { Exposure = 20 },
            FilterId = "builtin:Vivid",
            Style = StyleLibrary.Find("leakwarm")!.Style,
            Fx = new Effects { Blur = 30, BlurMode = BlurMode.Iris, MoreFoci = [new FocusSpot(0.1, 0.2, 0.3, 0.4, 5, 1)] },
            Crop = new CropRect(0, 0, 10, 10),
            Redactions = [new Redaction(0.1, 0.1, 0.2, 0.2)]
        };
        var recipe = EditRecipe.From(state, RecipeParts.Adjust | RecipeParts.Style, "test");
        var applied = recipe.ApplyTo(EditState.Initial);
        Assert.Equal(20, applied.Adjust.Exposure);
        Assert.Null(applied.FilterId);
        Assert.Equal("leakwarm", applied.Style.PresetId);
        Assert.True(applied.Fx.IsNeutral);
        Assert.Null(applied.Crop);
        Assert.False(applied.HasRedactions);

        var full = EditRecipe.From(state, RecipeParts.All, "full");
        var back = EditRecipe.FromJson(full.ToJson())!;
        Assert.Equal(full.ToJson(), back.ToJson());
        Assert.Equal(0.1, back.Fx.MoreFoci[0].X, 6);
        Assert.Null(EditRecipe.FromJson("{ not json"));
    }

    [Fact]
    public void RecipeStoreSavesListsAndDeletes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pit-recipes-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new RecipeStore(folder);
            store.Save(new EditRecipe { Name = "Abend/Look", Adjust = new Adjustments { Warmth = 30 } });
            store.Save(new EditRecipe { Name = "Alpha" });
            var list = store.List();
            Assert.Equal(["Abend/Look", "Alpha"], list.Select(r => r.Name));
            Assert.Equal(30, list[0].Adjust.Warmth);
            store.Delete("Alpha");
            Assert.Single(store.List());
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    [Fact]
    public async Task BatchConverterRunsTheEditStep()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pit-batch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using (var bmp = Scene(64, 48))
            {
                File.WriteAllBytes(Path.Combine(folder, "a.png"), ImageEncoder.Encode(bmp, OutputFormat.Png));
            }

            var recipe = EditRecipe.From(EditState.Initial with { Adjust = new Adjustments { Exposure = 100 } }, RecipeParts.All);
            var state = recipe.ApplyTo(EditState.Initial);
            var calls = 0;
            var results = await BatchConverter.RunAsync([Path.Combine(folder, "a.png")], ConversionPreset.ToPng with { NamePattern = "{name}_edit" },
                edit: (b, t) =>
                {
                    Interlocked.Increment(ref calls);
                    return EditRenderer.TryRender(b, state, 1, null, true, t);
                });
            Assert.Equal(ConversionStatus.Done, results[0].Status);
            Assert.Equal(1, calls);
            using var original = SKBitmap.Decode(Path.Combine(folder, "a.png"));
            using var edited = SKBitmap.Decode(results[0].Target!);
            Assert.True(edited.GetPixel(30, 30).Red > original.GetPixel(30, 30).Red);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void CommandLineBatchCollageAndRecipe()
    {
        var batch = CommandLine.Parse(["--batch", "a.jpg", "b.jpg"]);
        Assert.Equal(CliAction.Batch, batch.Action);
        Assert.True(batch.IsBatch);
        var collage = CommandLine.Parse(["--collage", "a.jpg"]);
        Assert.Equal(CliAction.Collage, collage.Action);
        Assert.True(collage.CanMergeWith(CommandLine.Parse(["--collage", "b.jpg"])));
        Assert.False(collage.CanMergeWith(batch));
        var recipe = CommandLine.Parse(["--convert", "jpg", "--recipe", "Abend", "a.png"]);
        Assert.Equal("Abend", recipe.Recipe);
        Assert.Empty(recipe.Errors);
        // Fully qualified on every OS ("/tmp" is relative on Windows).
        var cwd = Path.GetTempPath();
        Assert.Contains("--recipe", CommandLine.Absolutize(["--recipe", "Abend", "a.png"], cwd));
        Assert.Equal("Abend", CommandLine.Absolutize(["--recipe", "Abend", "a.png"], cwd)[1]);
    }

    [Fact]
    public void TemplatesCoverOneToNineAndFillTheArea()
    {
        for (var n = 1; n <= 9; n++)
        {
            var list = CollageTemplates.For(n).ToList();
            Assert.True(list.Count >= (n == 1 ? 1 : 4), $"{n}: {list.Count}");
            foreach (var t in list.Where(t => t.Id != "center5"))
            {
                Assert.Equal(1.0, t.Cells.Sum(c => c.W * c.H), 3);
                Assert.All(t.Cells, c => Assert.True(c.X >= -1e-9 && c.Y >= -1e-9 && c.X + c.W <= 1 + 1e-9 && c.Y + c.H <= 1 + 1e-9, t.Id));
            }
        }

        Assert.Equal(CollageTemplates.All.Count, CollageTemplates.All.Select(t => t.Id).Distinct().Count());
        Assert.StartsWith("r", CollageTemplates.Default(4).Id);
    }

    [Fact]
    public void CollageCellsHaveSpacingAndMargin()
    {
        var doc = new CollageDocument { Width = 1000, Height = 1000, Spacing = 0.02, Margin = 0.05 }.WithTemplate(CollageTemplates.Find("r2")!);
        var a = CollageRenderer.CellRect(doc, doc.Cells[0], 1000, 1000);
        var b = CollageRenderer.CellRect(doc, doc.Cells[1], 1000, 1000);
        Assert.Equal(50, a.Left, 1);
        Assert.Equal(950, b.Right, 1);
        Assert.Equal(20, b.Left - a.Right, 1);
    }

    [Fact]
    public void CollageRendersPicturesTextAndBackgrounds()
    {
        using var picture = Scene();
        var doc = new CollageDocument { Width = 400, Height = 300, Background = CollageBackground.Gradient, Color1 = "#FF0000", Color2 = "#0000FF", Margin = 0.1 }
            .WithTemplate(CollageTemplates.Find("r2")!).Fill(["p"]) with { Texts = [new CollageText { Text = "Hi", Y = 0.5, X = 0.75, Color = "#00FF00", Shadow = false, Size = 0.2 }] };
        using var bmp = CollageRenderer.Render(doc, 400, 300, p => p == "p" ? picture : null, placeholders: true);
        Assert.Equal(400, bmp.Width);
        // The gradient runs from one colour to the other across the border.
        Assert.True(Math.Abs(bmp.GetPixel(2, 150).Red - bmp.GetPixel(397, 150).Red) > 100);
        Assert.NotEqual(bmp.GetPixel(100, 150), bmp.GetPixel(2, 150)); // the picture is drawn
        var greenish = 0;
        for (var y = 120; y < 180; y++)
        for (var x = 260; x < 340; x++)
        {
            var c = bmp.GetPixel(x, y);
            greenish += c.Green > 200 && c.Red < 80 ? 1 : 0;
        }

        Assert.True(greenish > 20); // the text
        using var photoBg = CollageRenderer.Render(doc with { Background = CollageBackground.BlurredPhoto, Texts = [] }, 400, 300, p => p == "p" ? picture : null);
        Assert.NotEqual(SKColors.White, photoBg.GetPixel(5, 5));
    }

    [Fact]
    public void CollageProjectRoundTripWithRelativePaths()
    {
        var folder = Path.Combine(Path.GetTempPath(), "pit-collage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "pics"));
        try
        {
            var pic = Path.Combine(folder, "pics", "a.jpg");
            File.WriteAllBytes(pic, [1]);
            var doc = new CollageDocument { Radius = 0.03 }.WithTemplate(CollageTemplates.Default(3)).Fill([pic]) with { Texts = [new CollageText { Text = "x" }] };
            var file = Path.Combine(folder, "c" + CollageDocument.Extension);
            doc.Save(file);
            Assert.Contains("pics", File.ReadAllText(file));
            Assert.DoesNotContain(folder.Replace("\\", "\\\\"), File.ReadAllText(file));
            var back = CollageDocument.Load(file)!;
            Assert.Equal(Path.GetFullPath(pic), back.Cells[0].Path);
            Assert.Equal(0.03, back.Radius, 6);
            Assert.Single(back.Texts);
            File.WriteAllText(file, "nonsense");
            Assert.Null(CollageDocument.Load(file));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void FreeformAndTemplateSwitchKeepPictures()
    {
        var doc = new CollageDocument().WithTemplate(CollageTemplates.Default(3)).Fill(["a", "b", "c"]);
        var free = doc.ToFreeform();
        Assert.True(free.Freeform);
        Assert.Equal(["a", "b", "c"], free.Cells.Select(c => c.Path));
        Assert.Contains(free.Cells, c => Math.Abs(c.Rotation) > 0);
        var back = free.WithTemplate(CollageTemplates.Default(2));
        Assert.False(back.Freeform);
        Assert.Equal(["a", "b"], back.Cells.Select(c => c.Path));
        var norm = (doc with { Spacing = 5, Cells = [new CollageCell { Zoom = 0.1, Turns = 7 }] }).Normalize();
        Assert.Equal(0.1, norm.Spacing);
        Assert.Equal(1, norm.Cells[0].Zoom);
        Assert.Equal(3, norm.Cells[0].Turns);
    }
}
