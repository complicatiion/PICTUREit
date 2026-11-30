using System.Runtime.InteropServices;

namespace PICTUREit.Platform.Windows.Shell;

public sealed record SendToEntry(string Name, string Path, bool IsBluetooth);

/// <summary>
/// "Send to" like Explorer: the entries of the user's SendTo folder (Bluetooth device, mail recipient, compressed folder,
/// apps …). Files are handed over by dropping a shell data object on the entry's drop target.
/// </summary>
public static class SendTo
{
    private static readonly Guid BhidSfUiObject = new("3981E225-F559-11D3-8E3A-00C04F6837D5");
    private static readonly Guid BhidDataObject = new("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4");
    private static readonly Guid IidDropTarget = new("00000122-0000-0000-C000-000000000046");
    private static readonly Guid IidDataObject = new("0000010E-0000-0000-C000-000000000046");
    private static readonly Guid IidShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    public static IReadOnlyList<SendToEntry> List()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        try
        {
            var folder = Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
            if (!Directory.Exists(folder))
            {
                return [];
            }

            return new DirectoryInfo(folder).EnumerateFiles()
                .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && !f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                .Select(f =>
                {
                    var name = DisplayName(f.FullName) ?? Path.GetFileNameWithoutExtension(f.Name);
                    var bluetooth = f.Name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) || name.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase);
                    return new SendToEntry(name, f.FullName, bluetooth);
                })
                .OrderByDescending(e => e.IsBluetooth)
                .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("SendTo:46", caught);
            return [];
        }
    }

    /// <summary>Drops the files on the SendTo entry (must run on the UI thread – STA).</summary>
    public static bool Send(string entryPath, IReadOnlyList<string> files, IntPtr owner)
    {
        if (!OperatingSystem.IsWindows() || files.Count == 0)
        {
            return false;
        }

        IntPtr dataObject = 0, dropTarget = 0;
        var pidls = new IntPtr[files.Count];
        try
        {
            for (var i = 0; i < files.Count; i++)
            {
                if (SHParseDisplayName(files[i], 0, out pidls[i], 0, out _) < 0)
                {
                    return false;
                }
            }

            if (SHCreateShellItemArrayFromIDLists((uint)files.Count, pidls, out var array) < 0)
            {
                return false;
            }

            var bhidData = BhidDataObject;
            var iidData = IidDataObject;
            var hr = array.BindToHandler(0, ref bhidData, ref iidData, out dataObject);
            Marshal.ReleaseComObject(array);
            if (hr < 0 || dataObject == 0)
            {
                return false;
            }

            var iidItem = IidShellItem;
            if (SHCreateItemFromParsingName(entryPath, 0, ref iidItem, out var item) < 0)
            {
                return false;
            }

            var bhidUi = BhidSfUiObject;
            var iidDrop = IidDropTarget;
            hr = item.BindToHandler(0, ref bhidUi, ref iidDrop, out dropTarget);
            Marshal.ReleaseComObject(item);
            if (hr < 0 || dropTarget == 0)
            {
                return false;
            }

            var target = (IDropTarget)Marshal.GetObjectForIUnknown(dropTarget);
            uint effect = 7; // copy | move | link – the target decides
            var point = new PointL();
            if (target.DragEnter(dataObject, 1, point, ref effect) < 0 || effect == 0)
            {
                target.DragLeave();
                return false;
            }

            effect &= 7;
            hr = target.Drop(dataObject, 1, point, ref effect);
            Marshal.ReleaseComObject(target);
            return hr >= 0;
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("SendTo:115", caught);
            return false;
        }
        finally
        {
            if (dataObject != 0)
            {
                Marshal.Release(dataObject);
            }

            if (dropTarget != 0)
            {
                Marshal.Release(dropTarget);
            }

            foreach (var p in pidls)
            {
                if (p != 0)
                {
                    Marshal.FreeCoTaskMem(p);
                }
            }
        }
    }

    private static string? DisplayName(string path)
    {
        var info = new ShFileInfo();
        return SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), 0x200) != 0 && info.DisplayName is { Length: > 0 } n ? n : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointL
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropTarget
    {
        [PreserveSig]
        int DragEnter(IntPtr dataObject, uint keyState, PointL point, ref uint effect);

        [PreserveSig]
        int DragOver(uint keyState, PointL point, ref uint effect);

        [PreserveSig]
        int DragLeave();

        [PreserveSig]
        int Drop(IntPtr dataObject, uint keyState, PointL point, ref uint effect);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig]
        int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid iid, out IntPtr result);
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig]
        int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid iid, out IntPtr result);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHCreateShellItemArrayFromIDLists(uint count, IntPtr[] pidls, out IShellItemArray array);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid iid, out IShellItem item);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);
}
