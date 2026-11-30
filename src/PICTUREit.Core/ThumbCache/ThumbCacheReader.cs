using System.Buffers.Binary;
using System.Text;

namespace PICTUREit.Core.ThumbCache;

/// <summary>One thumbnail found in a cache file.</summary>
public sealed record ThumbEntry
{
    /// <summary>Position in the file (entry number).</summary>
    public required int Number { get; init; }

    /// <summary>Cache hash (thumbcache) or stream name (Thumbs.db).</summary>
    public required string Id { get; init; }

    /// <summary>Original file name (Thumbs.db catalog), when known.</summary>
    public string? FileName { get; init; }

    /// <summary>Last modification of the original file (Thumbs.db catalog).</summary>
    public DateTime? Modified { get; init; }

    public long Offset { get; init; }

    public int EntrySize { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>"JPEG", "PNG", "BMP" or "?".</summary>
    public required string DataFormat { get; init; }

    /// <summary>The embedded image (JPEG, PNG or BMP); empty for empty slots.</summary>
    public required byte[] Data { get; init; }

    /// <summary>Data checksum stored in the entry; <see cref="ChecksumOk"/> is null when not checked.</summary>
    public ulong? DataChecksum { get; init; }

    public bool? ChecksumOk { get; init; }

    public bool IsEmpty => Data.Length == 0;
}

public sealed record ThumbCacheFile(string Kind, string Version, IReadOnlyList<ThumbEntry> Entries);

/// <summary>
/// Clean-room readers for Windows thumbnail caches: thumbcache_*.db / iconcache_*.db (Windows Vista – 11, "CMMM" format)
/// and Thumbs.db (OLE compound file, Windows XP style and later network shares). Written from public format descriptions;
/// no code from other projects. Read-only.
/// </summary>
public static class ThumbCacheReader
{
    public static bool IsThumbCache(ReadOnlySpan<byte> data) => data.Length >= 24 && data.StartsWith("CMMM"u8);

    public static bool CanRead(string path, ReadOnlySpan<byte> head) =>
        IsThumbCache(head) || (CompoundFile.IsCompoundFile(head) && Path.GetFileName(path).Contains("thumbs", StringComparison.OrdinalIgnoreCase)) ||
        (CompoundFile.IsCompoundFile(head) && Path.GetExtension(path).Equals(".db", StringComparison.OrdinalIgnoreCase));

    public static ThumbCacheFile Read(string path)
    {
        var data = File.ReadAllBytes(path);
        if (IsThumbCache(data))
        {
            return ReadCmmm(data);
        }

        if (CompoundFile.IsCompoundFile(data))
        {
            return ReadThumbsDb(data);
        }

        throw new InvalidDataException("unknown cache format");
    }

    // ---------------- thumbcache_*.db ----------------

