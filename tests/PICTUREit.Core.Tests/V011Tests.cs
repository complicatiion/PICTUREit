using PICTUREit.Core.Collage;
using PICTUREit.Core.Diagnostics;
using PICTUREit.Core.Settings;
using PICTUREit.Core.Storage;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

[CollectionDefinition("log", DisableParallelization = true)]
public sealed class LogCollection;

/// <summary>0.1.1: log off by default, crash report switch, hints off, collage up to 50 pictures, layers, transparency.</summary>
[Collection("log")]
public sealed class V011Tests
{
    [Fact]
    public void NewDefaults()
    {
        var s = new AppSettings();
        Assert.False(s.LogEnabled);
        Assert.False(s.LogVerbose);
        Assert.True(s.CrashReports);
        Assert.False(s.ShowHints);
        Assert.Equal(2, AppSettings.CurrentSchema);
    }

    /// <summary>The old default "hints on" moves once; a later "on" chosen by the user stays.</summary>
    [Fact]
    public void HintsMigrationRunsOnce()
    {
        var paths = AppPaths.ForRoot(TestImages.TempFolder());
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile, """{"SchemaVersion": 1, "ShowHints": true}""");
        Assert.False(new SettingsStore(paths).Load().ShowHints);
        File.WriteAllText(paths.UserSettingsFile, """{"SchemaVersion": 2, "ShowHints": true}""");
        Assert.True(new SettingsStore(paths).Load().ShowHints);
    }

    [Theory]
    [InlineData("MicaDark")]
    [InlineData("micalight")]
    public void MicaThemesAreKept(string theme)
    {
        var paths = AppPaths.ForRoot(TestImages.TempFolder());
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile, $$"""{"SchemaVersion": 2, "Theme": "{{theme}}"}""");
        Assert.StartsWith("Mica", new SettingsStore(paths).Load().Theme);
    }

    [Fact]
    public void LogWritesOnlyWhenSwitchedOnAndByLevel()
    {
        var folder = TestImages.TempFolder();
        var (enabled, verbose) = (Log.Enabled, Log.Verbose);
        try
        {
            Log.Initialize(folder, "test");
            Log.Enabled = false;
            Log.Error("off error");
            Assert.False(File.Exists(Log.CurrentFile));

            Log.Enabled = true;
            Log.Verbose = false;
            Log.Debug("normal debug");
            Log.Warn("normal warn");
            var text = File.ReadAllText(Log.CurrentFile!);
            Assert.Contains("normal warn", text);
            Assert.DoesNotContain("normal debug", text);

            Log.Verbose = true;
            Log.Debug("verbose debug", new InvalidOperationException("boom"));
            Assert.Contains("verbose debug: InvalidOperationException: boom", File.ReadAllText(Log.CurrentFile!));
            Assert.Equal(1, Log.DeleteAll(folder));
        }
        finally
        {
            (Log.Enabled, Log.Verbose) = (enabled, verbose);
        }
    }

    [Fact]
    public void CrashReportsSwitch()
    {
        var folder = TestImages.TempFolder();
        var before = CrashReport.Enabled;
        try
        {
            CrashReport.Enabled = false;
            var crash = new CrashReport(folder, 4242);
            crash.Begin("test");
            Assert.Null(crash.Write("test", new InvalidOperationException("x")));
            Assert.Empty(Directory.GetFiles(folder));

            CrashReport.Enabled = true;
            crash.Begin("test");
            Assert.True(File.Exists(crash.MarkerFile));
            Assert.NotNull(crash.Write("test", new InvalidOperationException("x")));
            crash.End();
            Assert.False(File.Exists(crash.MarkerFile));
        }
        finally
        {
            CrashReport.Enabled = before;
        }
    }

    [Fact]
    public void GridTemplatesForTenToFifty()
    {
        for (var n = 10; n <= CollageDocument.MaxPictures; n++)
        {
            var list = CollageTemplates.For(n).ToList();
            Assert.Equal(3, list.Count);
            foreach (var t in list)
            {
                Assert.Equal(n, t.Count);
                Assert.Equal(1.0, t.Cells.Sum(c => c.W * c.H), 3);
                Assert.All(t.Cells, c => Assert.True(c.X >= -1e-9 && c.Y >= -1e-9 && c.X + c.W <= 1 + 1e-9 && c.Y + c.H <= 1 + 1e-9, t.Id));
                Assert.Equal(t.Id, CollageTemplates.Find(t.Id)?.Id);
            }
        }

        Assert.Equal(50, CollageTemplates.Default(80).Count);
    }

    [Fact]
    public void FiftyPicturesSurviveNormalizeAndTemplate()
    {
        var paths = Enumerable.Range(0, 60).Select(i => $"C:\\p\\{i}.jpg").ToList();
        var doc = new CollageDocument().WithTemplate(CollageTemplates.Default(50)).Fill(paths).Normalize();
        Assert.Equal(50, doc.Cells.Length);
        Assert.Equal(50, doc.PictureCount);
    }

    [Fact]
    public void LayerOrder()
    {
        var doc = new CollageDocument().WithTemplate(CollageTemplates.Default(3)).Fill(["a", "b", "c"]).ToFreeform();
        Assert.Equal(["b", "c", "a"], doc.MoveCell(0, 2).Cells.Select(c => c.Path));
        Assert.Equal(["c", "a", "b"], doc.MoveCell(2, 0).Cells.Select(c => c.Path));
        Assert.Equal(["a", "b", "c"], doc.MoveCell(1, 1).Cells.Select(c => c.Path));
        Assert.Equal(["a", "b", "c"], doc.MoveCell(5, 0).Cells.Select(c => c.Path));
        var texts = doc with { Texts = [new CollageText { Text = "1" }, new CollageText { Text = "2" }] };
        Assert.Equal(["2", "1"], texts.MoveText(0, 1).Texts.Select(t => t.Text));
    }

    [Fact]
    public void TransparentBackgroundKeepsAlpha()
    {
        using var picture = new SKBitmap(10, 10);
        picture.Erase(SKColors.Red);
        var doc = new CollageDocument { Width = 200, Height = 200, Margin = 0.1, Background = CollageBackground.Transparent }
            .WithTemplate(CollageTemplates.Find("1")!).Fill(["x"]);
        using var bitmap = CollageRenderer.Render(doc, 200, 200, _ => picture);
        Assert.Equal(0, bitmap.GetPixel(2, 2).Alpha);
        Assert.Equal(255, bitmap.GetPixel(100, 100).Alpha);

        using var white = CollageRenderer.Render(doc with { Background = CollageBackground.Color }, 200, 200, _ => picture);
        Assert.Equal(255, white.GetPixel(2, 2).Alpha);
    }
}
