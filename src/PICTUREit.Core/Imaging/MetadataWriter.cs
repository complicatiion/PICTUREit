using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace PICTUREit.Core.Imaging;

/// <summary>
/// Carries EXIF/XMP from the original into a newly encoded file (Skia's encoders write none) and patches the EXIF
/// orientation – also in place for lossless JPEG rotation.
/// </summary>
public static class MetadataWriter
{
    private static readonly byte[] ExifHeader = "Exif\0\0"u8.ToArray();
    private static readonly byte[] XmpHeader = "http://ns.adobe.com/xap/1.0/\0"u8.ToArray();

    /// <summary>
    /// EXIF of the original adjusted for a re-encoded image: orientation = 1 (pixels are already upright), pixel dimensions
    /// updated, embedded thumbnail (IFD1) dropped because it would show the old picture.
    /// </summary>
    public static byte[]? PrepareExif(byte[]? tiff, int width, int height)
    {
        if (tiff is null)
        {
            return null;
        }

        var copy = (byte[])tiff.Clone();
        var reader = new TiffReader(copy);
        if (!reader.Valid)
        {
            return null;
        }

        var ifd0 = reader.ReadIfd(reader.FirstIfdOffset);
        if (ifd0.TryGetValue(0x0112, out var orientation) && orientation.Type == 3)
        {
            reader.W16(orientation.ValueOffset, 1);
        }

        // Drop IFD1 (thumbnail) – only the link, the bytes stay unreferenced.
        var next = reader.NextIfdField(reader.FirstIfdOffset);
        if (next + 4 <= copy.Length)
        {
            reader.W32(next, 0);
        }

        if (ifd0.TryGetValue(0x8769, out var exifPointer))
        {
            var exif = reader.ReadIfd((int)reader.Integer(exifPointer));
            PatchDimension(reader, exif, 0xA002, width);
            PatchDimension(reader, exif, 0xA003, height);
        }

        return copy;
    }

    private static void PatchDimension(TiffReader reader, Dictionary<int, TiffEntry> ifd, int tag, int value)
    {
        if (!ifd.TryGetValue(tag, out var e))
        {
            return;
        }

        if (e.Type == 3 && value <= ushort.MaxValue)
        {
            reader.W16(e.ValueOffset, (ushort)value);
        }
        else if (e.Type == 4)
        {
            reader.W32(e.ValueOffset, (uint)value);
        }
    }

    /// <summary>Adds EXIF (and for JPEG XMP) to an encoded file. Unsupported formats are returned unchanged.</summary>
    public static byte[] Embed(byte[] encoded, OutputFormat format, byte[]? exifTiff, byte[]? xmp)
    {
        try
        {
            return format switch
            {
                OutputFormat.Jpeg => EmbedJpeg(encoded, exifTiff, xmp),
                OutputFormat.Png => exifTiff is null ? encoded : EmbedPng(encoded, exifTiff),
                _ => encoded
            };
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("MetadataWriter:86", caught);
            return encoded;
        }
    }

    private static byte[] EmbedJpeg(byte[] jpeg, byte[]? exif, byte[]? xmp)
    {
        if (exif is null && xmp is null)
        {
            return jpeg;
        }

        // Insert after SOI and an existing JFIF APP0; remove EXIF/XMP the encoder may have written itself.
        var segments = ImageMetadata.JpegSegments(jpeg);
        var insertAt = 2;
        var skip = new List<(int Start, int End)>();
        foreach (var (marker, offset, length) in segments)
        {
            var start = offset - 4;
            var end = offset + length;
            var payload = jpeg.AsSpan(offset, length);
            if (marker == 0xE0 && insertAt == start)
            {
                insertAt = end;
            }
            else if (marker == 0xE1 && (payload.StartsWith(ExifHeader) || payload.StartsWith(XmpHeader)))
            {
                skip.Add((start, end));
            }
            else if (marker == 0xDA)
            {
                break;
            }
        }

        using var output = new MemoryStream(jpeg.Length + (exif?.Length ?? 0) + (xmp?.Length ?? 0) + 64);
        void Copy(int from, int to)
        {
            var pos = from;
            foreach (var (s, e) in skip.Where(r => r.Start >= from && r.End <= to).OrderBy(r => r.Start))
            {
                output.Write(jpeg, pos, s - pos);
                pos = e;
            }

            output.Write(jpeg, pos, to - pos);
        }

        Copy(0, insertAt);
        if (exif is not null && exif.Length + ExifHeader.Length + 2 <= ushort.MaxValue)
        {
            WriteSegment(output, 0xE1, ExifHeader, exif);
        }

        if (xmp is not null && xmp.Length + XmpHeader.Length + 2 <= ushort.MaxValue)
        {
            WriteSegment(output, 0xE1, XmpHeader, xmp);
        }

        Copy(insertAt, jpeg.Length);
        return output.ToArray();
    }

    private static void WriteSegment(Stream output, byte marker, byte[] header, byte[] payload)
    {
        Span<byte> head = stackalloc byte[4];
        head[0] = 0xFF;
        head[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(head[2..], (ushort)(header.Length + payload.Length + 2));
        output.Write(head);
        output.Write(header);
        output.Write(payload);
    }

    private static byte[] EmbedPng(byte[] png, byte[] exif)
    {
        // Insert eXIf before the first IDAT chunk.
        var pos = 8;
        while (pos + 12 <= png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos));
            var type = Encoding.ASCII.GetString(png, pos + 4, 4);
            if (type == "IDAT")
            {
                break;
            }

            pos += 12 + length;
        }

