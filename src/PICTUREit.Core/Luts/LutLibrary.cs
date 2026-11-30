using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Files;
using PICTUREit.Core.Storage;

namespace PICTUREit.Core.Luts;

public enum LutSource
{
    Builtin,

    /// <summary>%ProgramData%\PICTUREit\LUTs – provided by an administrator, read-only in the app.</summary>
    Shared,

    /// <summary>%AppData%\PICTUREit\LUTs – imported by the user.</summary>
    User
}

public sealed class LutEntry
{
    public required string Id { get; init; }

    /// <summary>File name / title, or the localization key of a built-in filter.</summary>
    public required string Name { get; init; }

    public required LutSource Source { get; init; }

    public string? FilePath { get; init; }

    /// <summary>Looks list group: Natural, Film, Cinema, Mono, Mood, Creative – own and shared LUTs: "Own".</summary>
    public string Category { get; init; } = "Own";

    internal Func<Lut3D>? Loader { get; init; }

    private Lut3D? _lut;

    /// <summary>Loads the table (cached).</summary>
    public Lut3D Load() => _lut ??= Loader!();

    public bool CanDelete => Source == LutSource.User;
}

public sealed record LibraryImportResult(int Imported, int Renamed, int Failed);

/// <summary>
/// Built-in filters, shared LUTs of the machine and the user's own LUTs. Imported LUTs (.cube, Hald, Unity/Unreal strips) are stored
/// as .cube; a whole library can be exported to and imported from a .pilut package (ZIP with manifest.json).
/// </summary>
public sealed class LutLibrary
{
    public const string PackageExtension = ".pilut";
    public const string PackageFormat = "pictureit-lut-library";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly AppPaths _paths;

    public LutLibrary(AppPaths paths)
    {
        _paths = paths;
    }

    public List<LutEntry> List()
    {
        // Built-in looks grouped by category (stable inside a group).
        var list = BuiltinLuts.All
            .Select((p, i) => (p, i))
            .OrderBy(t => BuiltinLuts.CategoryOrder.ToList().IndexOf(BuiltinLuts.CategoryOf(t.p.Key)))
            .ThenBy(t => t.i)
            .Select(t => new LutEntry
            {
                Id = "builtin:" + t.p.Key,
                Name = t.p.Key,
                Source = LutSource.Builtin,
                Category = BuiltinLuts.CategoryOf(t.p.Key),
                Loader = () => BuiltinLuts.Build(t.p)
            }).ToList();
        list.AddRange(FromFolder(_paths.MachineLuts, LutSource.Shared));
        list.AddRange(FromFolder(_paths.UserLuts, LutSource.User));
        return list;
    }

    public LutEntry? Find(string? id) => id is null ? null : List().FirstOrDefault(e => e.Id == id);

    private static IEnumerable<LutEntry> FromFolder(string folder, LutSource source)
    {
        if (!Directory.Exists(folder))
        {
            yield break;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(folder);
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("LutLibrary:104", caught);
            yield break;
        }

        foreach (var file in files.Where(f => LutFormats.ImportExtensions.Contains(Path.GetExtension(f)))
                     .OrderBy(f => Path.GetFileName(f), NaturalComparer.Instance))
        {
            var path = file;
            yield return new LutEntry
            {
                Id = (source == LutSource.User ? "user:" : "shared:") + Path.GetFileName(path),
                Name = Path.GetFileNameWithoutExtension(path),
                Source = source,
                FilePath = path,
                Loader = () => LutFormats.Load(path)
            };
        }
    }

    /// <summary>Imports a LUT file into the user library (converted to .cube). Returns the new entry.</summary>
    public LutEntry Import(string path, string? name = null)
    {
        var lut = LutFormats.Load(path);
        name ??= lut.Title ?? Path.GetFileNameWithoutExtension(path);
        return Add(lut, name);
    }

    /// <summary>Stores a LUT (e.g. the current adjustments) in the user library.</summary>
    public LutEntry Add(Lut3D lut, string name)
    {
        Directory.CreateDirectory(_paths.UserLuts);
        var safe = CopyNaming.SafeFileName(name, "LUT");
        var target = CopyNaming.Unique(_paths.UserLuts, safe, ".cube");
        File.WriteAllText(target, LutFormats.WriteCube(lut, Path.GetFileNameWithoutExtension(target)));
        return new LutEntry
        {
            Id = "user:" + Path.GetFileName(target),
            Name = Path.GetFileNameWithoutExtension(target),
            Source = LutSource.User,
            FilePath = target,
            Loader = () => LutFormats.Load(target)
        };
    }

