using Microsoft.Win32;
using PICTUREit.Core.Settings;

namespace PICTUREit.Platform.Windows.Native;

/// <summary>
/// Administrator policies: values under HKLM\Software\Policies\PICTUREit (machine, wins) and HKCU\Software\Policies\PICTUREit
/// (user GPO). The value names are the setting names (Theme, UseWindowsAccent, CacheLimitMB …) – see docs/nfo/INSTALL.md.
/// </summary>
public sealed class RegistryPolicySource : IPolicySource
{
    public const string KeyPath = @"Software\Policies\PICTUREit";

    public IReadOnlyDictionary<string, object> Read()
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows())
        {
            return result;
        }

        // User first, machine afterwards (overwrites).
        ReadInto(Registry.CurrentUser, result);
        ReadInto(Registry.LocalMachine, result);
        return result;
    }

    private static void ReadInto(RegistryKey root, Dictionary<string, object> target)
    {
        try
        {
            using var key = root.OpenSubKey(KeyPath);
            if (key is null)
            {
                return;
            }

            foreach (var name in key.GetValueNames())
            {
                if (key.GetValue(name) is { } value and (string or int or long))
                {
                    target[name] = value;
                }
            }
        }
        catch (Exception caught)
        {
            // No access – no policy.
            PICTUREit.Core.Diagnostics.Log.Debug("RegistryPolicySource:46", caught);
        }
    }
}
