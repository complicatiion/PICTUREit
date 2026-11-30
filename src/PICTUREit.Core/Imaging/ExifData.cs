using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace PICTUREit.Core.Imaging;

/// <summary>Camera data for the info panel (read from the EXIF TIFF block).</summary>
public sealed class ExifData
{
    public int? Orientation { get; init; }
    public string? Make { get; init; }
    public string? Model { get; init; }
    public string? LensModel { get; init; }
    public string? Software { get; init; }
    public DateTime? DateTaken { get; init; }
    public double? ExposureTime { get; init; }
    public double? FNumber { get; init; }
    public int? Iso { get; init; }
    public double? FocalLength { get; init; }
    public int? FocalLength35 { get; init; }
    public double? ExposureBias { get; init; }
    public bool? Flash { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public double? Altitude { get; init; }

    public string? Camera
    {
        get
        {
            var make = Make?.Trim();
            var model = Model?.Trim();
            if (string.IsNullOrEmpty(model))
            {
                return string.IsNullOrEmpty(make) ? null : make;
            }

            return string.IsNullOrEmpty(make) || model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? model : $"{make} {model}";
        }
    }

    public string? ExposureText => ExposureTime is not { } t || t <= 0
        ? null
        : t >= 1 ? t.ToString("0.#", CultureInfo.InvariantCulture) + " s" : "1/" + Math.Round(1 / t).ToString(CultureInfo.InvariantCulture) + " s";

    public string? ApertureText => FNumber is { } f && f > 0 ? "f/" + f.ToString("0.#", CultureInfo.InvariantCulture) : null;

    public string? FocalText => FocalLength is { } f && f > 0
        ? f.ToString("0.#", CultureInfo.InvariantCulture) + " mm" + (FocalLength35 is { } e && e > 0 ? $" (≙ {e} mm)" : "")
        : null;

    public bool HasCameraData => Camera is not null || ExposureTime is not null || FNumber is not null || Iso is not null;

    /// <summary>Parses a TIFF block (the payload after "Exif\0\0" or a PNG eXIf chunk).</summary>
    public static ExifData? Parse(ReadOnlySpan<byte> tiff)
    {
        try
        {
            var reader = new TiffReader(tiff.ToArray());
            if (!reader.Valid)
            {
                return null;
            }

            var ifd0 = reader.ReadIfd(reader.FirstIfdOffset);
            Dictionary<int, TiffEntry>? exif = null;
            Dictionary<int, TiffEntry>? gps = null;
            if (ifd0.TryGetValue(0x8769, out var exifPointer))
            {
                exif = reader.ReadIfd((int)reader.Integer(exifPointer));
            }

            if (ifd0.TryGetValue(0x8825, out var gpsPointer))
            {
                gps = reader.ReadIfd((int)reader.Integer(gpsPointer));
            }

            exif ??= new Dictionary<int, TiffEntry>();
            string? Text(Dictionary<int, TiffEntry> ifd, int tag) => ifd.TryGetValue(tag, out var e) ? reader.Ascii(e) : null;
            double? Rational(Dictionary<int, TiffEntry> ifd, int tag) => ifd.TryGetValue(tag, out var e) ? reader.Rational(e, 0) : null;
            int? Int(Dictionary<int, TiffEntry> ifd, int tag) => ifd.TryGetValue(tag, out var e) ? (int)reader.Integer(e) : null;

            DateTime? date = null;
            var dateText = Text(exif, 0x9003) ?? Text(exif, 0x9004) ?? Text(ifd0, 0x0132);
            if (dateText is not null && DateTime.TryParseExact(dateText.Trim('\0', ' '), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                date = parsed;
            }

            double? Coordinate(int valueTag, int refTag, char negative)
            {
                if (gps is null || !gps.TryGetValue(valueTag, out var entry) || entry.Count < 3)
                {
                    return null;
                }

                var deg = reader.Rational(entry, 0) ?? 0;
                var min = reader.Rational(entry, 1) ?? 0;
                var sec = reader.Rational(entry, 2) ?? 0;
                var value = deg + min / 60 + sec / 3600;
                var reference = Text(gps, refTag);
                return reference is not null && reference.StartsWith(negative) ? -value : value;
            }

            double? altitude = null;
            if (gps is not null && Rational(gps, 6) is { } alt)
            {
                altitude = gps.TryGetValue(5, out var altRef) && reader.Integer(altRef) == 1 ? -alt : alt;
            }

            return new ExifData
            {
                Orientation = Int(ifd0, 0x0112),
                Make = Clean(Text(ifd0, 0x010F)),
                Model = Clean(Text(ifd0, 0x0110)),
                Software = Clean(Text(ifd0, 0x0131)),
                LensModel = Clean(Text(exif, 0xA434)),
                DateTaken = date,
                ExposureTime = Rational(exif, 0x829A),
                FNumber = Rational(exif, 0x829D),
                Iso = Int(exif, 0x8827),
                FocalLength = Rational(exif, 0x920A),
                FocalLength35 = Int(exif, 0xA405),
                ExposureBias = exif.TryGetValue(0x9204, out var bias) ? reader.Rational(bias, 0) : null,
                Flash = exif.TryGetValue(0x9209, out var flash) ? (reader.Integer(flash) & 1) == 1 : null,
                Latitude = Coordinate(2, 1, 'S'),
                Longitude = Coordinate(4, 3, 'W'),
                Altitude = altitude
            };
        }
        catch (Exception caught)
        {
            PICTUREit.Core.Diagnostics.Log.Debug("ExifData:131", caught);
            return null;
        }
    }

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim('\0', ' ');
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}

internal readonly record struct TiffEntry(int Tag, int Type, int Count, int ValueOffset, int EntryOffset);

/// <summary>Minimal TIFF/EXIF IFD reader and patcher (both byte orders).</summary>
internal sealed class TiffReader
{
    private readonly byte[] _data;

    public bool Valid { get; }
    public bool LittleEndian { get; }
    public int FirstIfdOffset { get; }

    public byte[] Data => _data;

    public TiffReader(byte[] data)
    {
        _data = data;
        if (data.Length < 8)
        {
            return;
        }

        if (data[0] == 'I' && data[1] == 'I')
        {
            LittleEndian = true;
        }
        else if (!(data[0] == 'M' && data[1] == 'M'))
        {
            return;
        }

        if (U16(2) != 42)
        {
            return;
        }

        FirstIfdOffset = (int)U32(4);
        Valid = FirstIfdOffset >= 8 && FirstIfdOffset < data.Length;
    }

    public ushort U16(int offset) => LittleEndian
        ? BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(offset))
        : BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(offset));

