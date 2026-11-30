using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace PICTUREit.Platform.Windows.Native;

/// <summary>Terminal-server facts: remote session (RDP/ICA), session id, user SID.</summary>
public static class SessionInfo
{
    private const int SmRemoteSession = 0x1000;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    /// <summary>Shift is held right now (safe mode at start).</summary>
    public static bool IsShiftDown()
    {
        try
        {
            return OperatingSystem.IsWindows() && (GetAsyncKeyState(0x10) & 0x8000) != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>True in an RDP or Citrix ICA/HDX session.</summary>
    public static bool IsRemoteSession
    {
        get
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            try
            {
                if (GetSystemMetrics(SmRemoteSession) != 0)
                {
                    return true;
                }

                // Citrix HDX can present itself as a console session; its environment variable tells.
                return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CLIENTNAME")) &&
                       !string.Equals(Environment.GetEnvironmentVariable("SESSIONNAME"), "Console", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public static int SessionId
    {
        get
        {
            try
            {
                return Process.GetCurrentProcess().SessionId;
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }

    /// <summary>SID of the signed-in user (unique per user; part of the single-instance names).</summary>
    public static string UserKey
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    return WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
                }
                catch (Exception)
                {
                }
            }

            return Environment.UserName;
        }
    }
}
