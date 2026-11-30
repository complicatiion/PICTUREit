using Microsoft.Win32;

namespace PICTUREit.Platform.Windows.Shell;

/// <summary>Texts of the context menu entries (the language of whoever writes them: setup or settings).</summary>
public sealed record ShellMenuTexts(
    string Root, string Open, string Edit, string ToJpg, string ToPng, string ToWebp,
    string CompressWeb, string CompressMail, string CompressOriginal, string ConvertDialog, string Batch = "Batch editing …",
    string Collage = "Make a collage …", string Slideshow = "Slideshow with PICTUREit");

/// <summary>
/// "PICTUREit ▸" in the classic Explorer context menu (Windows 11: "Show more options") – static registry verbs only:
/// no shell extension DLL, no certificate, nothing locked during updates.
/// <list type="bullet">
/// <item>Per extension: <c>Software\Classes\SystemFileAssociations\.ext\shell\PICTUREit</c> with
/// <c>ExtendedSubCommandsKey</c> – independent of the default app, nothing is taken over.</item>
/// <item>The entries exist once per variant under <c>Software\Classes\PICTUREit.Menu[.jpg|.png|.webp]</c>; the variants
/// leave out "Convert to" the format the file already has.</item>
/// <item><c>MultiSelectModel=Player</c>: shown for any number of selected files (one process per file; the running instance
/// merges them, see RequestHub).</item>
/// </list>
/// The setup (pictureit.iss) writes exactly the same keys – keep both in sync.
/// </summary>
public static class ShellMenu
{
    public const string VerbName = "PICTUREit";
    public const string MenuKey = "PICTUREit.Menu";

    /// <summary>Folder and folder background verb: slideshow of the folder's pictures.</summary>
    public const string SlideshowVerb = "PICTUREit.Slideshow";

    private static readonly string[] FolderKeys = [$@"Directory\shell\{SlideshowVerb}", $@"Directory\Background\shell\{SlideshowVerb}"];

    private sealed record Entry(string Name, Func<ShellMenuTexts, string> Text, string Arguments, int Group, string? Skip = null);

    private static readonly Entry[] Entries =
    [
        new("01open", t => t.Open, "\"%1\"", 0),
        new("02edit", t => t.Edit, "--edit \"%1\"", 0),
        new("10jpg", t => t.ToJpg, "--convert jpg \"%1\"", 1, ".jpg"),
        new("11png", t => t.ToPng, "--convert png \"%1\"", 1, ".png"),
        new("12webp", t => t.ToWebp, "--convert webp \"%1\"", 1, ".webp"),
        new("20web", t => t.CompressWeb, "--compress web \"%1\"", 2),
        new("21mail", t => t.CompressMail, "--compress mail \"%1\"", 2),
        new("22original", t => t.CompressOriginal, "--compress original \"%1\"", 2),
        new("30dialog", t => t.ConvertDialog, "--convert-dialog \"%1\"", 3),
        new("31batch", t => t.Batch, "--batch \"%1\"", 3),
        new("40collage", t => t.Collage, "--collage \"%1\"", 4)
    ];

