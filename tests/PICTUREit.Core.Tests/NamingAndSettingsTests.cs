using PICTUREit.Core.Files;
using PICTUREit.Core.Settings;
using PICTUREit.Core.Storage;
using Xunit;

namespace PICTUREit.Core.Tests;

public class NamingAndSettingsTests
{
    private static readonly DateTime Now = new(2026, 11, 9, 14, 30, 5);

    [Theory]
    [InlineData("_copy", SuffixProblem.None)]
    [InlineData("_edit_{date}", SuffixProblem.None)]
    [InlineData("-{DATE}_{time}", SuffixProblem.None)]
    [InlineData("", SuffixProblem.Empty)]
    [InlineData("   ", SuffixProblem.Empty)]
    [InlineData("a:b", SuffixProblem.InvalidCharacters)]
    [InlineData("_x.", SuffixProblem.TrailingDotOrSpace)]
    [InlineData("_{user}", SuffixProblem.UnknownPlaceholder)]
    public void ValidatesSuffix(string suffix, SuffixProblem expected) => Assert.Equal(expected, CopyNaming.Validate(suffix));

    [Fact]
    public void ExpandsPlaceholders()
    {
        Assert.Equal("photo_edit_2026-11-09_14-30-05.jpg", CopyNaming.Preview("_edit_{date}_{time}", Now));
    }

    [Fact]
    public void CopyPathSkipsExistingFiles()
    {
        var existing = new HashSet<string> { Path.Combine("dir", "photo_copy.jpg"), Path.Combine("dir", "photo_copy (2).jpg") };
        var path = CopyNaming.CopyPath(Path.Combine("dir", "photo.jpg"), "_copy", Now, exists: existing.Contains);
        Assert.Equal(Path.Combine("dir", "photo_copy (3).jpg"), path);
    }

    [Fact]
    public void CopyPathRejectsEmptySuffix() =>
        Assert.Throws<ArgumentException>(() => CopyNaming.CopyPath("photo.jpg", "", Now));

    [Fact]
    public void NaturalSortLikeExplorer()
    {
        var names = new List<string> { "img10.jpg", "img2.jpg", "IMG1.jpg", "img02.jpg", "a.jpg" };
        names.Sort(NaturalComparer.Instance);
        Assert.Equal(new[] { "a.jpg", "IMG1.jpg", "img2.jpg", "img02.jpg", "img10.jpg" }, names);
    }

    private sealed class FakePolicies(Dictionary<string, object> values) : IPolicySource
    {
        public IReadOnlyDictionary<string, object> Read() => values;
    }

    [Fact]
    public void LayersAndPolicies()
    {
        var root = TestImages.TempFolder();
        var paths = AppPaths.ForRoot(root);
        Directory.CreateDirectory(paths.MachineData);
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.MachineDefaultsFile, """{ "Theme": "System", "UseWindowsAccent": true, "JpegQuality": 80 }""");
        File.WriteAllText(paths.UserSettingsFile, """{ "Theme": "Light", "CacheLimitMB": 100 }""");
        var policies = new FakePolicies(new Dictionary<string, object> { ["CacheLimitMB"] = 50, ["ConfirmOverwrite"] = 0, ["Unknown"] = "x" });

        var store = new SettingsStore(paths, policies);
        var s = store.Load();
        Assert.Equal(ThemeModes.Light, s.Theme);         // user beats machine default
        Assert.True(s.UseWindowsAccent);                 // machine default
        Assert.Equal(80, s.JpegQuality);                 // machine default
        Assert.Equal(50, s.CacheLimitMB);                // policy beats user
        Assert.False(s.ConfirmOverwrite);                // policy DWORD 0
        Assert.True(s.IsLocked("CacheLimitMB"));
        Assert.False(s.IsLocked("Theme"));

        // Saving keeps the user's own value for a locked setting.
        s.Theme = ThemeModes.Dark;
        store.Save(s);
        var text = File.ReadAllText(paths.UserSettingsFile);
        Assert.Contains("\"CacheLimitMB\": 100", text);
        Assert.Contains("\"Theme\": \"Dark\"", text);
    }

    [Fact]
    public void BrokenFilesFallBackToDefaults()
    {
        var root = TestImages.TempFolder();
        var paths = AppPaths.ForRoot(root);
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile, "{ not json");
        var s = new SettingsStore(paths).Load();
        Assert.Equal(ThemeModes.Dark, s.Theme);
        Assert.Equal("_copy", s.CopySuffix);
    }

    [Fact]
    public void InvalidValuesAreSanitized()
    {
        var root = TestImages.TempFolder();
        var paths = AppPaths.ForRoot(root);
        Directory.CreateDirectory(paths.UserData);
        File.WriteAllText(paths.UserSettingsFile, """{ "CopySuffix": "", "JpegQuality": 500, "Theme": "purple" }""");
        var s = new SettingsStore(paths).Load();
        Assert.Equal("_copy", s.CopySuffix);
        Assert.Equal(100, s.JpegQuality);
        Assert.Equal(ThemeModes.Dark, s.Theme);
    }
}
