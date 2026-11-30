using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace PICTUREit.Core.Imaging;

/// <summary>Raw metadata blocks of a file (EXIF TIFF, ICC profile, XMP) and the parsed camera data.</summary>
public sealed class ImageMetadata
{
    /// <summary>TIFF block of the EXIF data (without the "Exif\0\0" prefix).</summary>
    public byte[]? Exif { get; init; }

    public byte[]? Icc { get; init; }

    /// <summary>XMP packet (JPEG APP1) – carried over when saving a JPEG.</summary>
    public byte[]? Xmp { get; init; }

    public ExifData? ExifData { get; init; }

    public string? IccDescription { get; init; }

    public static readonly ImageMetadata Empty = new();

    private static readonly byte[] ExifHeader = "Exif\0\0"u8.ToArray();
    private static readonly byte[] XmpHeader = "http://ns.adobe.com/xap/1.0/\0"u8.ToArray();
    private static readonly byte[] IccHeader = "ICC_PROFILE\0"u8.ToArray();

    public static ImageMetadata Read(ReadOnlySpan<byte> file)
    {
        try
        {
            if (file.Length > 4 && file[0] == 0xFF && file[1] == 0xD8)
            {
                return FromJpeg(file);
            }

            if (file.Length > 8 && file[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            {
                return FromPng(file);
            }

            if (file.Length > 12 && file[..4].SequenceEqual("RIFF"u8) && file.Slice(8, 4).SequenceEqual("WEBP"u8))
            {
                return FromWebp(file);
            }

            if (file.Length > 8 && ((file[0] == 'I' && file[1] == 'I') || (file[0] == 'M' && file[1] == 'M')))
            {
                // TIFF and TIFF-based RAW files: the file itself is the EXIF structure.
                var tiff = file.ToArray();
                return Build(tiff, null, null);
            }
        }
        catch (Exception caught)
        {
            // Damaged metadata never prevents showing the image.
            PICTUREit.Core.Diagnostics.Log.Debug("ImageMetadata:54", caught);
        }

        return Empty;
    }

    private static ImageMetadata Build(byte[]? exif, byte[]? icc, byte[]? xmp) => new()
    {
        Exif = exif,
        Icc = icc,
        Xmp = xmp,
        ExifData = exif is null ? null : ExifData.Parse(exif),
        IccDescription = icc is null ? null : IccProfile.Description(icc)
    };

    /// <summary>JPEG segments up to the image data (marker, payload offset, payload length).</summary>
    internal static List<(byte Marker, int Offset, int Length)> JpegSegments(ReadOnlySpan<byte> file)
    {
        var list = new List<(byte, int, int)>();
        var pos = 2;
        while (pos + 4 <= file.Length)
        {
            if (file[pos] != 0xFF)
            {
                break;
            }

            var marker = file[pos + 1];
            if (marker == 0xFF)
            {
                pos++;
                continue;
            }

            if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7)
            {
                pos += 2;
                continue;
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(file[(pos + 2)..]);
            if (length < 2 || pos + 2 + length > file.Length)
            {
                break;
            }

            list.Add((marker, pos + 4, length - 2));
            if (marker is 0xDA or 0xD9)
            {
                break;
            }

            pos += 2 + length;
        }

        return list;
    }

    private static ImageMetadata FromJpeg(ReadOnlySpan<byte> file)
    {
        byte[]? exif = null;
        byte[]? xmp = null;
        var iccParts = new SortedDictionary<int, byte[]>();
        foreach (var (marker, offset, length) in JpegSegments(file))
        {
            var payload = file.Slice(offset, length);
            if (marker == 0xE1 && exif is null && payload.StartsWith(ExifHeader))
            {
                exif = payload[ExifHeader.Length..].ToArray();
            }
            else if (marker == 0xE1 && xmp is null && payload.StartsWith(XmpHeader))
            {
                xmp = payload[XmpHeader.Length..].ToArray();
            }
            else if (marker == 0xE2 && payload.StartsWith(IccHeader) && payload.Length > IccHeader.Length + 2)
            {
                iccParts[payload[IccHeader.Length]] = payload[(IccHeader.Length + 2)..].ToArray();
            }
        }

        var icc = iccParts.Count == 0 ? null : iccParts.Values.SelectMany(b => b).ToArray();
        return Build(exif, icc, xmp);
    }

    private static ImageMetadata FromPng(ReadOnlySpan<byte> file)
    {
        byte[]? exif = null;
        byte[]? icc = null;
        var pos = 8;
        while (pos + 12 <= file.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(file[pos..]);
            if (length < 0 || pos + 12 + length > file.Length)
            {
                break;
            }

            var type = Encoding.ASCII.GetString(file.Slice(pos + 4, 4));
            var data = file.Slice(pos + 8, length);
            if (type == "eXIf")
            {
                exif = data.StartsWith(ExifHeader) ? data[ExifHeader.Length..].ToArray() : data.ToArray();
            }
            else if (type == "iCCP")
            {
                var zero = data.IndexOf((byte)0);
                if (zero > 0 && zero + 2 < data.Length)
                {
                    icc = Inflate(data[(zero + 2)..]);
                }
            }
            else if (type is "IDAT" or "IEND")
            {
                break;
            }

            pos += 12 + length;
        }

        return Build(exif, icc, null);
    }

    private static ImageMetadata FromWebp(ReadOnlySpan<byte> file)
    {
        byte[]? exif = null;
        byte[]? icc = null;
        var pos = 12;
        while (pos + 8 <= file.Length)
        {
            var type = Encoding.ASCII.GetString(file.Slice(pos, 4));
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(file[(pos + 4)..]);
            if (length < 0 || pos + 8 + length > file.Length)
            {
                break;
            }

            var data = file.Slice(pos + 8, length);
            if (type == "EXIF")
            {
                exif = data.StartsWith(ExifHeader) ? data[ExifHeader.Length..].ToArray() : data.ToArray();
            }
            else if (type == "ICCP")
            {
                icc = data.ToArray();
            }

            pos += 8 + length + (length & 1);
        }

        return Build(exif, icc, null);
    }

    private static byte[]? Inflate(ReadOnlySpan<byte> zlib)
    {
        try
        {
            using var input = new MemoryStream(zlib.ToArray());
            using var z = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            z.CopyTo(output);
            return output.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}

/// <summary>Reads the human-readable name of an ICC profile ("sRGB IEC61966-2.1", "Display P3" …).</summary>
public static class IccProfile
{
    public static string? Description(ReadOnlySpan<byte> icc)
    {
        try
        {
            if (icc.Length < 132)
            {
                return null;
            }

            var count = (int)BinaryPrimitives.ReadUInt32BigEndian(icc[128..]);
            for (var i = 0; i < count && 132 + i * 12 + 12 <= icc.Length; i++)
            {
                var entry = icc.Slice(132 + i * 12, 12);
                if (!entry[..4].SequenceEqual("desc"u8))
                {
                    continue;
                }

                var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
                var size = (int)BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
                if (offset < 0 || offset + size > icc.Length || size < 12)
                {
                    return null;
                }

                var tag = icc.Slice(offset, size);
                if (tag[..4].SequenceEqual("desc"u8))
                {
                    var length = (int)BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
                    length = Math.Min(length, tag.Length - 12);
                    return Encoding.ASCII.GetString(tag.Slice(12, Math.Max(0, length))).TrimEnd('\0', ' ');
                }

                if (tag[..4].SequenceEqual("mluc"u8) && tag.Length >= 28)
                {
                    var records = (int)BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
                    if (records < 1)
                    {
                        return null;
                    }

                    var length = (int)BinaryPrimitives.ReadUInt32BigEndian(tag[20..]);
                    var start = (int)BinaryPrimitives.ReadUInt32BigEndian(tag[24..]);
                    if (start + length > tag.Length)
                    {
                        return null;
                    }

                    return Encoding.BigEndianUnicode.GetString(tag.Slice(start, length)).TrimEnd('\0', ' ');
                }
            }
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("ImageMetadata:280", caught);
        }

        return null;
    }
}