    /// <summary>Menu variant for an extension: JPEG files get the menu without "Convert to JPG" and so on.</summary>
    public static string VariantFor(string extension) => extension.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" => MenuKey + ".jpg",
        ".png" => MenuKey + ".png",
        ".webp" => MenuKey + ".webp",
        _ => MenuKey
    };

    /// <summary>All variants with their entries (name, arguments, separator) – also used by the tests.</summary>
    public static IEnumerable<(string Key, IReadOnlyList<string> Entries)> Layout() =>
        new[] { (MenuKey, (string?)null), (MenuKey + ".jpg", ".jpg"), (MenuKey + ".png", ".png"), (MenuKey + ".webp", ".webp") }
            .Select(v => (v.Item1, (IReadOnlyList<string>)Entries.Where(e => e.Skip is null || e.Skip != v.Item2).Select(e => e.Name).ToList()));

    /// <summary>Writes (enabled) or removes the menu for the current user (HKCU). Extensions not in the list lose the entry.</summary>
    public static bool ApplyForUser(string exePath, bool enabled, IReadOnlyCollection<string> extensions, IEnumerable<string> allKnown, ShellMenuTexts texts)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
            using (classes)
            {
                foreach (var ext in allKnown)
                {
                    var path = $@"SystemFileAssociations\{ext}\shell\{VerbName}";
                    if (enabled && extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                    {
                        using var verb = classes.CreateSubKey(path);
                        verb.SetValue("MUIVerb", texts.Root);
                        verb.SetValue("Icon", FileAssociations.IconRef(exePath));
                        verb.SetValue("ExtendedSubCommandsKey", VariantFor(ext));
                        verb.SetValue("MultiSelectModel", "Player");
                    }
                    else
                    {
                        classes.DeleteSubKeyTree(path, false);
                    }
                }

                foreach (var folderKey in FolderKeys)
                {
                    classes.DeleteSubKeyTree(folderKey, false);
                    if (enabled)
                    {
                        using var verb = classes.CreateSubKey(folderKey);
                        verb.SetValue("MUIVerb", texts.Slideshow);
                        verb.SetValue("Icon", FileAssociations.IconRef(exePath));
                        using var command = verb.CreateSubKey("command");
                        command.SetValue("", $"\"{exePath}\" --slideshow \"{(folderKey.Contains("Background") ? "%V" : "%1")}\"");
                    }
                }

                foreach (var (key, names) in Layout())
                {
                    classes.DeleteSubKeyTree(key, false);
                    if (!enabled)
                    {
                        continue;
                    }

                    var group = 0;
                    foreach (var entry in Entries.Where(e => names.Contains(e.Name)))
                    {
                        var separator = entry.Group != group;
                        group = entry.Group;
                        using var verb = classes.CreateSubKey($@"{key}\shell\{entry.Name}");
                        verb.SetValue("MUIVerb", entry.Text(texts));
                        verb.SetValue("MultiSelectModel", "Player");
                        if (separator)
                        {
                            verb.SetValue("CommandFlags", 0x20, RegistryValueKind.DWord); // ECF_SEPARATORBEFORE
                        }

                        if (entry.Name == "01open")
                        {
                            verb.SetValue("Icon", FileAssociations.IconRef(exePath));
                        }

                        using var command = verb.CreateSubKey("command");
                        command.SetValue("", $"\"{exePath}\" {entry.Arguments}");
                    }
                }
            }

            FileAssociations.NotifyChanged();
            return true;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("ShellMenu:125", caught);
            return false;
        }
    }

    /// <summary>
    /// Removes the user's menu (HKCU) when its "Open" command points to a missing exe or to another one than expected
    /// (e.g. written by a copy in a build folder). The machine menu of the setup then shows again.
    /// </summary>
    public static bool RemoveUserIfStale(string? expectedExe)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true);
        if (classes is null)
        {
            return false;
        }

        string? userExe;
        using (var open = classes.OpenSubKey($@"{MenuKey}\shell\01open\command"))
        {
            userExe = FileAssociations.ExeOf(open?.GetValue("") as string);
        }

        if (userExe is null || (File.Exists(userExe) && (expectedExe is null || string.Equals(userExe, expectedExe, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        foreach (var (key, _) in Layout())
        {
            classes.DeleteSubKeyTree(key, false);
        }

        foreach (var folderKey in FolderKeys)
        {
            classes.DeleteSubKeyTree(folderKey, false);
        }

        using (var sfa = classes.OpenSubKey("SystemFileAssociations"))
        {
            foreach (var ext in sfa?.GetSubKeyNames() ?? [])
            {
                classes.DeleteSubKeyTree($@"SystemFileAssociations\{ext}\shell\{VerbName}", false);
            }
        }

        return true;
    }

    /// <summary>True when the menu is registered for the current user or the machine (setup).</summary>
    public static (bool User, bool Machine) State()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, false);
        }

        static bool Has(RegistryKey hive)
        {
            try
            {
                using var key = hive.OpenSubKey($@"Software\Classes\{MenuKey}\shell");
                return key is not null;
            }
            catch (Exception caught)
            {
                PICTUREit.Core.Diagnostics.Log.Debug("ShellMenu:146", caught);
                return false;
            }
        }

        return (Has(Registry.CurrentUser), Has(Registry.LocalMachine));
    }
}