        using var output = new MemoryStream(png.Length + exif.Length + 12);
        output.Write(png, 0, pos);
        var chunk = new byte[12 + exif.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint)exif.Length);
        "eXIf"u8.CopyTo(chunk.AsSpan(4));
        exif.CopyTo(chunk, 8);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + exif.Length), Crc32(chunk.AsSpan(4, 4 + exif.Length)));
        output.Write(chunk);
        output.Write(png, pos, png.Length - pos);
        return output.ToArray();
    }

    /// <summary>
    /// Lossless JPEG rotation: returns the file with a new EXIF orientation (adds a minimal EXIF block if there is none).
    /// The compressed image data is not touched.
    /// </summary>
    public static byte[] SetJpegOrientation(byte[] jpeg, int exifOrientation)
    {
        foreach (var (marker, offset, length) in ImageMetadata.JpegSegments(jpeg))
        {
            if (marker == 0xDA)
            {
                break;
            }

            if (marker != 0xE1 || !jpeg.AsSpan(offset, length).StartsWith(ExifHeader))
            {
                continue;
            }

            var tiffStart = offset + ExifHeader.Length;
            var tiff = jpeg.AsSpan(tiffStart, length - ExifHeader.Length).ToArray();
            var reader = new TiffReader(tiff);
            if (!reader.Valid)
            {
                break;
            }

            var ifd0 = reader.ReadIfd(reader.FirstIfdOffset);
            if (ifd0.TryGetValue(0x0112, out var entry) && entry.Type == 3)
            {
                var result = (byte[])jpeg.Clone();
                var patcher = new TiffReader(result.AsSpan(tiffStart, tiff.Length).ToArray());
                patcher.W16(entry.ValueOffset, (ushort)exifOrientation);
                patcher.Data.CopyTo(result, tiffStart);
                return result;
            }

            // EXIF without an orientation tag: rebuild IFD0 with the tag added.
            var rebuilt = AddOrientationTag(reader, exifOrientation);
            if (rebuilt is not null)
            {
                return ReplaceSegment(jpeg, offset - 4, offset + length, rebuilt);
            }

            break;
        }

        // No EXIF at all: insert a minimal block.
        return EmbedJpeg(jpeg, MinimalExif(exifOrientation), null);
    }

    private static byte[] ReplaceSegment(byte[] jpeg, int start, int end, byte[] tiff)
    {
        using var output = new MemoryStream(jpeg.Length + 32);
        output.Write(jpeg, 0, start);
        WriteSegment(output, 0xE1, ExifHeader, tiff);
        output.Write(jpeg, end, jpeg.Length - end);
        return output.ToArray();
    }

    /// <summary>Copies the TIFF block, appends a new IFD0 with the orientation tag (old IFD0 stays as unreferenced bytes).</summary>
    private static byte[]? AddOrientationTag(TiffReader reader, int orientation)
    {
        var data = reader.Data;
        var ifdOffset = reader.FirstIfdOffset;
        int count = reader.U16(ifdOffset);
        var entries = new List<byte[]>();
        for (var i = 0; i < count; i++)
        {
            entries.Add(data.AsSpan(ifdOffset + 2 + i * 12, 12).ToArray());
        }

        var next = reader.U32(reader.NextIfdField(ifdOffset));
        var newOffset = (data.Length + 1) & ~1;
        var result = new byte[newOffset + 2 + (count + 1) * 12 + 4];
        data.CopyTo(result, 0);
        var writer = new TiffReader(result);
        var tagEntry = new byte[12];
        // Build the orientation entry in the file's byte order.
        void Put16(byte[] b, int o, ushort v)
        {
            if (reader.LittleEndian) BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o), v);
            else BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(o), v);
        }

        void Put32(byte[] b, int o, uint v)
        {
            if (reader.LittleEndian) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), v);
            else BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(o), v);
        }

        Put16(tagEntry, 0, 0x0112);
        Put16(tagEntry, 2, 3);
        Put32(tagEntry, 4, 1);
        Put16(tagEntry, 8, (ushort)orientation);
        entries.Add(tagEntry);
        entries.Sort((a, b) => (reader.LittleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(a) : BinaryPrimitives.ReadUInt16BigEndian(a))
            .CompareTo(reader.LittleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(b) : BinaryPrimitives.ReadUInt16BigEndian(b)));
        writer.W16(newOffset, (ushort)entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            entries[i].CopyTo(result, newOffset + 2 + i * 12);
        }

        writer.W32(newOffset + 2 + entries.Count * 12, next);
        writer.W32(4, (uint)newOffset);
        return result.Length + ExifHeader.Length + 2 <= ushort.MaxValue ? result : null;
    }

    /// <summary>TIFF block with only IFD0 → Orientation (big-endian).</summary>
    internal static byte[] MinimalExif(int orientation)
    {
        var b = new byte[8 + 2 + 12 + 4];
        "MM\0*"u8.CopyTo(b);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(10), 0x0112);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(12), 3);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(18), (ushort)orientation);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(22), 0);
        return b;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var x in data)
        {
            crc ^= x;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }

    internal static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data);
        }

        return output.ToArray();
    }
}
