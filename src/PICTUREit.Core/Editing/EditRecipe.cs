using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using PICTUREit.Core.Diagnostics;
using PICTUREit.Core.Files;
using PICTUREit.Core.Looks;

namespace PICTUREit.Core.Editing;

/// <summary>Which parts of an edit a recipe carries (and applies).</summary>
[Flags]
public enum RecipeParts
{
    None = 0,

    /// <summary>Adjust tab: colour, light, vignette, sharpening.</summary>
    Adjust = 1,

    /// <summary>Basic look (LUT) and its strength.</summary>
    Look = 2,

    /// <summary>Extended look with its sliders and position.</summary>
    Style = 4,

    /// <summary>Effects tab (blur, aberration, grain …).</summary>
    Effects = 8,

    All = Adjust | Look | Style | Effects
}

/// <summary>
/// A reusable set of edits for batch processing ("copy settings" → "paste to selection", saved recipes). Only parts that
/// are not tied to one picture: crop, mask, painted blur and redactions are never part of a recipe. Positions (focus
/// point, light leak) are fractions of the picture, so they land at the same relative place.
/// </summary>
public sealed record EditRecipe
{
    public string Name { get; init; } = "";

    public RecipeParts Parts { get; init; } = RecipeParts.All;

    public Adjustments Adjust { get; init; } = Adjustments.None;

    public string? FilterId { get; init; }

    public double FilterStrength { get; init; } = 1;

    public LookStyle Style { get; init; } = LookStyle.None;

    public Effects Fx { get; init; } = Effects.None;

    /// <summary>Lens flare (travels with the extended look).</summary>
    public LensFlare Flare { get; init; } = LensFlare.None;

    /// <summary>Flare layers (0.1.5); older recipes only have <see cref="Flare"/>.</summary>
    public ImmutableArray<LensFlare> Flares { get; init; } = ImmutableArray<LensFlare>.Empty;

    public static EditRecipe From(EditState state, RecipeParts parts, string name = "") => new()
    {
        Name = name,
        Parts = parts,
        Adjust = parts.HasFlag(RecipeParts.Adjust) ? state.Adjust : Adjustments.None,
        FilterId = parts.HasFlag(RecipeParts.Look) ? state.FilterId : null,
        FilterStrength = parts.HasFlag(RecipeParts.Look) ? state.FilterStrength : 1,
        Style = parts.HasFlag(RecipeParts.Style) ? state.Style : LookStyle.None,
        Flares = parts.HasFlag(RecipeParts.Style) ? state.FlareLayers : ImmutableArray<LensFlare>.Empty,
        Fx = parts.HasFlag(RecipeParts.Effects) ? state.Fx : Effects.None
    };

    /// <summary>The recipe's parts replace those of <paramref name="state"/>; everything else stays.</summary>
    public EditState ApplyTo(EditState state)
    {
        if (Parts.HasFlag(RecipeParts.Adjust))
        {
            state = state with { Adjust = Adjust };
        }

        if (Parts.HasFlag(RecipeParts.Look))
        {
            state = state with { FilterId = FilterId, FilterStrength = FilterStrength };
        }

        if (Parts.HasFlag(RecipeParts.Style))
        {
            var flares = !Flares.IsDefaultOrEmpty ? Flares : Flare is { IsNeutral: false } f ? [f] : ImmutableArray<LensFlare>.Empty;
            state = (state with { Style = Style }).WithFlares(flares);
        }

        if (Parts.HasFlag(RecipeParts.Effects))
        {
            state = state with { Fx = Fx };
        }

        return state;
    }

    /// <summary>Nothing would change.</summary>
    public bool IsEmpty => ApplyTo(EditState.Initial).IsUnchanged;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static EditRecipe? FromJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<EditRecipe>(json, Json);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException)
        {
            Log.Warn($"Recipe: cannot read: {e.Message}");
            return null;
        }
    }
}

/// <summary>Saved recipes: one <c>.pirecipe</c> (JSON) file per recipe in a folder (%AppData%\PICTUREit\Recipes).</summary>
public sealed class RecipeStore(string folder)
{
    public const string Extension = ".pirecipe";

    public string Folder { get; } = folder;

    public IReadOnlyList<EditRecipe> List()
    {
        var list = new List<EditRecipe>();
        try
        {
            if (!Directory.Exists(Folder))
            {
                return list;
            }

            foreach (var file in Directory.EnumerateFiles(Folder, "*" + Extension))
            {
                try
                {
                    if (EditRecipe.FromJson(File.ReadAllText(file)) is { } recipe)
                    {
                        list.Add(recipe with { Name = string.IsNullOrWhiteSpace(recipe.Name) ? Path.GetFileNameWithoutExtension(file) : recipe.Name });
                    }
                }
                catch (IOException e)
                {
                    Log.Warn($"Recipe: {file}: {e.Message}");
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Recipes: {e.Message}");
        }

        return [.. list.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public string PathOf(string name)
    {
        var safe = string.Concat(name.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return Path.Combine(Folder, (safe.Length == 0 ? "recipe" : safe) + Extension);
    }

    public void Save(EditRecipe recipe)
    {
        Directory.CreateDirectory(Folder);
        AtomicFile.Write(PathOf(recipe.Name), System.Text.Encoding.UTF8.GetBytes(recipe.ToJson()));
    }

    public void Delete(string name)
    {
        var path = PathOf(name);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>Renames a recipe (new file, old one removed); false when the new name is taken.</summary>
    public bool Rename(EditRecipe recipe, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0 || (File.Exists(PathOf(newName)) && !string.Equals(PathOf(newName), PathOf(recipe.Name), StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var old = PathOf(recipe.Name);
        Save(recipe with { Name = newName });
        if (!string.Equals(old, PathOf(newName), StringComparison.OrdinalIgnoreCase) && File.Exists(old))
        {
            File.Delete(old);
        }

        return true;
    }

    /// <summary>Copies a recipe file into the store; a taken name gets " (2)", " (3)" …; returns the stored recipe or null.</summary>
    public EditRecipe? Import(string file)
    {
        var recipe = EditRecipe.FromJson(File.ReadAllText(file));
        if (recipe is null)
        {
            return null;
        }

        var name = string.IsNullOrWhiteSpace(recipe.Name) ? Path.GetFileNameWithoutExtension(file) : recipe.Name;
        var unique = name;
        for (var i = 2; File.Exists(PathOf(unique)); i++)
        {
            unique = $"{name} ({i})";
        }

        recipe = recipe with { Name = unique };
        Save(recipe);
        return recipe;
    }

    /// <summary>Writes a recipe to any file (sharing with other users or computers).</summary>
    public static void Export(EditRecipe recipe, string file) =>
        AtomicFile.Write(file, System.Text.Encoding.UTF8.GetBytes(recipe.ToJson()));
}
