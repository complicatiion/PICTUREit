namespace PICTUREit.Core.Imaging;

public enum OutputFormat
{
    Jpeg,
    Png,
    Webp,
    Bmp
}

/// <summary>Who decodes a format.</summary>
public enum DecoderSource
{
    /// <summary>Skia – built in.</summary>
    Builtin,

    /// <summary>Own decoders in PICTUREit.Core (DDS, KTX, TGA, QOI …) – built in.</summary>
    Own,

    /// <summary>Windows Imaging Component first, ImageMagick as fallback (TIFF, HEIF, AVIF, JPEG XL, RAW).</summary>
    WindowsOrMagick,

    /// <summary>Windows Imaging Component only (JPEG XR).</summary>
    Windows,

    /// <summary>ImageMagick (PSD, EXR, JPEG 2000, SVG …).</summary>
    Magick
}

/// <summary>Groups of the file-type list (settings, setup).</summary>
public enum FormatGroup
{
    Common,
    Camera,
    Design,
    Hdr,
    Alternative,
    Other
}

/// <summary>An image type PICTUREit can open.</summary>
public sealed record ImageFormatInfo(string Id, string Name, FormatGroup Group, DecoderSource Source, bool Recommended, params string[] Extensions)
{
    public string PrimaryExtension => Extensions[0];
}

/// <summary>File types PICTUREit opens and writes.</summary>
public static class SupportedFormats
{
    public static readonly IReadOnlyList<ImageFormatInfo> All =
    [
        new("jpeg", "JPEG", FormatGroup.Common, DecoderSource.Builtin, true, ".jpg", ".jpeg", ".jpe", ".jfif"),
        new("png", "PNG", FormatGroup.Common, DecoderSource.Builtin, true, ".png", ".apng"),
        new("gif", "GIF", FormatGroup.Common, DecoderSource.Builtin, true, ".gif"),
        new("webp", "WebP", FormatGroup.Common, DecoderSource.Builtin, true, ".webp"),
        new("bmp", "BMP", FormatGroup.Common, DecoderSource.Builtin, true, ".bmp", ".dib"),
        new("ico", "ICO", FormatGroup.Common, DecoderSource.Builtin, true, ".ico"),
        new("tiff", "TIFF", FormatGroup.Common, DecoderSource.WindowsOrMagick, true, ".tif", ".tiff"),
        new("heif", "HEIF / HEIC", FormatGroup.Common, DecoderSource.WindowsOrMagick, true, ".heic", ".heif", ".hif"),
        new("avif", "AVIF", FormatGroup.Common, DecoderSource.WindowsOrMagick, true, ".avif"),
        new("jxl", "JPEG XL", FormatGroup.Common, DecoderSource.WindowsOrMagick, true, ".jxl"),
        new("jxr", "JPEG XR", FormatGroup.Common, DecoderSource.Windows, false, ".jxr", ".wdp", ".hdp"),
        new("wbmp", "WBMP", FormatGroup.Other, DecoderSource.Builtin, false, ".wbmp"),
        new("raw", "Camera RAW", FormatGroup.Camera, DecoderSource.WindowsOrMagick, true,
            ".dng", ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".srf", ".sr2", ".orf", ".rw2", ".raf", ".srw", ".pef", ".erf",
            ".kdc", ".dcr", ".3fr", ".mrw", ".mef", ".mos", ".iiq", ".x3f", ".rwl"),
        new("psd", "Photoshop (PSD, PSB)", FormatGroup.Design, DecoderSource.Magick, false, ".psd", ".psb"),
        new("xcf", "GIMP (XCF)", FormatGroup.Design, DecoderSource.Magick, false, ".xcf"),
        new("svg", "SVG", FormatGroup.Design, DecoderSource.Magick, false, ".svg", ".svgz"),
        new("jp2", "JPEG 2000", FormatGroup.Design, DecoderSource.Magick, false, ".jp2", ".j2k", ".j2c", ".jpf", ".jpx", ".jpm"),
        new("exr", "OpenEXR", FormatGroup.Hdr, DecoderSource.Magick, false, ".exr"),
        new("hdr", "Radiance HDR", FormatGroup.Hdr, DecoderSource.Own, false, ".hdr", ".rgbe"),
        new("pfm", "Portable Float Map", FormatGroup.Hdr, DecoderSource.Own, false, ".pfm"),
        new("dds", "DirectDraw Surface (DDS)", FormatGroup.Alternative, DecoderSource.Own, false, ".dds"),
        new("ktx", "Khronos Texture (KTX, KTX2)", FormatGroup.Alternative, DecoderSource.Own, false, ".ktx", ".ktx2"),
        new("tga", "Targa (TGA)", FormatGroup.Alternative, DecoderSource.Own, false, ".tga", ".tpic", ".vda", ".icb", ".vst"),
        new("qoi", "QOI", FormatGroup.Alternative, DecoderSource.Own, false, ".qoi"),
        new("pcx", "PCX", FormatGroup.Alternative, DecoderSource.Own, false, ".pcx"),
        new("pnm", "Netpbm (PBM, PGM, PPM, PAM)", FormatGroup.Alternative, DecoderSource.Own, false, ".pbm", ".pgm", ".ppm", ".pnm", ".pam"),
        new("sgi", "SGI", FormatGroup.Alternative, DecoderSource.Own, false, ".sgi", ".rgb", ".rgba", ".bw"),
        new("icns", "Apple Icon (ICNS)", FormatGroup.Other, DecoderSource.Magick, false, ".icns"),
        new("cur", "Cursor (CUR)", FormatGroup.Other, DecoderSource.Magick, false, ".cur"),
        new("mng", "MNG / JNG", FormatGroup.Other, DecoderSource.Magick, false, ".mng", ".jng"),
        new("dicom", "DICOM", FormatGroup.Other, DecoderSource.Magick, false, ".dcm", ".dicom"),
        new("fits", "FITS", FormatGroup.Other, DecoderSource.Magick, false, ".fits", ".fit", ".fts"),
        new("dpx", "DPX / Cineon", FormatGroup.Other, DecoderSource.Magick, false, ".dpx", ".cin"),
        new("xpm", "X11 (XBM, XPM, XWD)", FormatGroup.Other, DecoderSource.Magick, false, ".xbm", ".xpm", ".xwd"),
        new("pict", "Apple PICT", FormatGroup.Other, DecoderSource.Magick, false, ".pict", ".pct"),
        new("ras", "Sun Raster", FormatGroup.Other, DecoderSource.Magick, false, ".ras", ".sun"),
        new("wmf", "Windows Metafile (WMF, EMF)", FormatGroup.Other, DecoderSource.Magick, false, ".wmf", ".emf"),
        new("miff", "ImageMagick (MIFF)", FormatGroup.Other, DecoderSource.Magick, false, ".miff")
    ];

