using SkiaSharp;
namespace PICTUREit.Core.Conversion;

/// <summary>
/// Converts many files in parallel: half the cores, but only one image at a time above 50 megapixels (memory).
/// Never throws for single files; cancellation ends the run and marks the rest as canceled.
/// </summary>
public static class BatchConverter
{
    public const long LargeFileBytes = 60L * 1024 * 1024;

    public static async Task<IReadOnlyList<ConversionResult>> RunAsync(IReadOnlyList<string> files, ConversionPreset preset,
        IProgress<ConversionResult>? progress = null, CancellationToken token = default, int? parallelism = null,
        Func<SKBitmap, CancellationToken, SKBitmap?>? edit = null)
    {
        var results = new ConversionResult?[files.Count];
        var degree = Math.Max(1, parallelism ?? Math.Max(1, Environment.ProcessorCount / 2));
        using var large = new SemaphoreSlim(1, 1);

        // Two sources can produce the same target name ("a.webp" and "a.png" → "a.jpg"): target names are reserved here.
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Exists(string path)
        {
            lock (reserved)
            {
                if (File.Exists(path) || Directory.Exists(path) || reserved.Contains(path))
                {
                    return true;
                }

                reserved.Add(path);
                return false;
            }
        }

        var options = new ParallelOptions { MaxDegreeOfParallelism = degree };
        try
        {
            await Parallel.ForAsync(0, files.Count, options, async (i, _) =>
            {
                if (token.IsCancellationRequested)
                {
                    results[i] = new ConversionResult(files[i], ConversionStatus.Canceled);
                    progress?.Report(results[i]!);
                    return;
                }

                var big = IsLarge(files[i]);
                if (big)
                {
                    await large.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                }

                try
                {
                    results[i] = Converter.Convert(files[i], preset, token, Exists, edit: edit);
                }
                finally
                {
                    if (big)
                    {
                        large.Release();
                    }
                }

                progress?.Report(results[i]!);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Not used (the loop gets no token); kept for safety.
        }

        return results.Select((r, i) => r ?? new ConversionResult(files[i], ConversionStatus.Canceled)).ToArray();
    }

    private static bool IsLarge(string path)
    {
        try
        {
            return new FileInfo(path).Length > LargeFileBytes;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("BatchConverter:83", caught);
            return false;
        }
    }
}
