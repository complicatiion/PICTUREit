using System.Runtime.InteropServices;
using System.Text;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Platform.Windows.Shell;

/// <summary>
/// Puts an image on the Windows clipboard as CF_DIB (every app), "PNG" (apps that keep transparency: Office, browsers, GIMP)
/// and – when a file path is given – as a file (CF_HDROP, paste in Explorer).
/// </summary>
public static class ClipboardImage
{
    private const uint CfDib = 8;
    private const uint CfHdrop = 15;
    private const uint GmemMoveable = 0x0002;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll")]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll")]
    private static extern IntPtr SetClipboardData(uint format, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalFree(IntPtr handle);

    public static bool Set(IntPtr owner, SKBitmap bitmap, string? filePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        var bmp = ImageEncoder.Encode(bitmap, OutputFormat.Bmp);
        var dib = bmp.AsSpan(14).ToArray(); // CF_DIB = BMP without the file header
        var png = ImageEncoder.Encode(bitmap, OutputFormat.Png);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (OpenClipboard(owner))
            {
                break;
            }

            if (attempt == 4)
            {
                return false;
            }

            Thread.Sleep(40);
        }

        try
        {
            EmptyClipboard();
            var ok = Put(CfDib, dib);
            Put(RegisterClipboardFormat("PNG"), png);
            if (filePath is not null)
            {
                Put(CfHdrop, DropFiles(filePath));
            }

            return ok;
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static bool Put(uint format, byte[] data)
    {
        var handle = GlobalAlloc(GmemMoveable, (UIntPtr)data.Length);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        var ptr = GlobalLock(handle);
        Marshal.Copy(data, 0, ptr, data.Length);
        GlobalUnlock(handle);
        if (SetClipboardData(format, handle) == IntPtr.Zero)
        {
            GlobalFree(handle);
            return false;
        }

        return true;
    }

    /// <summary>DROPFILES structure (wide chars) with one path.</summary>
    private static byte[] DropFiles(string path)
    {
        var names = Encoding.Unicode.GetBytes(path + "\0\0");
        var data = new byte[20 + names.Length];
        BitConverter.GetBytes(20).CopyTo(data, 0); // pFiles
        BitConverter.GetBytes(1).CopyTo(data, 16); // fWide
        names.CopyTo(data, 20);
        return data;
    }
}