    private static readonly Dictionary<string, ImageFormatInfo> ByExtension = All
        .SelectMany(f => f.Extensions.Select(e => (e, f)))
        .ToDictionary(x => x.e, x => x.f, StringComparer.OrdinalIgnoreCase);

    public static ImageFormatInfo? Find(string pathOrExtension)
    {
        var ext = pathOrExtension.StartsWith('.') ? pathOrExtension : Path.GetExtension(pathOrExtension);
        return ByExtension.GetValueOrDefault(ext);
    }

    /// <summary>All extensions (for open dialogs).</summary>
    public static IEnumerable<string> AllExtensions => ByExtension.Keys;

    /// <summary>Extensions with a decoder available on this system.</summary>
    public static IEnumerable<string> AvailableExtensions => ByExtension.Where(p => IsAvailable(p.Value)).Select(p => p.Key);

    public static bool IsAvailable(ImageFormatInfo format) => format.Source switch
    {
        DecoderSource.Builtin or DecoderSource.Own => true,
        DecoderSource.Windows => ImageDecoder.External is not null,
        DecoderSource.WindowsOrMagick => ImageDecoder.External is not null || ImageDecoder.Fallback is not null,
        _ => ImageDecoder.Fallback is not null
    };

    /// <summary>True when the extension can be shown.</summary>
    public static bool IsImage(string path) => Find(path) is { } f && IsAvailable(f);

    public static bool IsKnownExtension(string extension) => ByExtension.ContainsKey(extension);

    /// <summary>Formats "Save" can write back in place.</summary>
    public static OutputFormat? Writable(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" or ".jpe" or ".jfif" => OutputFormat.Jpeg,
        ".png" => OutputFormat.Png,
        ".webp" => OutputFormat.Webp,
        ".bmp" or ".dib" => OutputFormat.Bmp,
        _ => null
    };

    public static string Extension(OutputFormat format) => format switch
    {
        OutputFormat.Jpeg => ".jpg",
        OutputFormat.Png => ".png",
        OutputFormat.Webp => ".webp",
        _ => ".bmp"
    };

    public static OutputFormat? FromExtension(string extension) => Writable("x" + extension);

    public static bool IsJpeg(string path) => Writable(path) == OutputFormat.Jpeg;

    /// <summary>Display name of a file type ("JPEG", "PNG", "TIFF" …).</summary>
    public static string TypeName(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        return ext switch
        {
            "JPG" or "JPEG" or "JPE" or "JFIF" => "JPEG",
            "TIF" or "TIFF" => "TIFF",
            "HEIC" or "HEIF" or "HIF" => "HEIF",
            "JXR" or "WDP" or "HDP" => "JPEG XR",
            "JXL" => "JPEG XL",
            "DIB" => "BMP",
            "J2K" or "JP2" or "JPF" or "JPX" or "JPM" or "J2C" => "JPEG 2000",
            _ => ext
        };
    }
}