    public void Delete(LutEntry entry)
    {
        if (entry.Source != LutSource.User || entry.FilePath is null)
        {
            throw new InvalidOperationException("Only own LUTs can be deleted.");
        }

        File.Delete(entry.FilePath);
    }

    public void Rename(LutEntry entry, string newName)
    {
        if (entry.Source != LutSource.User || entry.FilePath is null)
        {
            throw new InvalidOperationException("Only own LUTs can be renamed.");
        }

        var target = CopyNaming.Unique(_paths.UserLuts, CopyNaming.SafeFileName(newName, "LUT"), Path.GetExtension(entry.FilePath));
        File.Move(entry.FilePath, target);
    }

    // ------------------------------------------------------------------------------------------------ packages

    private sealed class Manifest
    {
        public string Format { get; set; } = PackageFormat;
        public int Version { get; set; } = 1;
        public string Generator { get; set; } = "PICTUREit";
        public DateTime Created { get; set; } = DateTime.UtcNow;
        public List<ManifestItem> Luts { get; set; } = [];
    }

    private sealed class ManifestItem
    {
        public string Name { get; set; } = "";
        public string File { get; set; } = "";
        public int Size { get; set; }
        public string Source { get; set; } = "";
        public string? License { get; set; }
    }

    /// <summary>Writes the entries (built-in ones as computed .cube) into a .pilut package.</summary>
    public void Export(IEnumerable<LutEntry> entries, string packagePath, Func<LutEntry, string>? displayName = null)
    {
        displayName ??= e => e.Name;
        var manifest = new Manifest();
        var temp = packagePath + ".tmp";
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                var name = displayName(entry);
                var fileBase = CopyNaming.SafeFileName(name, "LUT");
                var file = "luts/" + fileBase + ".cube";
                for (var i = 2; !used.Add(file); i++)
                {
                    file = $"luts/{fileBase} ({i}).cube";
                }

                var lut = entry.Load();
                var zipEntry = zip.CreateEntry(file, CompressionLevel.Optimal);
                using (var writer = new StreamWriter(zipEntry.Open()))
                {
                    writer.Write(LutFormats.WriteCube(lut, name));
                }

                manifest.Luts.Add(new ManifestItem
                {
                    Name = name,
                    File = file,
                    Size = lut.Size,
                    Source = entry.Source.ToString(),
                    License = entry.Source == LutSource.Builtin ? "MIT (PICTUREit built-in filter)" : null
                });
            }

            var manifestEntry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
            using var stream = manifestEntry.Open();
            JsonSerializer.Serialize(stream, manifest, Json);
        }

        File.Move(temp, packagePath, overwrite: true);
    }

    /// <summary>Imports a .pilut package; names that already exist get a number ("Name (2)").</summary>
    public LibraryImportResult ImportPackage(string packagePath)
    {
        Directory.CreateDirectory(_paths.UserLuts);
        int imported = 0, renamed = 0, failed = 0;
        using var zip = ZipFile.OpenRead(packagePath);
        var manifestEntry = zip.GetEntry("manifest.json") ?? throw new LutFormatException("no-manifest");
        Manifest manifest;
        using (var stream = manifestEntry.Open())
        {
            manifest = JsonSerializer.Deserialize<Manifest>(stream, Json) ?? throw new LutFormatException("no-manifest");
        }

        if (!string.Equals(manifest.Format, PackageFormat, StringComparison.Ordinal))
        {
            throw new LutFormatException("not-a-library");
        }

        foreach (var item in manifest.Luts)
        {
            try
            {
                var entry = zip.GetEntry(item.File.Replace('\\', '/'));
                if (entry is null || entry.Length > 64 * 1024 * 1024)
                {
                    failed++;
                    continue;
                }

                string text;
                using (var reader = new StreamReader(entry.Open()))
                {
                    text = reader.ReadToEnd();
                }

                var lut = LutFormats.ParseCube(text, item.Name);
                var safe = CopyNaming.SafeFileName(string.IsNullOrWhiteSpace(item.Name) ? Path.GetFileNameWithoutExtension(item.File) : item.Name, "LUT");
                var target = CopyNaming.Unique(_paths.UserLuts, safe, ".cube");
                if (!string.Equals(Path.GetFileNameWithoutExtension(target), safe, StringComparison.OrdinalIgnoreCase))
                {
                    renamed++;
                }

                File.WriteAllText(target, LutFormats.WriteCube(lut, Path.GetFileNameWithoutExtension(target)));
                imported++;
            }
            catch (Exception caught)
            {
                PICTUREit.Core.Diagnostics.Log.Debug("LutLibrary:280", caught);
                failed++;
            }
        }

        return new LibraryImportResult(imported, renamed, failed);
    }
}
