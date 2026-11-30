using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using PICTUREit.Core.Editing;
using PICTUREit.Core.Imaging;
using PICTUREit.Core.Imaging.Textures;
using PICTUREit.Core.ThumbCache;
using SkiaSharp;
using Xunit;

namespace PICTUREit.Core.Tests;

/// <summary>
/// Golden tests: input blocks and the SHA-256 of the RGBA output produced by reference decoders
/// (texture2ddecoder for BC7/ETC, Arm astc-encoder for ASTC). These formats decode bit-exactly.
/// </summary>
public class TextureDecoderTests
{
    [Theory]
    [InlineData("bc7", 16, 8, "aaf912da04acce2dbf4cc3066759d1a3eaf18f5de5e69e77739c6f145f1fd95e1a36b9a4c7dcdb5a286bc0d45c675fca5c5b55b4a881b7e71720a1b8ce04672d4fb3c3dba2e71ca70d1d3519f6915d4c3194692ab2d58af771965bbad44c7beb18dd5148d46dc8a20029ab9afb0cb3c06150361ed61ce18335c900a524df6dd3", "189eae0462b17e7282b6684d8ec611d1d65946796b68f187b2577c75904c16e0")]
    [InlineData("etc1", 16, 8, "1449f5a74211c9721b5ecb75b669bc560ddb40282a6724479797682595f6f039da7792dac1ee9b8676227317b840506e1a3352458434c6a9737f8ed48b834903", "6eae08ce7d7fb375f4e8f7e5f3d1bb1fca975d0e26b48ca1e8d67c49bf98f915")]
    [InlineData("etc2", 16, 8, "41de3f7781979c72bb969efd2d7d7c5d58c74b2abd930532a2d6407a35214998e9d99953d8ae706f06b8cca9413ecc4c9cd7f8f67f4b9c355b326cefb95ce7df", "d59fdb687122411bcaf4f23a209fb6ad4cebf65cda3dd77e1914802475de28c0")]
    [InlineData("etc2a8", 16, 8, "6411fdf4847d26cc871c5a874b53519b40fae934f3825858bbbc907625c862f29e8f76cbe67f399078b05598f589c96ee9f5606b6bdd83e620990f016c62c05127b88a6845b82cb29a1072696a875650d20a0f14f423f54238bf101bfc4e6ab334d7856df420573a7f66418a667a3c7e2be60679a4be7c946de66ba0e22a5c30", "3b803b2675c7b522952d218959a4fa14ff8672858e01e7348bb9ca05fce37484")]
    [InlineData("astc4x4", 12, 12, "432882474ca2a22c08dc400d3483549251f04387a30cf3409e774a194a7bc96c428880756bdacdd6207a9e0c9ff0373f4208a6756bca9501f3573f26d5db080a42a8a2874db22cb7efc0ce12fffd05044288898757b2b072ddcc7608c0c06ba151488887f622d3380c3ab146429f030642842f8fd4faffeaec31c42100fd126c52a8aa67abb35b6529dc1624b1cd860b", "6d84020f82b2f4039c5785db62b9bc1305aa7ebc0bf4ae001ce65ddc61b62c2b")]
    [InlineData("astc6x6", 18, 18, "5d848325a4f69f175282e00cc665bc725d1024b4c5ed5be48ebd1ec339c2bfc26284fbc818bcb36a9ba648eb9be911651881b95779c607f0114a0412a0e2a7f85dc8b4834bb2343793930fdb5f9140005d489ca70fbb7747e8dc36c238c2ffae0449e087e8fdada6687c4d80e3cf2a1c5d8489a3ab5599f79bdef3dcf682f3f40409faa7278f4267294d16601c38fefb", "090ea33abfb2b5430c1ac0e7c13de25f8daec278fb7902be94e29b0dadab7d15")]
    [InlineData("astc8x5", 24, 15, "66807940f42af92baf0aaf0229fc99fc51858d456af5704240e440ac4984650251855f43ec03259d5bab3c1594b125d96680a147b62a0f002f0882fc2afefa037149b4c70a4556153c129ae86eb09698650889d531dc8659acda0c373bc5c6f86548293891e9eb70866c2d7ddfff131b650879388de9f9d7a99d5f7e8f8ff1f165e81338936314e77a195e200084d8f8", "20495a11ef85b4912a37a3fa7b645717a93510c565a08f92f518eeb0d9e6ba91")]
    public void MatchesReferenceDecoder(string format, int width, int height, string inputHex, string expectedSha256)
    {
        var data = Convert.FromHexString(inputHex);
        var (bw, bh, blockBytes) = format switch
        {
            "bc7" or "etc2a8" => (4, 4, 16),
            "etc1" or "etc2" => (4, 4, 8),
            _ => (int.Parse(format[4..].Split('x')[0]), int.Parse(format[4..].Split('x')[1]), 16)
        };
        var output = new byte[width * height * 4];
        var block = new byte[bw * bh * 4];
        var bx = width / bw;
        for (var j = 0; j < height / bh; j++)
        {
            for (var i = 0; i < bx; i++)
            {
                var src = data.AsSpan((j * bx + i) * blockBytes, blockBytes);
                switch (format)
                {
                    case "bc7": BcnDecoder.DecodeBc7(src, block); break;
                    case "etc1": EtcDecoder.DecodeEtc1(src, block); break;
                    case "etc2": EtcDecoder.DecodeEtc2Rgb(src, block); break;
                    case "etc2a8": EtcDecoder.DecodeEtc2Rgba8(src, block); break;
                    default: AstcDecoder.DecodeBlock(src, bw, bh, block); break;
                }

                for (var y = 0; y < bh; y++)
                {
                    block.AsSpan(y * bw * 4, bw * 4).CopyTo(output.AsSpan(((j * bh + y) * width + i * bw) * 4));
                }
            }
        }

        Assert.Equal(expectedSha256, Convert.ToHexStringLower(SHA256.HashData(output)));
    }