    public uint U32(int offset) => LittleEndian
        ? BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(offset))
        : BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(offset));

    public void W16(int offset, ushort value)
    {
        if (LittleEndian)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(_data.AsSpan(offset), value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(_data.AsSpan(offset), value);
        }
    }

    public void W32(int offset, uint value)
    {
        if (LittleEndian)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(_data.AsSpan(offset), value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(_data.AsSpan(offset), value);
        }
    }

    private static int TypeSize(int type) => type switch
    {
        1 or 2 or 6 or 7 => 1,
        3 or 8 => 2,
        4 or 9 or 11 => 4,
        5 or 10 or 12 => 8,
        _ => 1
    };

    public Dictionary<int, TiffEntry> ReadIfd(int offset)
    {
        var result = new Dictionary<int, TiffEntry>();
        if (offset < 8 || offset + 2 > _data.Length)
        {
            return result;
        }

        int count = U16(offset);
        for (var i = 0; i < count; i++)
        {
            var e = offset + 2 + i * 12;
            if (e + 12 > _data.Length)
            {
                break;
            }

            int tag = U16(e);
            int type = U16(e + 2);
            var n = (int)Math.Min(U32(e + 4), int.MaxValue);
            var size = (long)TypeSize(type) * n;
            var valueOffset = size <= 4 ? e + 8 : (int)U32(e + 8);
            if (valueOffset < 0 || valueOffset + size > _data.Length)
            {
                continue;
            }

            result.TryAdd(tag, new TiffEntry(tag, type, n, valueOffset, e));
        }

        return result;
    }

    /// <summary>Offset of the "next IFD" field of the IFD at <paramref name="offset"/>.</summary>
    public int NextIfdField(int offset) => offset + 2 + U16(offset) * 12;

    public long Integer(TiffEntry e, int index = 0) => e.Type switch
    {
        1 or 7 => _data[e.ValueOffset + index],
        6 => (sbyte)_data[e.ValueOffset + index],
        3 => U16(e.ValueOffset + index * 2),
        8 => (short)U16(e.ValueOffset + index * 2),
        4 => U32(e.ValueOffset + index * 4),
        9 => (int)U32(e.ValueOffset + index * 4),
        _ => 0
    };

    public double? Rational(TiffEntry e, int index)
    {
        if (index >= e.Count)
        {
            return null;
        }

        if (e.Type is 3 or 4 or 8 or 9)
        {
            return Integer(e, index);
        }

        if (e.Type is not (5 or 10))
        {
            return null;
        }

        var o = e.ValueOffset + index * 8;
        double num = e.Type == 5 ? U32(o) : (int)U32(o);
        double den = e.Type == 5 ? U32(o + 4) : (int)U32(o + 4);
        return den == 0 ? null : num / den;
    }

    public string? Ascii(TiffEntry e)
    {
        if (e.Type is not (2 or 7 or 1) || e.Count <= 0)
        {
            return null;
        }

        var span = _data.AsSpan(e.ValueOffset, e.Count);
        var end = span.IndexOf((byte)0);
        if (end >= 0)
        {
            span = span[..end];
        }

        return Encoding.UTF8.GetString(span);
    }
}
