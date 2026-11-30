using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PICTUREit.Platform.Windows.Shell;

/// <summary>
/// Lock screen background via the WinRT API Windows.System.UserProfile.LockScreen (called through raw COM vtables, so no
/// Windows SDK projection is shipped). Not offered when a policy fixes the lock screen.
/// </summary>
public static class LockScreen
{
    private static readonly Guid IidStorageFileStatics = new("5984C710-DAF2-43C8-8BB4-A4D3EACFD03F");
    private static readonly Guid IidLockScreenStatics = new("3EE9D3AD-B607-40AE-B426-7631D9821269");
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-C000-000000000046");

    public static bool IsSupported
    {
        get
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10))
            {
                return false;
            }

            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\Personalization");
                if (key?.GetValue("NoChangingLockScreen") is int locked && locked != 0)
                {
                    return false;
                }

                if (key?.GetValue("LockScreenImage") is string { Length: > 0 })
                {
                    return false;
                }
            }
            catch (Exception caught)
            {
                PICTUREit.Core.Diagnostics.Log.Debug("LockScreen:38", caught);
            }

            return true;
        }
    }

    public static Task<bool> SetAsync(string path) => Task.Run(() => Set(path));

    private static unsafe bool Set(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        RoInitialize(1); // MTA on this worker thread (S_FALSE / changed mode are fine)
        IntPtr storageStatics = 0, lockStatics = 0, fileOp = 0, file = 0, action = 0;
        try
        {
            storageStatics = Factory("Windows.Storage.StorageFile", IidStorageFileStatics);
            lockStatics = Factory("Windows.System.UserProfile.LockScreen", IidLockScreenStatics);
            if (storageStatics == 0 || lockStatics == 0)
            {
                return false;
            }

            using (var h = new HString(path))
            {
                var getFile = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Vtbl(storageStatics, 6);
                if (getFile(storageStatics, h.Handle, &fileOp) < 0)
                {
                    return false;
                }
            }

            if (!Wait(fileOp))
            {
                return false;
            }

            var getResults = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vtbl(fileOp, 8);
            if (getResults(fileOp, &file) < 0 || file == 0)
            {
                return false;
            }

            var setImage = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Vtbl(lockStatics, 8);
            if (setImage(lockStatics, file, &action) < 0)
            {
                return false;
            }

            return Wait(action);
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("LockScreen:95", caught);
            return false;
        }
        finally
        {
            foreach (var p in new[] { action, file, fileOp, lockStatics, storageStatics })
            {
                if (p != 0)
                {
                    Marshal.Release(p);
                }
            }
        }
    }

    private static unsafe IntPtr Vtbl(IntPtr instance, int slot) => (*(IntPtr**)instance)[slot];

    /// <summary>Waits for an IAsyncAction/IAsyncOperation (status: 1 completed, 2 canceled, 3 error).</summary>
    private static unsafe bool Wait(IntPtr asyncObject)
    {
        var iid = IidAsyncInfo;
        if (Marshal.QueryInterface(asyncObject, in iid, out var info) < 0)
        {
            return false;
        }

        try
        {
            var getStatus = (delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Vtbl(info, 7);
            for (var i = 0; i < 1500; i++)
            {
                int status;
                if (getStatus(info, &status) < 0)
                {
                    return false;
                }

                if (status != 0)
                {
                    return status == 1;
                }

                Thread.Sleep(20);
            }

            return false;
        }
        finally
        {
            Marshal.Release(info);
        }
    }

    private static IntPtr Factory(string className, Guid iid)
    {
        using var h = new HString(className);
        return RoGetActivationFactory(h.Handle, ref iid, out var factory) >= 0 ? factory : 0;
    }

    private sealed class HString : IDisposable
    {
        public HString(string value)
        {
            WindowsCreateString(value, value.Length, out var handle);
            Handle = handle;
        }

        public IntPtr Handle { get; }

        public void Dispose() => WindowsDeleteString(Handle);
    }

    [DllImport("combase.dll")]
    private static extern int RoInitialize(int type);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);
}
