using System.Runtime.InteropServices;
using PICTUREit.Core.Imaging;
using SkiaSharp;

namespace PICTUREit.Platform.Windows.Imaging;

/// <summary>
/// Windows Imaging Component: TIFF, JPEG XR and – when the codecs are installed (Microsoft Store extensions) – HEIF, AVIF,
/// JPEG XL and camera RAW. Nothing is shipped; on Windows Server these extensions are usually missing.
/// </summary>
public sealed class WicDecoder : IExternalDecoder
{
    private static readonly Guid ClsidImagingFactory = new("CACAF262-9370-4615-A13B-9F5539DA4C0A");
    private static readonly Guid PixelFormat32bppPBGRA = new("6FDDC324-4E03-4BFE-B185-3D77768DC910");
    private const uint GenericRead = 0x80000000;
    private const int MetadataCacheOnDemand = 0;

    public SKBitmap? Decode(string path, int? maxDimension, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        IWICImagingFactory? factory = null;
        IWICBitmapDecoder? decoder = null;
        IWICBitmapFrameDecode? frame = null;
        IWICFormatConverter? converter = null;
        IWICBitmapScaler? scaler = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidImagingFactory, throwOnError: true)!;
            factory = (IWICImagingFactory)Activator.CreateInstance(type)!;
            var hr = factory.CreateDecoderFromFilename(path, IntPtr.Zero, GenericRead, MetadataCacheOnDemand, out decoder);
            if (hr < 0 || decoder is null)
            {
                return null;
            }

            token.ThrowIfCancellationRequested();
            if (decoder.GetFrame(0, out frame) < 0 || frame is null)
            {
                return null;
            }

            frame.GetSize(out var width, out var height);
            if (width == 0 || height == 0 || (long)width * height > 1_000_000_000L)
            {
                return null;
            }

            IWICBitmapSource source = frame;
            if (maxDimension is { } max && Math.Max(width, height) > max)
            {
                var scale = (double)max / Math.Max(width, height);
                var w = Math.Max(1u, (uint)Math.Round(width * scale));
                var h = Math.Max(1u, (uint)Math.Round(height * scale));
                if (factory.CreateBitmapScaler(out scaler) >= 0 && scaler is not null &&
                    scaler.Initialize(frame, w, h, 3 /* Fant */) >= 0)
                {
                    source = scaler;
                    width = w;
                    height = h;
                }
            }

            if (factory.CreateFormatConverter(out converter) < 0 || converter is null)
            {
                return null;
            }

            var format = PixelFormat32bppPBGRA;
            if (converter.Initialize(source, ref format, 0, IntPtr.Zero, 0, 0) < 0)
            {
                return null;
            }

            token.ThrowIfCancellationRequested();
            var bitmap = new SKBitmap(new SKImageInfo((int)width, (int)height, SKColorType.Bgra8888, SKAlphaType.Premul, ImageDecoder.Srgb));
            var stride = (uint)bitmap.RowBytes;
            var size = stride * height;
            if (converter.CopyPixels(IntPtr.Zero, stride, size, bitmap.GetPixels()) < 0)
            {
                bitmap.Dispose();
                return null;
            }

            return bitmap;
        }
        catch (COMException)
        {
            return null;
        }
        catch (InvalidCastException)
        {
            return null;
        }
        finally
        {
            Release(scaler);
            Release(converter);
            Release(frame);
            Release(decoder);
            Release(factory);
        }
    }

    private static void Release(object? o)
    {
        if (o is not null && OperatingSystem.IsWindows())
        {
            Marshal.ReleaseComObject(o);
        }
    }

    // ------------------------------------------------------------------------------------------------ COM interfaces
    // Methods are declared in exact vtable order (including the inherited IWICBitmapSource methods); unused ones are placeholders.

    [ComImport, Guid("EC5EC8A9-C395-4314-9C77-54D7A935FF70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICImagingFactory
    {
        [PreserveSig]
        int CreateDecoderFromFilename([MarshalAs(UnmanagedType.LPWStr)] string filename, IntPtr vendor, uint desiredAccess, int metadataOptions, out IWICBitmapDecoder decoder);

        void CreateDecoderFromStream();
        void CreateDecoderFromFileHandle();
        void CreateComponentInfo();
        void CreateDecoder();
        void CreateEncoder();
        void CreatePalette();

        [PreserveSig]
        int CreateFormatConverter(out IWICFormatConverter converter);

        [PreserveSig]
        int CreateBitmapScaler(out IWICBitmapScaler scaler);
    }

    [ComImport, Guid("9EDDE9E7-8DEE-47EA-99DF-E6FAF2ED44BF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapDecoder
    {
        void QueryCapability();
        void Initialize();
        void GetContainerFormat();
        void GetDecoderInfo();
        void CopyPalette();
        void GetMetadataQueryReader();
        void GetPreview();
        void GetColorContexts();
        void GetThumbnail();
        void GetFrameCount();

        [PreserveSig]
        int GetFrame(uint index, out IWICBitmapFrameDecode frame);
    }

    [ComImport, Guid("00000120-A8F2-4877-BA0A-FD2B6645FB94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapSource
    {
        void GetSize(out uint width, out uint height);
        void GetPixelFormat(out Guid format);
        void GetResolution(out double dpiX, out double dpiY);
        void CopyPalette(IntPtr palette);

        [PreserveSig]
        int CopyPixels(IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);
    }

    [ComImport, Guid("3B16811B-6A43-4EC9-A813-3D930C13B940"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapFrameDecode : IWICBitmapSource
    {
        new void GetSize(out uint width, out uint height);
        new void GetPixelFormat(out Guid format);
        new void GetResolution(out double dpiX, out double dpiY);
        new void CopyPalette(IntPtr palette);

        [PreserveSig]
        new int CopyPixels(IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);

        void GetMetadataQueryReader();
        void GetColorContexts();
        void GetThumbnail();
    }

    [ComImport, Guid("00000301-A8F2-4877-BA0A-FD2B6645FB94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICFormatConverter : IWICBitmapSource
    {
        new void GetSize(out uint width, out uint height);
        new void GetPixelFormat(out Guid format);
        new void GetResolution(out double dpiX, out double dpiY);
        new void CopyPalette(IntPtr palette);

        [PreserveSig]
        new int CopyPixels(IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);

        [PreserveSig]
        int Initialize(IWICBitmapSource source, ref Guid destinationFormat, int dither, IntPtr palette, double alphaThreshold, int paletteType);
    }

    [ComImport, Guid("00000302-A8F2-4877-BA0A-FD2B6645FB94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapScaler : IWICBitmapSource
    {
        new void GetSize(out uint width, out uint height);
        new void GetPixelFormat(out Guid format);
        new void GetResolution(out double dpiX, out double dpiY);
        new void CopyPalette(IntPtr palette);

        [PreserveSig]
        new int CopyPixels(IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);

        [PreserveSig]
        int Initialize(IWICBitmapSource source, uint width, uint height, int mode);
    }
}
