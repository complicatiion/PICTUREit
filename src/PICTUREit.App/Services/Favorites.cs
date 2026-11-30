namespace PICTUREit.App.Services;

/// <summary>Favourite looks (heart on the tiles), kept in the settings as a comma-separated list of keys.</summary>
public static class Favorites
{
    public static string LutKey(string id) => "lut:" + id;

    public static string StyleKey(string id) => "style:" + id;

    private static HashSet<string> Set() =>
        new(AppServices.Settings.FavoriteLooks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);

    public static bool Has(string key) => Set().Contains(key);

    /// <summary>Adds or removes <paramref name="key"/>; returns the new state.</summary>
    public static bool Toggle(string key)
    {
        var set = Set();
        var on = !set.Remove(key);
        if (on)
        {
            set.Add(key);
        }

        AppServices.Settings.FavoriteLooks = string.Join(",", set.Order(StringComparer.OrdinalIgnoreCase));
        AppServices.SaveSettings();
        return on;
    }
}
