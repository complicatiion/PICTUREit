using PICTUREit.Core.Diagnostics;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Luts;
using SkiaSharp;

namespace PICTUREit.App.Services;

/// <summary>
/// Batch editing: the settings copied in the editor ("copy settings"), saved recipes, and the edit step the converter
/// runs on every picture (same renderer as the editor's export).
/// </summary>
public static class RecipeService
{
    private static RecipeStore? _store;

    public static RecipeStore Store => _store ??= new RecipeStore(AppServices.Paths.Recipes);

    /// <summary>Settings copied in the editor (session only).</summary>
    public static EditRecipe? Copied { get; private set; }

    public static event Action? CopiedChanged;

    public static void Copy(EditRecipe recipe)
    {
        Copied = recipe;
        CopiedChanged?.Invoke();
    }

    /// <summary>A saved recipe by name, or a .pirecipe file.</summary>
    public static EditRecipe? Find(string? nameOrPath)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath))
        {
            return null;
        }

        try
        {
            if (nameOrPath.EndsWith(RecipeStore.Extension, StringComparison.OrdinalIgnoreCase) && File.Exists(nameOrPath))
            {
                return EditRecipe.FromJson(File.ReadAllText(nameOrPath));
            }
        }
        catch (IOException e)
        {
            Log.Warn($"Recipe {nameOrPath}: {e.Message}");
        }

        return Store.List().FirstOrDefault(r => string.Equals(r.Name, nameOrPath, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>The edit step for the converter: renders the recipe on the full-size upright picture.</summary>
    public static Func<SKBitmap, CancellationToken, SKBitmap?> EditStep(EditRecipe recipe)
    {
        Lut3D? lut = null;
        if (recipe.Parts.HasFlag(RecipeParts.Look) && recipe.FilterId is { } id)
        {
            try
            {
                lut = AppServices.Luts.Find(id)?.Load();
            }
            catch (Exception e)
            {
                Log.Warn($"Recipe: look {id} not available: {e.Message}");
            }
        }

        var state = recipe.ApplyTo(EditState.Initial);
        return (bitmap, token) => EditRenderer.TryRender(bitmap, state, 1, lut, applyCrop: true, token);
    }
}