    [Fact]
    public void Bc1SolidColorAndTransparency()
    {
        // color0 = pure red (565), color0 <= color1 → 3-color mode, index 3 = transparent black
        var block = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(block, 0xF800);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(2), 0xF800);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), 0xFFFFFFF0); // pixels 0,1 = index 0, rest index 3
        var rgba = new byte[64];
        BcnDecoder.DecodeBc1(block, rgba);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, rgba[..4]);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, rgba[8..12]);
    }

    [Fact]
    public void Bc4ExtremesAndInterpolation()
    {
        var block = new byte[8];
        block[0] = 255;
        block[1] = 0; // 8-value mode, all indices 0 → 255
        var values = new byte[16];
        BcnDecoder.DecodeBc4Unorm(block, values);
        Assert.All(values, v => Assert.Equal(255, v));
    }

    [Fact]
    public void AstcVoidExtentIsSolidColor()
    {
        // void-extent block: 0x1FC header, extent all ones, RGBA16 = (0xFFFF, 0x8000, 0x0000, 0xFFFF)
        var block = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(block, 0xFFFFFFFFFFFFFDFCUL);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8), 0xFFFF);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(10), 0x8000);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(12), 0x0000);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(14), 0xFFFF);
        var rgba = new byte[4 * 4 * 4];
        AstcDecoder.DecodeBlock(block, 4, 4, rgba);
        for (var i = 0; i < 16; i++)
        {
            Assert.Equal(255, rgba[i * 4]);
            Assert.InRange(rgba[i * 4 + 1], 127, 128);
            Assert.Equal(0, rgba[i * 4 + 2]);
            Assert.Equal(255, rgba[i * 4 + 3]);
        }
    }

    [Fact]
    public void Bc6HDecodesWithoutNaN()
    {
        var rng = new Random(7);
        var block = new byte[16];
        var rgba = new float[64];
        for (var n = 0; n < 500; n++)
        {
            rng.NextBytes(block);
            BcnDecoder.DecodeBc6H(block, rgba, signed: n % 2 == 0);
            Assert.All(rgba, v => Assert.True(float.IsFinite(v)));
        }
    }
}

