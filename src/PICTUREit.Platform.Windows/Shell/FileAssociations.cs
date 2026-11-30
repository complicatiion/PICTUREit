using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace PICTUREit.Platform.Windows.Shell;

/// <summary>
/// Registers PICTUREit for image types ("Open with", Default apps). Windows only lets the user – or the administrator via the
/// default associations policy – make an app the default; both paths are offered here.
/// </summary>
public static class FileAssociations
{
    public const string ProgId = "PICTUREit.Image";
    public const string AppName = "PICTUREit";
    private const string CapabilitiesKey = @"Software\PICTUREit\Capabilities";
    private const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\System";
    private const string PolicyValue = "DefaultAssociationsConfiguration";

    /// <summary>Extensions registered for PICTUREit (machine and current user).</summary>
    public static HashSet<string> Registered()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows())
        {
            return result;
        }

        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using var key = hive.OpenSubKey(CapabilitiesKey + @"\FileAssociations");
                if (key is not null)
                {
                    result.UnionWith(key.GetValueNames());
                }
            }
            catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }

        return result;
    }

    /// <summary>Extensions registered for all users (setup) – the current user cannot remove those.</summary>
    public static HashSet<string> RegisteredForMachine()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(CapabilitiesKey + @"\FileAssociations");
            if (key is not null)
            {
                result.UnionWith(key.GetValueNames());
            }
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("FileAssociations:60", caught);
        }

        return result;
    }

    /// <summary>
    /// Icon reference "path,0" WITHOUT quotes: Explorer and the "Open with" dialog parse "path,index" and fail on a quoted path
    /// (generic placeholder icon).
    /// </summary>
    public static string IconRef(string exePath) => exePath + ",0";

    /// <summary>Exe of the machine-wide registration (setup for all users), or null.</summary>
    public static string? MachineExe()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"Software\Classes\{ProgId}\shell\open\command");
            return ExeOf(key?.GetValue("") as string);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>First path of a command line ("C:\…\PICTUREit.exe" "%1" → C:\…\PICTUREit.exe).</summary>
    public static string? ExeOf(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        command = command.Trim();
        if (command.StartsWith('"'))
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }

        var space = command.IndexOf(' ');
        return space > 0 ? command[..space] : command;
    }

    /// <summary>
    /// Removes per-user copies (HKCU) that hide the machine registration: ProgID, "Applications\PICTUREit.exe", capabilities
    /// and the context menu written by older versions or by a copy started from another folder (e.g. a build folder). HKCU
    /// wins over HKLM – a stale path there breaks double click ("Just once" only) and shows a placeholder icon.
    /// Returns true when something was removed.
    /// </summary>
    public static bool RepairUserShadows(string? currentExe)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            var machine = MachineExe();
            var cu = Registry.CurrentUser;
            string? userExe;
            using (var key = cu.OpenSubKey($@"Software\Classes\{ProgId}\shell\open\command"))
            {
                userExe = ExeOf(key?.GetValue("") as string);
            }

            var stale = userExe is not null && (!File.Exists(userExe) ||
                                                (machine is not null && !string.Equals(userExe, machine, StringComparison.OrdinalIgnoreCase)));
            // Installed for all users and running from there: the user copies are not needed at all.
            var redundant = userExe is not null && machine is not null && currentExe is not null &&
                            string.Equals(machine, currentExe, StringComparison.OrdinalIgnoreCase);
            var changed = false;
            if (stale || redundant)
            {
                cu.DeleteSubKeyTree($@"Software\Classes\{ProgId}", false);
                cu.DeleteSubKeyTree($@"Software\Classes\Applications\{Path.GetFileName(userExe!)}", false);
                cu.DeleteSubKeyTree(CapabilitiesKey, false);
                using (var registered = cu.OpenSubKey(@"Software\RegisteredApplications", true))
                {
                    registered?.DeleteValue(AppName, false);
                }

                changed = true;
            }

            // Context menu of the user pointing to a missing or other exe.
            changed |= ShellMenu.RemoveUserIfStale(machine ?? currentExe);
            FixQuotedIcons(cu);
            if (changed)
            {
                NotifyChanged();
            }

            return changed;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("FileAssociations.Repair", caught);
            return false;
        }
    }

    /// <summary>Older versions wrote "\"path\",0" – rewritten to path,0 where it is still ours.</summary>
    private static void FixQuotedIcons(RegistryKey cu)
    {
        foreach (var (path, name) in new[] { ($@"Software\Classes\{ProgId}\DefaultIcon", ""), (CapabilitiesKey, "ApplicationIcon") })
        {
            using var key = cu.OpenSubKey(path, true);
            if (key?.GetValue(name) is string { Length: > 2 } value && value.StartsWith('"') && ExeOf(value) is { } exe)
            {
                key.SetValue(name, IconRef(exe));
            }
        }
    }

    /// <summary>
    /// Writes the registration for the current user (HKCU) – adds the selected, removes the other extensions. With a setup for
    /// all users only the "Open with" entries of extra types are written: ProgID, command and icon come from the machine.
    /// </summary>
    public static bool ApplyForUser(string exePath, IReadOnlyCollection<string> selected, IEnumerable<string> allKnown, string description)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            var cu = Registry.CurrentUser;
            if (MachineExe() is { } machine && File.Exists(machine))
            {
                RepairUserShadows(machine);
                foreach (var ext in allKnown)
                {
                    using var openWith = cu.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids");
                    if (selected.Contains(ext, StringComparer.OrdinalIgnoreCase))
                    {
                        openWith.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
                    }
                    else
                    {
                        openWith.DeleteValue(ProgId, false);
                    }
                }

                NotifyChanged();
                return true;
            }

            var command = $"\"{exePath}\" \"%1\"";
            using (var prog = cu.CreateSubKey($@"Software\Classes\{ProgId}"))
            {
                prog.SetValue("", "PICTUREit");
                prog.SetValue("FriendlyTypeName", "PICTUREit");
                using (var icon = prog.CreateSubKey("DefaultIcon"))
                {
                    icon.SetValue("", IconRef(exePath));
                }

                using var open = prog.CreateSubKey(@"shell\open\command");
                open.SetValue("", command);
            }

            using (var app = cu.CreateSubKey($@"Software\Classes\Applications\{Path.GetFileName(exePath)}"))
            {
                app.SetValue("FriendlyAppName", AppName);
                using var open = app.CreateSubKey(@"shell\open\command");
                open.SetValue("", command);
            }

            using (var caps = cu.CreateSubKey(CapabilitiesKey))
            {
                caps.SetValue("ApplicationName", AppName);
                caps.SetValue("ApplicationDescription", description);
                caps.SetValue("ApplicationIcon", IconRef(exePath));
            }

            using (var registered = cu.CreateSubKey(@"Software\RegisteredApplications"))
            {
                registered.SetValue(AppName, CapabilitiesKey);
            }

            using var assoc = cu.CreateSubKey(CapabilitiesKey + @"\FileAssociations");
            using var supported = cu.CreateSubKey($@"Software\Classes\Applications\{Path.GetFileName(exePath)}\SupportedTypes");
            foreach (var ext in allKnown)
            {
                using var openWith = cu.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids");
                if (selected.Contains(ext, StringComparer.OrdinalIgnoreCase))
                {
                    assoc.SetValue(ext, ProgId);
                    supported.SetValue(ext, "");
                    openWith.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
                }
                else
                {
                    assoc.DeleteValue(ext, false);
                    supported.DeleteValue(ext, false);
                    openWith.DeleteValue(ProgId, false);
                }
            }

            SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED
            return true;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("FileAssociations:134", caught);
            return false;
        }
    }

    /// <summary>Tells Explorer that associations or context menu entries changed.</summary>
    public static void NotifyChanged() => SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED

    /// <summary>Path of the policy file PICTUREit writes (all users).</summary>
    public static string PolicyFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PICTUREit", "DefaultAssociations.xml");

    /// <summary>State of the machine-wide default association policy.</summary>
    public static (bool Active, bool Ours, string? File) PolicyState()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(PolicyKey);
            if (key?.GetValue(PolicyValue) is string { Length: > 0 } file)
            {
                return (true, string.Equals(Path.GetFullPath(file), Path.GetFullPath(PolicyFile), StringComparison.OrdinalIgnoreCase), file);
            }
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("FileAssociations:157", caught);
        }

        return (false, false, null);
    }

    /// <summary>
    /// Writes the default associations file and the policy value (needs administrator rights). Refuses to replace another
    /// association file set by a GPO – there can be only one per machine.
    /// </summary>
    public static bool WritePolicy(IEnumerable<string> extensions, out string? conflict)
    {
        conflict = null;
        var (active, ours, file) = PolicyState();
        if (active && !ours)
        {
            conflict = file;
            return false;
        }

        try
        {
            var xml = new StringBuilder();
            xml.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            xml.AppendLine("<DefaultAssociations>");
            foreach (var ext in extensions.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                xml.AppendLine($"  <Association Identifier=\"{SecurityElement.Escape(ext)}\" ProgId=\"{ProgId}\" ApplicationName=\"{AppName}\" />");
            }

            xml.AppendLine("</DefaultAssociations>");
            Directory.CreateDirectory(Path.GetDirectoryName(PolicyFile)!);
            File.WriteAllText(PolicyFile, xml.ToString(), new UTF8Encoding(false));
            using var key = Registry.LocalMachine.CreateSubKey(PolicyKey);
            key.SetValue(PolicyValue, PolicyFile);
            return true;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("FileAssociations:197", caught);
            return false;
        }
    }

    public static bool RemovePolicy()
    {
        try
        {
            var (active, ours, _) = PolicyState();
            if (active && ours)
            {
                using var key = Registry.LocalMachine.OpenSubKey(PolicyKey, writable: true);
                key?.DeleteValue(PolicyValue, false);
            }

            if (File.Exists(PolicyFile))
            {
                File.Delete(PolicyFile);
            }

            return true;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("FileAssociations:221", caught);
            return false;
        }
    }

    /// <summary>Starts PICTUREit elevated (UAC) with the given arguments and waits for it; true when it succeeded.</summary>
    public static async Task<bool> RunElevatedAsync(string exePath, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exePath, arguments) { UseShellExecute = true, Verb = "runas" });
            if (process is null)
            {
                return false;
            }

            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("FileAssociations:241", caught);
            // UAC cancelled (ERROR_CANCELLED) or not allowed.
            return false;
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
