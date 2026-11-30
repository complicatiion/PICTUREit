using System.Buffers.Binary;
using System.Text;
using PICTUREit.Core.Imaging.Textures;
using PICTUREit.Core.ThumbCache;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

/// <summary>
/// Robustness: damaged or truncated files must end with an exception (turned into a clean message by the app)
/// or null – never hang, never allocate absurd amounts of memory, never take the process down.
/// Fixed seeds keep the runs reproducible.
/// </summary>
public class FuzzTests
{
    private const int Iterations = 150;

    public static TheoryData<string> Seeds() => ["dds-dxt1", "dds-dx10-bc7", "tga-rle", "qoi", "ppm", "pfm", "ktx1", "ktx2-zstd", "hdr"];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void DamagedTexturesFailCleanly(string seed)
    {
        var (name, original) = Seed(seed);
        Assert.NotNull(OwnDecoders.TryRead(name, original)); // the seed itself is valid
        var rng = new Random(seed.GetHashCode(StringComparison.Ordinal) & 0x7fff ^ 1234);
        for (var i = 0; i < Iterations; i++)
        {
            var data = Mutate(original, rng);
            Run(() =>
            {
                var texture = OwnDecoders.TryRead(name, data);
                if (texture is not null)
                {
                    using var bitmap = TextureImage.ToBitmap(texture.Surface());
                }
            }, $"{seed} #{i}");
        }
    }