public class ContainerTests
{
    private static byte[] DdsDxt1(int width, int height, ushort color)
    {
        var blocks = ((width + 3) / 4) * ((height + 3) / 4);
        var d = new byte[128 + blocks * 8];
        "DDS "u8.CopyTo(d);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(8), 0x1007 | 0x80000);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(12), (uint)height);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(20), (uint)(blocks * 8));
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(80), 0x4);
        "DXT1"u8.CopyTo(d.AsSpan(84));
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(108), 0x1000);
        for (var i = 0; i < blocks; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(128 + i * 8), color);
            BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(128 + i * 8 + 2), 0);
        }

        return d;
    }

    [Fact]
    public void DdsWithDxt1Blocks()
    {
        var bytes = DdsDxt1(8, 6, 0x07E0); // green
        var texture = OwnDecoders.TryRead("x.dds", bytes);
        Assert.NotNull(texture);
        Assert.Equal("DDS", texture.Container);
        Assert.Equal(8, texture.Width);
        Assert.Equal(6, texture.Height);
        var surface = texture.Surface();
        Assert.Equal((byte)0, surface.Pixel8(7, 5)!.Value.R);
        Assert.Equal((byte)255, surface.Pixel8(7, 5)!.Value.G);
    }

    [Fact]
    public void TgaRleBottomUp()
    {
        // 2×2, 24-bit RLE, bottom-left origin: one run of 4 blue pixels
        var d = new byte[18 + 1 + 3];
        d[2] = 10;
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(14), 2);
        d[16] = 24;
        d[18] = 0x80 | 3;
        d[19] = 255; // B
        var t = SimpleFormats.ReadTga(d);
        var p = t.Surface().Pixel8(1, 1)!.Value;
        Assert.Equal((0, 0, 255, 255), (p.R, p.G, p.B, p.A));
    }

    [Fact]
    public void NetpbmAscii()
    {
        var t = SimpleFormats.ReadNetpbm(Encoding.ASCII.GetBytes("P3\n# comment\n2 1\n255\n255 0 0  0 0 255\n"));
        Assert.Equal(2, t.Width);
        Assert.Equal((byte)255, t.Surface().Pixel8(0, 0)!.Value.R);
        Assert.Equal((byte)255, t.Surface().Pixel8(1, 0)!.Value.B);
    }

    [Fact]
    public void Qoi()
    {
        // 2×1: QOI_OP_RGB red, then QOI_OP_RUN 1 → red again
        var d = new List<byte>();
        d.AddRange("qoif"u8.ToArray());
        d.AddRange(new byte[] { 0, 0, 0, 2, 0, 0, 0, 1, 3, 0 });
        d.AddRange(new byte[] { 0xFE, 255, 0, 0, 0xC0 });
        d.AddRange(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 });
        var t = SimpleFormats.ReadQoi(d.ToArray());
        Assert.Equal((byte)255, t.Surface().Pixel8(1, 0)!.Value.R);
    }

    [Fact]
    public void UnknownBytesAreNotOwnFormat()
    {
        Assert.Null(OwnDecoders.TryRead("x.bin", new byte[256]));
    }

    [Fact]
    public void SupportedFormatsHaveUniqueExtensions()
    {
        var all = SupportedFormats.All.SelectMany(f => f.Extensions).ToList();
        Assert.Equal(all.Count, all.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(all, e => Assert.StartsWith(".", e));
        Assert.Equal("DDS", SupportedFormats.Find("a.DDS")!.Id.ToUpperInvariant());
        Assert.True(SupportedFormats.IsAvailable(SupportedFormats.Find(".tga")!));
    }
}

public class ThumbCacheTests
{
    [Fact]
    public void ReadsWindows10CacheEntryWithChecksum()
    {
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6, 7, 8 };
        var file = BuildV32(jpeg, Crc(jpeg));
        var path = Path.Combine(Path.GetTempPath(), $"thumbcache_test_{Guid.NewGuid():N}.db");
        File.WriteAllBytes(path, file);
        try
        {
            var cache = ThumbCacheReader.Read(path);
            Assert.Equal("Windows 10/11", cache.Version);
            var entry = Assert.Single(cache.Entries);
            Assert.Equal("JPEG", entry.DataFormat);
            Assert.Equal(64, entry.Width);
            Assert.True(entry.ChecksumOk);
            Assert.Equal(jpeg, entry.Data);

            File.WriteAllBytes(path, BuildV32(jpeg, 12345));
            Assert.Null(ThumbCacheReader.Read(path).Entries[0].ChecksumOk);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] BuildV32(byte[] image, ulong checksum)
    {
        const int header = 56;
        var id = Encoding.Unicode.GetBytes("00000001234abcd0");
        var entrySize = header + id.Length + image.Length;
        var d = new byte[28 + entrySize];
        "CMMM"u8.CopyTo(d);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(4), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(16), 28);
        var e = d.AsSpan(28);
        "CMMM"u8.CopyTo(e);
        BinaryPrimitives.WriteUInt32LittleEndian(e[4..], (uint)entrySize);
        BinaryPrimitives.WriteUInt64LittleEndian(e[8..], 0x1234abcd0UL);
        BinaryPrimitives.WriteUInt32LittleEndian(e[16..], (uint)id.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(e[24..], (uint)image.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(e[28..], 64);
        BinaryPrimitives.WriteUInt32LittleEndian(e[32..], 48);
        BinaryPrimitives.WriteUInt64LittleEndian(e[40..], checksum);
        id.CopyTo(e[header..]);
        image.CopyTo(e[(header + id.Length)..]);
        return d;
    }

    // CRC-64/ECMA-182, reflected, no inversion (independent reference implementation for the test).
    private static ulong Crc(byte[] data)
    {
        ulong crc = 0;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xC96C5795D7870F42UL : crc >> 1;
            }
        }

