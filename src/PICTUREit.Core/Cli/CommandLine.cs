using PICTUREit.Core.Conversion;
using PICTUREit.Core.Imaging;

namespace PICTUREit.Core.Cli;

public enum CliAction
{
    /// <summary>No file: bring the window to the front.</summary>
    Activate,
    Open,
    Edit,
    Convert,
    Compress,
    ConvertDialog,

    /// <summary>Convert dialog with the batch editing part open (recipe, copied settings).</summary>
    Batch,

    /// <summary>Collage maker with these pictures.</summary>
    Collage,

    /// <summary>Slideshow of these pictures or folders.</summary>
    Slideshow
}

/// <summary>
/// Parsed command line (Explorer context menu, scripts):
/// <code>
/// PICTUREit.exe "file"                                   open
/// PICTUREit.exe --edit "file"                            open in the editor
/// PICTUREit.exe --convert jpg|png|webp [options] files   convert, no main window
/// PICTUREit.exe --compress web|mail|original [options] files
/// PICTUREit.exe --convert-dialog files                   convert dialog with these files
/// PICTUREit.exe --batch files                            convert dialog with batch editing (recipe)
/// PICTUREit.exe --collage files                          collage maker with these pictures
/// PICTUREit.exe --slideshow folder|files                 slideshow (Explorer: folder context menu)
/// PICTUREit.exe --convert jpg --recipe "name" files      apply a saved recipe while converting
/// options: --quality 1-100  --max &lt;px&gt;  --out &lt;folder&gt;  --strip-metadata  --keep-date  --quiet
/// </code>
/// </summary>
public sealed record CommandLine(CliAction Action, IReadOnlyList<string> Files)
{
    /// <summary>Preset for <see cref="CliAction.Convert"/>/<see cref="CliAction.Compress"/> with all options applied.</summary>
    public ConversionPreset? Preset { get; init; }

    /// <summary>Close the progress window by itself when everything went well.</summary>
    public bool Quiet { get; init; }

    public bool NewWindow { get; init; }

    /// <summary>--safe: software rendering, no animations, no preloading – for broken graphics drivers.</summary>
    public bool Safe { get; init; }

    /// <summary>Saved recipe (name or .pirecipe path) applied while converting (batch editing).</summary>
    public string? Recipe { get; init; }

    /// <summary>Unknown or invalid arguments (shown to the user, logged).</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    public bool IsBatch => Action is CliAction.Convert or CliAction.Compress or CliAction.ConvertDialog or CliAction.Batch or CliAction.Collage or CliAction.Slideshow;

    /// <summary>Same kind of request: forwarded starts from one Explorer multi-selection are merged into one job.</summary>
    public bool CanMergeWith(CommandLine other) => IsBatch && Action == other.Action && Preset == other.Preset && Recipe == other.Recipe;

    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        var action = CliAction.Open;
        ConversionPreset? preset = null;
        var files = new List<string>();
        var errors = new List<string>();
        var quiet = false;
        var newWindow = false;
        var safe = false;
        int? quality = null, max = null;
        string? output = null;
        string? recipe = null;
        bool strip = false, keepDate = false;

        string? Next(ref int i)
        {
            if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                return args[++i];
            }

            errors.Add(args[i]);
            return null;
        }

        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (!a.StartsWith("--", StringComparison.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(a))
                {
                    files.Add(a);
                }

                continue;
            }

            switch (a.ToLowerInvariant())
            {
                case "--edit":
                    action = CliAction.Edit;
                    break;
                case "--convert-dialog":
                    action = CliAction.ConvertDialog;
                    break;
                case "--batch":
                    action = CliAction.Batch;
                    break;
                case "--collage":
                    action = CliAction.Collage;
                    break;
                case "--slideshow":
                    action = CliAction.Slideshow;
                    break;
                case "--recipe":
                    recipe = Next(ref i);
                    break;
                case "--convert":
                case "--compress":
                {
                    action = a.Equals("--convert", StringComparison.OrdinalIgnoreCase) ? CliAction.Convert : CliAction.Compress;
                    var id = Next(ref i);
                    preset = ConversionPreset.Find(id);
                    var valid = action == CliAction.Convert ? preset?.Id is "jpg" or "png" or "webp" : preset?.Id is "web" or "mail" or "original";
                    if (!valid)
                    {
                        errors.Add(a + " " + id);
                        preset = null;
                    }

                    break;
                }
                case "--quality":
                    quality = int.TryParse(Next(ref i), out var q) && q is >= 1 and <= 100 ? q : Invalid(errors, a);
                    break;
                case "--max":
                    max = int.TryParse(Next(ref i), out var m) && m is >= 16 and <= 65535 ? m : Invalid(errors, a);
                    break;
                case "--out":
                    output = Next(ref i);
                    break;
                case "--strip-metadata":
                    strip = true;
                    break;
                case "--keep-date":
                    keepDate = true;
                    break;
                case "--quiet":
                    quiet = true;
                    break;
                case "--activate":
                    break;
                case "--new-window":
                    newWindow = true;
                    break;
                case "--safe":
                    safe = true;
                    break;
                default:
                    errors.Add(a);
                    break;
            }
        }

        if (preset is not null)
        {
            preset = preset with
            {
                Quality = quality ?? preset.Quality,
                MaxSide = max ?? preset.MaxSide,
                OutputFolder = string.IsNullOrWhiteSpace(output) ? null : output,
                Metadata = strip ? MetadataMode.Remove : preset.Metadata,
                KeepFileDate = keepDate || preset.KeepFileDate
            };
        }
        else if (action is CliAction.Convert or CliAction.Compress)
        {
            action = CliAction.ConvertDialog; // invalid preset: let the user pick in the dialog
        }

        if (files.Count == 0 && action is CliAction.Open or CliAction.Edit)
        {
            action = CliAction.Activate;
        }

        return new CommandLine(action, files) { Preset = preset, Quiet = quiet, NewWindow = newWindow, Safe = safe, Errors = errors, Recipe = recipe };
    }

    private static int? Invalid(List<string> errors, string arg)
    {
        errors.Add(arg);
        return null;
    }

    /// <summary>Arguments for forwarding to the running instance (paths made absolute against the caller's folder).</summary>
    public static IReadOnlyList<string> Absolutize(IReadOnlyList<string> args, string currentDirectory)
    {
        var result = new List<string>(args.Count);
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                result.Add(a);
                if (a is "--convert" or "--compress" or "--quality" or "--max" or "--recipe" && i + 1 < args.Count)
                {
                    result.Add(args[++i]);
                }
                else if (a == "--out" && i + 1 < args.Count)
                {
                    result.Add(Path.GetFullPath(args[++i], currentDirectory));
                }

                continue;
            }

            result.Add(Path.GetFullPath(a, currentDirectory));
        }

        return result;
    }
}