    [Fact]
    public void DamagedThumbCacheFailsCleanly()
    {
        var rng = new Random(77);
        var path = Path.Combine(Path.GetTempPath(), $"thumbcache_fuzz_{Guid.NewGuid():N}.db");
        var original = ThumbCacheTestFile();
        try
        {
            for (var i = 0; i < Iterations; i++)
            {
                File.WriteAllBytes(path, Mutate(original, rng));
                Run(() =>
                {
                    var cache = ThumbCacheReader.Read(path);
                    foreach (var entry in cache.Entries)
                    {
                        _ = entry.Data;
                    }
                }, $"thumbcache #{i}");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void DamagedCompoundFileFailsCleanly()
    {
        var rng = new Random(78);
        for (var i = 0; i < Iterations; i++)
        {
            var data = new byte[512 * (1 + rng.Next(8))];
            rng.NextBytes(data);
            new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(data, 0);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x1A), 3);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x1E), 9);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x20), 6);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x2C), (uint)rng.Next(0, 3)); // FAT sectors
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x30), (uint)rng.Next(-2, 8)); // first directory sector
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x4C), (uint)rng.Next(0, 6)); // first FAT sector in DIFAT
            Run(() =>
            {
                var file = new CompoundFile(data);
                foreach (var entry in file.Streams)
                {
                    _ = file.ReadStream(entry);
                }
            }, $"cfb #{i}");
        }
    }

    /// <summary>Runs the action with a time limit; exceptions are fine, hangs and out-of-memory are not.</summary>
    private static void Run(Action action, string label)
    {
        var task = Task.Run(() =>
        {
            try
            {
                action();
            }
            catch (OutOfMemoryException)
            {
                throw;
            }
            catch (Exception)
            {
                // expected for damaged files – the app shows a message
            }
        });
        Assert.True(task.Wait(TimeSpan.FromSeconds(10)), $"{label}: no result after 10 s");
        Assert.False(task.IsFaulted, $"{label}: {task.Exception?.InnerException?.GetType().Name}");
    }

    private static byte[] Mutate(byte[] original, Random rng)
    {
        var data = (byte[])original.Clone();
        switch (rng.Next(4))
        {
            case 0: // truncate
                return data[..rng.Next(data.Length)];
            case 1: // flip bytes in the header
                for (var k = 0; k < 1 + rng.Next(6); k++)
                {
                    data[rng.Next(Math.Min(data.Length, 200))] = (byte)rng.Next(256);
                }

                return data;
            case 2: // flip bytes anywhere
                for (var k = 0; k < 1 + rng.Next(20); k++)
                {
                    data[rng.Next(data.Length)] = (byte)rng.Next(256);
                }

                return data;
            default: // huge sizes in typical header positions
                foreach (var offset in new[] { 4, 8, 12, 16, 20, 24, 28, 36, 40, 44 })
                {
                    if (offset + 4 <= data.Length && rng.Next(3) == 0)
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), (uint)rng.Next(int.MinValue, int.MaxValue));
                    }
                }

                return data;
        }
    }

    private static (string Name, byte[] Data) Seed(string seed)
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Seeds");
        return seed switch
        {
            "dds-dxt1" => ("a.dds", Dds("DXT1", 32, 16, 8)),
            "dds-dx10-bc7" => ("a.dds", Dds10(98, 16, 16)),
            "tga-rle" => ("a.tga", Tga()),
            "qoi" => ("a.qoi", Qoi()),
            "ppm" => ("a.ppm", Encoding.ASCII.GetBytes("P3\n4 2\n255\n255 0 0 0 255 0 0 0 255 9 9 9\n1 2 3 4 5 6 7 8 9 10 11 12\n")),
            "pfm" => ("a.pfm", Pfm()),
            "ktx1" => ("a.ktx", File.ReadAllBytes(Path.Combine(dir, "sample.ktx"))),
            "ktx2-zstd" => ("a.ktx2", File.ReadAllBytes(Path.Combine(dir, "bc7_zstd.ktx2"))),
            _ => ("a.hdr", Encoding.ASCII.GetBytes("#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n\n-Y 2 +X 2\n").Concat(new byte[] { 128, 64, 32, 129, 1, 2, 3, 128, 200, 100, 50, 130, 0, 0, 0, 0 }).ToArray())
        };
    }

    private static byte[] Dds(string fourCc, int width, int height, int blockBytes)
    {
        var blocks = (width / 4) * (height / 4);
        var d = new byte[128 + blocks * blockBytes];
        "DDS "u8.CopyTo(d);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(8), 0x1007 | 0x80000);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(12), (uint)height);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(80), 0x4);
        Encoding.ASCII.GetBytes(fourCc).CopyTo(d, 84);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(108), 0x1000);
        new Random(1).NextBytes(d.AsSpan(128));
        return d;
    }

    private static byte[] Dds10(uint dxgi, int width, int height)
    {
        var head = Dds("DX10", width, height, 16);
        var d = new byte[head.Length + 20];
        head.AsSpan(0, 128).CopyTo(d);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(128), dxgi);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(132), 3); // texture 2D
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(140), 1); // array size
        new Random(2).NextBytes(d.AsSpan(148));
        return d;
    }

    private static byte[] Tga()
    {
        var d = new List<byte>(new byte[18]);
        d[2] = 10;
        d[12] = 8;
        d[14] = 4;
        d[16] = 32;
        d[17] = 0x28;
        for (var i = 0; i < 8; i++)
        {
            d.Add(0x83);
            d.AddRange(new byte[] { (byte)(i * 30), 50, 200, 255 });
            d.Add(0x03);
            for (var k = 0; k < 4; k++)
            {
                d.AddRange(new byte[] { (byte)k, (byte)(k * 40), 9, 128 });
            }
        }

        return d.ToArray();
    }

    private static byte[] Qoi()
    {
        var d = new List<byte>();
        d.AddRange("qoif"u8.ToArray());
        d.AddRange(new byte[] { 0, 0, 0, 4, 0, 0, 0, 2, 4, 0 });
        d.AddRange(new byte[] { 0xFE, 255, 0, 0, 0xC2, 0xFF, 0, 255, 0, 128, 0x40, 0x81, 0x22, 0xC0 });
        d.AddRange(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 });
        return d.ToArray();
    }

    private static byte[] Pfm()
    {
        var head = Encoding.ASCII.GetBytes("PF\n2 2\n-1.0\n");
        var d = new byte[head.Length + 2 * 2 * 3 * 4];
        head.CopyTo(d, 0);
        for (var i = 0; i < 12; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(d.AsSpan(head.Length + i * 4), i / 4f);
        }

        return d;
    }

    private static byte[] ThumbCacheTestFile()
    {
        var image = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8 };
        var id = Encoding.Unicode.GetBytes("00000001234abcd0");
        const int header = 56;
        var entrySize = header + id.Length + image.Length;
        var d = new byte[28 + entrySize * 3];
        "CMMM"u8.CopyTo(d);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(4), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(16), 28);
        for (var n = 0; n < 3; n++)
        {
            var e = d.AsSpan(28 + n * entrySize);
            "CMMM"u8.CopyTo(e);
            BinaryPrimitives.WriteUInt32LittleEndian(e[4..], (uint)entrySize);
            BinaryPrimitives.WriteUInt32LittleEndian(e[16..], (uint)id.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(e[24..], (uint)image.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(e[28..], 64);
            BinaryPrimitives.WriteUInt32LittleEndian(e[32..], 48);
            id.CopyTo(e[header..]);
            image.CopyTo(e[(header + id.Length)..]);
        }

        return d;
    }
}
