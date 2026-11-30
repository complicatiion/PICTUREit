using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PICTUREit.Platform.Windows.Shell;

/// <summary>Path of a Windows known folder (library locations are stored as known folder GUIDs).</summary>
[SupportedOSPlatform("windows")]
public static class KnownFolders
{
    public static string? GetPath(Guid id)
    {
        try
        {
            if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var ptr) != 0)
            {
                return null;
            }

            try
            {
                return Marshal.PtrToStringUni(ptr);
            }
            finally
            {
                Marshal.FreeCoTaskMem(ptr);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            return null;
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);
}
