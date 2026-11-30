using PICTUREit.Core.Imaging;
using PICTUREit.Core.Settings;

namespace PICTUREit.Core.Files;

public sealed record ImageFileInfo(string Path, string Name, long Size, DateTime Modified)
{
    public string Extension => System.IO.Path.GetExtension(Path);
}

/// <summary>Lists the images of a folder in the chosen order.</summary>
public static class FolderScanner
{
    public static List<ImageFileInfo> Scan(string folder, string sortMode, bool descending, CancellationToken token = default)
    {
        var list = new List<ImageFileInfo>();
        IEnumerable<FileInfo> files;
        try
        {
            files = new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
                RecurseSubdirectories = false
            });
        }
        catch (Exception) when (token.IsCancellationRequested is false)
        {
            return list;
        }

        try
        {
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                if (SupportedFormats.IsImage(file.Name))
                {
                    list.Add(new ImageFileInfo(file.FullName, file.Name, file.Length, file.LastWriteTime));
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        Sort(list, sortMode, descending);
        return list;
    }

    /// <summary>Visible subfolders (natural order) for the gallery.</summary>
    public static List<string> Subfolders(string folder)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateDirectories("*", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
                })
                .Select(d => d.FullName)
                .OrderBy(d => Path.GetFileName(d) ?? "", NaturalComparer.Instance)
                .ToList();
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("FolderScanner:68", caught);
            return [];
        }
    }

    public static void Sort(List<ImageFileInfo> list, string sortMode, bool descending)
    {
        Comparison<ImageFileInfo> byName = (a, b) => NaturalComparer.Instance.Compare(a.Name, b.Name);
        Comparison<ImageFileInfo> comparison = sortMode switch
        {
            SortModes.Date => (a, b) => a.Modified != b.Modified ? a.Modified.CompareTo(b.Modified) : byName(a, b),
            SortModes.Size => (a, b) => a.Size != b.Size ? a.Size.CompareTo(b.Size) : byName(a, b),
            SortModes.Type => (a, b) =>
            {
                var c = string.Compare(a.Extension, b.Extension, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : byName(a, b);
            },
            _ => byName
        };
        list.Sort(descending ? (a, b) => comparison(b, a) : comparison);
    }
}
