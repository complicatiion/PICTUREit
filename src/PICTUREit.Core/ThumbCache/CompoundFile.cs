using System.Buffers.Binary;
using System.Text;

namespace PICTUREit.Core.ThumbCache;

/// <summary>
/// Minimal read-only reader for OLE compound files (Compound File Binary Format, [MS-CFB]): directory, FAT, mini FAT,
/// mini stream. Enough for Thumbs.db; written from the public Microsoft specification.
/// </summary>
public sealed class CompoundFile
{
    private static readonly byte[] Signature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    private const uint EndOfChain = 0xFFFFFFFE;
    private const uint FreeSector = 0xFFFFFFFF;

    private readonly byte[] _data;
    private readonly int _sectorSize;
    private readonly int _miniSectorSize;
    private readonly uint _miniCutoff;
    private readonly uint[] _fat;
    private readonly uint[] _miniFat;
    private readonly byte[] _miniStream;

    public sealed record Entry(string Name, int Type, long Size, uint StartSector, int Left, int Right, int Child);

    public IReadOnlyList<Entry> Entries { get; }

    public static bool IsCompoundFile(ReadOnlySpan<byte> data) => data.Length >= 512 && data[..8].SequenceEqual(Signature);

    public CompoundFile(byte[] data)
    {
        if (!IsCompoundFile(data))
        {
            throw new InvalidDataException("not a compound file");
        }

        _data = data;
        var major = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x1A));
        _sectorSize = 1 << BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x1E));
        _miniSectorSize = 1 << BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0x20));
        if (_sectorSize is not (512 or 4096) || _miniSectorSize != 64)
        {
            throw new InvalidDataException("unsupported sector size");
        }

        var fatSectors = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x2C));
        var firstDir = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x30));
        _miniCutoff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x38));
        var firstMiniFat = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x3C));
        var firstDifat = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x44));
        var difatCount = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x48));

        // DIFAT: 109 entries in the header, then chained DIFAT sectors.
        var fatSectorList = new List<uint>();
        for (var i = 0; i < 109 && fatSectorList.Count < fatSectors; i++)
        {
            var s = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x4C + i * 4));
            if (s != FreeSector)
            {
                fatSectorList.Add(s);
            }
        }

        var difat = firstDifat;
        for (var n = 0; n < difatCount && difat < EndOfChain && fatSectorList.Count < fatSectors; n++)
        {
            var sector = SectorSpan(difat);
            var perSector = _sectorSize / 4 - 1;
            for (var i = 0; i < perSector && fatSectorList.Count < fatSectors; i++)
            {
                fatSectorList.Add(BinaryPrimitives.ReadUInt32LittleEndian(sector[(i * 4)..]));
            }

            difat = BinaryPrimitives.ReadUInt32LittleEndian(sector[(perSector * 4)..]);
        }

        var fat = new List<uint>();
        foreach (var s in fatSectorList)
        {
            var sector = SectorSpan(s);
            for (var i = 0; i < _sectorSize / 4; i++)
            {
                fat.Add(BinaryPrimitives.ReadUInt32LittleEndian(sector[(i * 4)..]));
            }
        }

        _fat = fat.ToArray();
        var dirBytes = ReadChain(firstDir, long.MaxValue);
        var entries = new List<Entry>();
        for (var offset = 0; offset + 128 <= dirBytes.Length; offset += 128)
        {
            var e = dirBytes.AsSpan(offset, 128);
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(e[64..]);
            var name = nameLength >= 2 ? Encoding.Unicode.GetString(e[..Math.Min(64, nameLength - 2)]) : "";
            var size = major >= 4 ? (long)BinaryPrimitives.ReadUInt64LittleEndian(e[120..]) : BinaryPrimitives.ReadUInt32LittleEndian(e[120..]);
            entries.Add(new Entry(name, e[66], size, BinaryPrimitives.ReadUInt32LittleEndian(e[116..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(e[68..]), (int)BinaryPrimitives.ReadUInt32LittleEndian(e[72..]),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(e[76..])));
        }

        Entries = entries;
        var root = entries.FirstOrDefault(e => e.Type == 5);
        _miniStream = root is null ? [] : ReadChain(root.StartSector, root.Size);
        var miniFat = new List<uint>();
        if (firstMiniFat < EndOfChain)
        {
            var bytes = ReadChain(firstMiniFat, long.MaxValue);
            for (var i = 0; i + 4 <= bytes.Length; i += 4)
            {
                miniFat.Add(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i)));
            }
        }

        _miniFat = miniFat.ToArray();
    }

    /// <summary>All streams (type 2) with their names.</summary>
    public IEnumerable<Entry> Streams => Entries.Where(e => e.Type == 2);

    public byte[] ReadStream(Entry entry)
    {
        if (entry.Size < _miniCutoff)
        {
            return ReadMiniChain(entry.StartSector, entry.Size);
        }

        return ReadChain(entry.StartSector, entry.Size);
    }

    private ReadOnlySpan<byte> SectorSpan(uint sector)
    {
        var offset = (long)(sector + 1) * _sectorSize;
        if (offset + _sectorSize > _data.Length)
        {
            return new byte[_sectorSize];
        }

        return _data.AsSpan((int)offset, _sectorSize);
    }

    private byte[] ReadChain(uint start, long size)
    {
        using var output = new MemoryStream();
        var sector = start;
        var guard = 0;
        while (sector < EndOfChain && sector < _fat.Length + 1 && output.Length < size && guard++ < 1_000_000)
        {
            var span = SectorSpan(sector);
            var take = (int)Math.Min(_sectorSize, size - output.Length);
            output.Write(span[..take]);
            if (sector >= _fat.Length)
            {
                break;
            }

            sector = _fat[sector];
        }

        return output.ToArray();
    }

    private byte[] ReadMiniChain(uint start, long size)
    {
        using var output = new MemoryStream();
        var sector = start;
        var guard = 0;
        while (sector < EndOfChain && output.Length < size && guard++ < 1_000_000)
        {
            var offset = (long)sector * _miniSectorSize;
            if (offset + _miniSectorSize > _miniStream.Length)
            {
                break;
            }

            var take = (int)Math.Min(_miniSectorSize, size - output.Length);
            output.Write(_miniStream, (int)offset, take);
            if (sector >= _miniFat.Length)
            {
                break;
            }

            sector = _miniFat[sector];
        }

        return output.ToArray();
    }
}