    private static ThumbCacheFile ReadCmmm(byte[] d)
    {
        var version = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4));
        var versionName = version switch
        {
            20 => "Windows Vista",
            21 => "Windows 7",
            30 => "Windows 8",
            31 => "Windows 8.1",
            32 => "Windows 10/11",
            _ => $"Version {version}"
        };
        var modern = version >= 30;
        var firstEntry = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(modern ? 16 : 12));
        if (firstEntry < 24 || firstEntry >= d.Length)
        {
            firstEntry = modern ? 28 : 24;
        }

        var entries = new List<ThumbEntry>();
        var pos = firstEntry;
        var number = 0;
        while (pos + 48 <= d.Length)
        {
            if (!d.AsSpan(pos).StartsWith("CMMM"u8))
            {
                // Corrupt or slack space: look for the next signature.
                var next = d.AsSpan(pos + 1).IndexOf("CMMM"u8);
                if (next < 0)
                {
                    break;
                }

                pos += 1 + next;
                continue;
            }

            var e = d.AsSpan(pos);
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[4..]);
            var hash = BinaryPrimitives.ReadUInt64LittleEndian(e[8..]);
            int idSize, padding, dataSize, width = 0, height = 0, header;
            ulong checksum;
            if (version == 20)
            {
                idSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[24..]);
                padding = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[28..]);
                dataSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[32..]);
                checksum = BinaryPrimitives.ReadUInt64LittleEndian(e[40..]);
                header = 56;
            }
            else if (!modern)
            {
                idSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[16..]);
                padding = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[20..]);
                dataSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[24..]);
                checksum = BinaryPrimitives.ReadUInt64LittleEndian(e[32..]);
                header = 48;
            }
            else
            {
                idSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[16..]);
                padding = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[20..]);
                dataSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[24..]);
                width = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[28..]);
                height = (int)BinaryPrimitives.ReadUInt32LittleEndian(e[32..]);
                checksum = BinaryPrimitives.ReadUInt64LittleEndian(e[40..]);
                header = 56;
            }

            if (size < header || pos + size > d.Length || idSize < 0 || padding < 0 || dataSize < 0 || header + idSize + padding + dataSize > size)
            {
                pos += 4;
                continue;
            }

            var id = idSize > 0 ? Encoding.Unicode.GetString(e.Slice(header, idSize)) : hash.ToString("x16");
            var dataStart = header + idSize + padding;
            var image = dataSize > 0 ? e.Slice(dataStart, dataSize).ToArray() : [];
            if (image.Length > 0 || idSize > 0)
            {
                entries.Add(new ThumbEntry
                {
                    Number = number,
                    Id = id,
                    Offset = pos,
                    EntrySize = size,
                    Width = width,
                    Height = height,
                    DataFormat = Detect(image),
                    Data = image,
                    DataChecksum = checksum,
                    ChecksumOk = image.Length > 0 && checksum != 0 && Crc64Ecma.Compute(image) == checksum ? true : null
                });
            }

            number++;
            pos += size;
        }

        return new ThumbCacheFile("thumbcache", versionName, entries);
    }

    // ---------------- Thumbs.db ----------------

    private static ThumbCacheFile ReadThumbsDb(byte[] d)
    {
        var cfb = new CompoundFile(d);
        var catalog = new Dictionary<int, (string Name, DateTime? Modified)>();
        var catalogEntry = cfb.Streams.FirstOrDefault(s => s.Name.Equals("Catalog", StringComparison.OrdinalIgnoreCase));
        var version = "Thumbs.db";
        if (catalogEntry is not null)
        {
            var c = cfb.ReadStream(catalogEntry);
            if (c.Length >= 16)
            {
                var headerSize = BinaryPrimitives.ReadUInt16LittleEndian(c);
                var catalogVersion = BinaryPrimitives.ReadUInt16LittleEndian(c.AsSpan(2));
                var count = BinaryPrimitives.ReadUInt32LittleEndian(c.AsSpan(4));
                version = $"Thumbs.db (Catalog v{catalogVersion})";
                var pos = (int)headerSize;
                for (var i = 0; i < count && pos + 16 <= c.Length; i++)
                {
                    var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(c.AsSpan(pos));
                    var index = (int)BinaryPrimitives.ReadUInt32LittleEndian(c.AsSpan(pos + 4));
                    var fileTime = BinaryPrimitives.ReadInt64LittleEndian(c.AsSpan(pos + 8));
                    var nameStart = pos + 16;
                    var nameEnd = nameStart;
                    while (nameEnd + 1 < c.Length && nameEnd < pos + size && (c[nameEnd] != 0 || c[nameEnd + 1] != 0))
                    {
                        nameEnd += 2;
                    }

                    var name = Encoding.Unicode.GetString(c, nameStart, nameEnd - nameStart);
                    DateTime? modified = null;
                    if (fileTime > 0)
                    {
                        try
                        {
                            modified = DateTime.FromFileTimeUtc(fileTime).ToLocalTime();
                        }
                        catch (ArgumentOutOfRangeException)
                        {
                        }
                    }

                    catalog[index] = (name, modified);
                    if (size <= 0)
                    {
                        break;
                    }

                    pos += size;
                }
            }
        }

        var entries = new List<ThumbEntry>();
        var number = 0;
        foreach (var stream in cfb.Streams.Where(s => !s.Name.Equals("Catalog", StringComparison.OrdinalIgnoreCase)))
        {
            var bytes = cfb.ReadStream(stream);
            var start = FindImage(bytes);
            var image = start >= 0 ? bytes[start..] : [];
            // XP streams are named with the catalog index written backwards ("21" = 12).
            int? index = int.TryParse(new string(stream.Name.Reverse().ToArray()), out var idx) ? idx : null;
            var info = index is { } k && catalog.TryGetValue(k, out var c) ? c : default;
            entries.Add(new ThumbEntry
            {
                Number = number++,
                Id = stream.Name,
                FileName = info.Name,
                Modified = info.Modified,
                EntrySize = (int)stream.Size,
                DataFormat = Detect(image),
                Data = image
            });
        }

        return new ThumbCacheFile("Thumbs.db", version, entries);
    }

    private static int FindImage(byte[] bytes)
    {
        ReadOnlySpan<byte> s = bytes;
        var jpeg = s.IndexOf((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);
        var png = s.IndexOf((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]);
        var candidates = new[] { jpeg, png }.Where(i => i >= 0).ToList();
        return candidates.Count > 0 ? candidates.Min() : -1;
    }

    private static string Detect(byte[] data)
    {
        if (data.Length < 4)
        {
            return data.Length == 0 ? "" : "?";
        }

        if (data[0] == 0xFF && data[1] == 0xD8)
        {
            return "JPEG";
        }

        if (data[0] == 0x89 && data[1] == 0x50)
        {
            return "PNG";
        }

        return data[0] == 'B' && data[1] == 'M' ? "BMP" : "?";
    }
}

/// <summary>CRC-64 (ECMA-182 polynomial, reflected, as used by the thumbnail cache data checksum).</summary>
internal static class Crc64Ecma
{
    private static readonly ulong[] Table = Build();

    private static ulong[] Build()
    {
        const ulong poly = 0xC96C5795D7870F42UL; // reflected 0x42F0E1EBA9EA3693
        var table = new ulong[256];
        for (ulong i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (c >> 1) ^ poly : c >> 1;
            }

            table[i] = c;
        }

        return table;
    }

    public static ulong Compute(ReadOnlySpan<byte> data)
    {
        // The cache stores the CRC without initial/final inversion.
        ulong crc = 0;
        foreach (var b in data)
        {
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }
}
