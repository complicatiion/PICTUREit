using System.Xml.Linq;

namespace PICTUREit.Core.Files;

/// <summary>
/// The Windows library "Pictures": a set of folders (own Pictures folder, OneDrive, added folders). Read from the
/// library description (Pictures.library-ms); known folder GUIDs are resolved by a callback of the platform layer.
/// </summary>
public static class PicturesLibrary
{
    /// <summary>Virtual gallery path of the library (no real folder).</summary>
    public const string Token = "::library:pictures";

    public static bool IsToken(string? path) => string.Equals(path, Token, StringComparison.OrdinalIgnoreCase);

    /// <summary>Resolves "knownfolder:{GUID}" (set by the Windows platform layer).</summary>
    public static Func<Guid, string?>? KnownFolderResolver { get; set; }

    /// <summary>Overrides the library file (tests).</summary>
    public static string? LibraryFileOverride { get; set; }

    public static string LibraryFile => LibraryFileOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Libraries", "Pictures.library-ms");

    /// <summary>Existing folders of the library in their order; without a library the own Pictures folder.</summary>
    public static IReadOnlyList<string> Locations()
    {
        var result = new List<string>();
        try
        {
            if (File.Exists(LibraryFile))
            {
                result.AddRange(Parse(File.ReadAllText(LibraryFile), KnownFolderResolver));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Diagnostics.Log.Debug("PicturesLibrary", e);
        }

        if (result.Count == 0 && Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) is { Length: > 0 } own)
        {
            result.Add(own);
        }

        return result.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Folder paths of a library-ms document (url elements of the search connectors).</summary>
    public static IEnumerable<string> Parse(string xml, Func<Guid, string?>? resolve)
    {
        var doc = XDocument.Parse(xml);
        foreach (var url in doc.Descendants().Where(e => e.Name.LocalName == "url"))
        {
            var value = url.Value.Trim();
            if (value.StartsWith("knownfolder:", StringComparison.OrdinalIgnoreCase))
            {
                if (Guid.TryParse(value["knownfolder:".Length..], out var id) && resolve?.Invoke(id) is { Length: > 0 } known)
                {
                    yield return known;
                }
            }
            else if (value.Length > 0 && (Path.IsPathRooted(value) || IsWindowsRooted(value)))
            {
                yield return Environment.ExpandEnvironmentVariables(value);
            }
        }
    }

    /// <summary>"C:\…" or "\\server\share" (also checked off Windows, the file comes from Windows).</summary>
    private static bool IsWindowsRooted(string value) =>
        (value.Length >= 3 && char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] is '\\' or '/') || value.StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>The library folder that contains this path, or null.</summary>
    public static string? RootOf(string path, IReadOnlyList<string> locations) =>
        locations.FirstOrDefault(l => path.StartsWith(l.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase) &&
                                      (path.Length == l.TrimEnd(Path.DirectorySeparatorChar).Length ||
                                       path[l.TrimEnd(Path.DirectorySeparatorChar).Length] == Path.DirectorySeparatorChar));
}
