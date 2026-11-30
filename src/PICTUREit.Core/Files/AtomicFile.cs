namespace PICTUREit.Core.Files;

/// <summary>
/// Writes a file without ever leaving a half-written original: the data goes to a temporary file in the same folder,
/// which then replaces the target in one step. A crash or a full disk keeps the old file.
/// </summary>
public static class AtomicFile
{
    public static void Write(string target, ReadOnlySpan<byte> data, bool keepModificationDate = false)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(target)) ?? ".";
        var temp = Path.Combine(folder, $".~pictureit-{Guid.NewGuid():N}.tmp");
        DateTime? previousWrite = null;
        if (keepModificationDate && File.Exists(target))
        {
            previousWrite = File.GetLastWriteTimeUtc(target);
        }

        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(target))
            {
                // Keeps the identity of the original (ACLs, creation time, attributes where possible).
                File.Replace(temp, target, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temp, target);
            }

            if (previousWrite is { } time)
            {
                File.SetLastWriteTimeUtc(target, time);
            }
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