        return crc;
    }
}

public class EffectsTests
{
    [Fact]
    public void NeutralEffectsReturnTheSameBitmap()
    {
        using var bitmap = new SKBitmap(8, 8);
        Assert.True(new Effects().IsNeutral);
        Assert.Same(bitmap, EffectsRenderer.Apply(bitmap, new Effects(), 1));
    }

    [Fact]
    public void BlurSmoothsACheckerboard()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(256, 256, SKColorType.Bgra8888, SKAlphaType.Premul));
        for (var y = 0; y < 256; y++)
        {
            for (var x = 0; x < 256; x++)
            {
                bitmap.SetPixel(x, y, (x + y) % 2 == 0 ? SKColors.White : SKColors.Black);
            }
        }

        using var blurred = EffectsRenderer.Apply(bitmap.Copy(), new Effects { Blur = 60 }, 1);
        var c = blurred.GetPixel(128, 128);
        Assert.InRange((int)c.Red, 60, 195);
        Assert.Equal(256, blurred.Width);
    }

    [Fact]
    public void BlurKeepsEdgesOpaqueAndColored()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(120, 80, SKColorType.Bgra8888, SKAlphaType.Premul));
        bitmap.Erase(new SKColor(200, 50, 50));
        using var blurred = EffectsRenderer.Blur(bitmap, 12);
        foreach (var (x, y) in new[] { (0, 0), (0, 40), (119, 79), (60, 0), (60, 40) })
        {
            var c = blurred.GetPixel(x, y);
            Assert.Equal(255, c.Alpha);
            Assert.InRange(c.Red, 198, 202);
            Assert.InRange(c.Green, 48, 52);
        }
    }

    [Theory]
    [InlineData(0.2)]
    [InlineData(0.5)]
    [InlineData(1.0)]
    public void SharpeningIsVisibleAtEveryPreviewScale(double scale)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul));
        for (var y = 0; y < 64; y++)
        {
            for (var x = 0; x < 64; x++)
            {
                var v = (byte)(x < 32 ? 80 : 170);
                bitmap.SetPixel(x, y, new SKColor(v, v, v));
            }
        }

        var state = EditState.Initial with { Adjust = new Adjustments { Sharpness = 100 } };
        using var sharpened = EditRenderer.TryRender(bitmap, state, scale, null)!;
        // Unsharp mask: darker just left of the edge, brighter just right of it.
        Assert.True(sharpened.GetPixel(31, 32).Red < 80);
        Assert.True(sharpened.GetPixel(32, 32).Red > 170);
        // Edges of the image are mirrored: no dark or bright seams at the border.
        Assert.Equal(80, sharpened.GetPixel(0, 0).Red);
    }

    [Fact]
    public void IrisMaskIsSharpInsideAndBlurredOutside()
    {
        var fx = new Effects { Blur = 50, BlurMode = BlurMode.Iris, FocusX = 0.5, FocusY = 0.5, FocusSize = 0.5, FocusFeather = 0.5 };
        Assert.Equal(0, fx.BlurMask(100, 100, 200, 200));
        Assert.Equal(1, fx.BlurMask(0, 0, 200, 200));
        var tilt = fx with { BlurMode = BlurMode.TiltShift, FocusAngle = 90 };
        Assert.Equal(0, tilt.BlurMask(100, 0, 200, 200)); // vertical band through the centre
        Assert.Equal(1, tilt.BlurMask(0, 100, 200, 200));
    }

    [Fact]
    public void EffectsAreNotOrientationOnly()
    {
        var state = EditState.Initial with { Fx = new Effects { Grain = 10 } };
        Assert.False(state.IsOrientationOnly);
    }
}
