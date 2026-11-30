using PICTUREit.Core.Editing;
using PICTUREit.Core.Files;
using PICTUREit.Core.Settings;
using PICTUREit.Core.Updates;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

/// <summary>0.1.3: transparency off, interface elements, default picture folder and library, lens focus, flares, recipes.</summary>
public sealed class V013Tests
{
    [Fact]
    public void NewDefaults()
    {
        var s = new AppSettings();
        Assert.False(s.TransparencyEffects);
        Assert.Equal(GalleryFolders.Current, s.GalleryFolder);
        Assert.False(s.UpdateCheck);
        Assert.Equal("", s.UpdateConsent);
        foreach (var name in AppSettings.UiElements)
        {
            Assert.True((bool)typeof(AppSettings).GetProperty(name)!.GetValue(s)!, name);
        }
    }

    [Fact]
    public void LibraryParsesKnownFoldersAndPaths()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <libraryDescription xmlns="http://schemas.microsoft.com/windows/2009/library">
              <searchConnectorDescriptionList>
                <searchConnectorDescription><simpleLocation><url>knownfolder:{33E28130-4E1E-4676-835A-98395C3BC3BB}</url></simpleLocation></searchConnectorDescription>
                <searchConnectorDescription><simpleLocation><url>D:\Fotos</url></simpleLocation></searchConnectorDescription>
                <searchConnectorDescription><simpleLocation><url>knownfolder:{00000000-0000-0000-0000-000000000001}</url></simpleLocation></searchConnectorDescription>
              </searchConnectorDescriptionList>
            </libraryDescription>
            """;
        var pictures = Guid.Parse("33E28130-4E1E-4676-835A-98395C3BC3BB");
        var list = PicturesLibrary.Parse(xml.Trim(), id => id == pictures ? @"C:\Users\a\Pictures" : null).ToList();
        Assert.Equal([@"C:\Users\a\Pictures", @"D:\Fotos"], list);
        Assert.True(PicturesLibrary.IsToken(PicturesLibrary.Token));
    }

    [Fact]
    public void LibraryLocationsExistingFoldersOnly()
    {
        var root = TestImages.TempFolder();
        var a = Directory.CreateDirectory(Path.Combine(root, "A")).FullName;
        var file = Path.Combine(root, "Pictures.library-ms");
        File.WriteAllText(file, $"<l><url>{a}</url><url>{Path.Combine(root, "missing")}</url></l>");
        PicturesLibrary.LibraryFileOverride = file;
        try
        {
            Assert.Equal([a], PicturesLibrary.Locations());
            Assert.Equal(a, PicturesLibrary.RootOf(Path.Combine(a, "sub"), [a]));
            Assert.Null(PicturesLibrary.RootOf(a + "x", [a]));
        }
        finally
        {
            PicturesLibrary.LibraryFileOverride = null;
        }
    }

    [Fact]
    public void LensMaskInnerFreeOuterFull()
    {
        var fx = Effects.None with { LensFocus = new FocusSpot(0.5, 0.5, 0.5, 0.5, 0, 1) };
        Assert.Equal(0, fx.LensMask(50, 50, 100, 100));
        Assert.Equal(1, fx.LensMask(99, 99, 100, 100));
        var mid = fx.LensMask(70, 50, 100, 100);
        Assert.InRange(mid, 0.01f, 0.99f);
    }

    [Fact]
    public void AberrationKeepsCentreWithLensFocus()
    {
        using var source = TestImages.Gradient(120, 80);
        var state = EditState.Initial with
        {
            Fx = Effects.None with { ChromaticAberration = 100, CenterOnFocus = true, LensFocus = new FocusSpot(0.5, 0.5, 1.0, 0.2, 0, 1) }
        };
        using var result = EditRenderer.Render(source, state, 1, null);
        Assert.Equal(source.GetPixel(60, 40), result.GetPixel(60, 40));
        Assert.NotEqual(source.GetPixel(2, 2), result.GetPixel(2, 2));
    }

    [Fact]
    public void FlareBrightensAroundTheSource()
    {
        using var source = new SKBitmap(new SKImageInfo(200, 120, SKColorType.Bgra8888, SKAlphaType.Premul));
        source.Erase(new SKColor(20, 20, 30));
        foreach (var preset in FlarePresets.All)
        {
            var state = EditState.Initial with { Flare = preset.Values with { X = 0.3, Y = 0.3 } };
            Assert.False(state.IsUnchanged);
            using var result = EditRenderer.Render(source, state, 1, null);
            var lit = result.GetPixel(60, 36);
            Assert.True(lit.Red + lit.Green + lit.Blue > 300, preset.Id);
        }

        Assert.True(LensFlare.None.IsNeutral);
    }

    [Fact]
    public void FlareTravelsWithRecipes()
    {
        var state = EditState.Initial with { Flare = FlarePresets.Get("sun")! };
        var recipe = EditRecipe.From(state, RecipeParts.All, "Sun");
        var back = EditRecipe.FromJson(recipe.ToJson())!;
        Assert.Equal("sun", back.ApplyTo(EditState.Initial).FlareLayers[0].PresetId); // 0.1.5: flares are layers
    }

    [Fact]
    public void RecipeRenameImportExport()
    {
        var store = new RecipeStore(TestImages.TempFolder());
        var recipe = new EditRecipe { Name = "Warm", Adjust = Adjustments.None with { Warmth = 30 } };
        store.Save(recipe);
        store.Save(recipe with { Name = "Cold" });
        Assert.False(store.Rename(recipe, "Cold"));
        Assert.True(store.Rename(recipe, "Warm 2"));
        Assert.Equal(["Cold", "Warm 2"], store.List().Select(r => r.Name));

        var file = Path.Combine(TestImages.TempFolder(), "shared.pirecipe");
        RecipeStore.Export(store.List()[1], file);
        var imported = store.Import(file)!;
        Assert.Equal("Warm 2 (2)", imported.Name);
        Assert.Equal(30, imported.Adjust.Warmth);
    }

    [Theory]
    [InlineData("v0.1.3", "0.1.3.0")]
    [InlineData("0.1.10-beta", "0.1.10.0")]
    public void UpdateVersionParse(string tag, string expected) => Assert.Equal(Version.Parse(expected), UpdateCheck.Parse(tag));

    [Fact]
    public void SetupHasTransparencyInterfacePageAndEnglishFirst()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "build", "installer", "pictureit.iss")))
        {
            dir = dir.Parent;
        }

        var text = File.ReadAllText(Path.Combine(dir!.FullName, "build", "installer", "pictureit.iss"));
        Assert.Matches(@"Name: ""transparency"";[^\r\n]*Flags: unchecked", text);
        Assert.Contains("\"TransparencyEffects\": ", text);
        Assert.Contains("UsePreviousLanguage=no", text);
        Assert.Contains("LanguageDetectionMethod=none", text);
        Assert.True(text.IndexOf("Name: \"en\"", StringComparison.Ordinal) < text.IndexOf("Name: \"de\"", StringComparison.Ordinal));
        Assert.Contains("{param:HIDEUI|}", text);
        foreach (var key in AppSettings.UiElements)
        {
            Assert.Contains($"'{key}'", text);
        }
    }
}
