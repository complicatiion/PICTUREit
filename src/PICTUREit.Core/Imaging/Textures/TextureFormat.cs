using System.Buffers.Binary;

namespace PICTUREit.Core.Imaging.Textures;

public enum PixelKind
{
    /// <summary>8 bit per channel result (display values as stored).</summary>
    Ldr,

    /// <summary>Float result (linear light, shown with exposure).</summary>
    Hdr
}

/// <summary>A GPU pixel format: block size, bytes per block and the decoder into RGBA8 or RGBA half.</summary>
public sealed class TextureFormat
{
    public delegate void LdrBlock(ReadOnlySpan<byte> block, Span<byte> rgba);

    public delegate void HdrBlock(ReadOnlySpan<byte> block, Span<float> rgba);

    public required string Name { get; init; }

    /// <summary>Family shown in the info panel ("BC7", "ASTC 6×6", "RGBA8" …).</summary>
    public required string Family { get; init; }

    public int BlockWidth { get; init; } = 1;

    public int BlockHeight { get; init; } = 1;

    public required int BytesPerBlock { get; init; }

    public bool Srgb { get; init; }

    public bool Compressed => BlockWidth > 1 || BlockHeight > 1 || Special is not null;

    public PixelKind Kind { get; init; } = PixelKind.Ldr;

    public LdrBlock? Ldr { get; init; }

    public HdrBlock? Hdr { get; init; }

    /// <summary>Whole-image decoders (PVRTC needs neighbouring blocks).</summary>
    public Action<ReadOnlyMemory<byte>, int, int, byte[]>? Special { get; init; }

    public bool HasAlpha { get; init; } = true;

    public long DataSize(int width, int height)
    {
        if (Special is not null)
        {
            // PVRTC: at least 2×2 blocks.
            var bx = Math.Max(2, (width + BlockWidth - 1) / BlockWidth);
            var by = Math.Max(2, (height + BlockHeight - 1) / BlockHeight);
            return (long)bx * by * BytesPerBlock;
        }

        return (long)((width + BlockWidth - 1) / BlockWidth) * ((height + BlockHeight - 1) / BlockHeight) * BytesPerBlock;
    }

    public override string ToString() => Name;

    // ---------------- catalogue ----------------

    private static TextureFormat Block(string name, string family, int bytes, TextureFormat.LdrBlock decode, bool srgb = false, bool alpha = true, int bw = 4, int bh = 4) =>
        new() { Name = name, Family = family, BlockWidth = bw, BlockHeight = bh, BytesPerBlock = bytes, Ldr = decode, Srgb = srgb, HasAlpha = alpha };

    public static TextureFormat Bc1(bool srgb) => Block(srgb ? "BC1_UNORM_SRGB" : "BC1_UNORM", "BC1 (DXT1)", 8, (b, o) => BcnDecoder.DecodeBc1(b, o), srgb);

    public static TextureFormat Bc2(bool srgb) => Block(srgb ? "BC2_UNORM_SRGB" : "BC2_UNORM", "BC2 (DXT3)", 16, BcnDecoder.DecodeBc2, srgb);

    public static TextureFormat Bc3(bool srgb) => Block(srgb ? "BC3_UNORM_SRGB" : "BC3_UNORM", "BC3 (DXT5)", 16, BcnDecoder.DecodeBc3, srgb);

    public static TextureFormat Bc4(bool signed) => Block(signed ? "BC4_SNORM" : "BC4_UNORM", "BC4", 8, (b, o) => BcnDecoder.DecodeBc4(b, o, signed), alpha: false);

    public static TextureFormat Bc5(bool signed) => Block(signed ? "BC5_SNORM" : "BC5_UNORM", "BC5", 16, (b, o) => BcnDecoder.DecodeBc5(b, o, signed), alpha: false);

    public static TextureFormat Bc6H(bool signed) => new()
    {
        Name = signed ? "BC6H_SF16" : "BC6H_UF16", Family = "BC6H", BlockWidth = 4, BlockHeight = 4, BytesPerBlock = 16, Kind = PixelKind.Hdr,
        Hdr = (b, o) => BcnDecoder.DecodeBc6H(b, o, signed), HasAlpha = false
    };

    public static TextureFormat Bc7(bool srgb) => Block(srgb ? "BC7_UNORM_SRGB" : "BC7_UNORM", "BC7", 16, BcnDecoder.DecodeBc7, srgb);

    public static TextureFormat Etc1() => Block("ETC1_RGB8", "ETC1", 8, EtcDecoder.DecodeEtc1, alpha: false);

    public static TextureFormat Etc2Rgb(bool srgb) => Block(srgb ? "ETC2_RGB8_SRGB" : "ETC2_RGB8", "ETC2", 8, EtcDecoder.DecodeEtc2Rgb, srgb, alpha: false);

    public static TextureFormat Etc2RgbA1(bool srgb) => Block(srgb ? "ETC2_RGB8A1_SRGB" : "ETC2_RGB8A1", "ETC2 A1", 8, EtcDecoder.DecodeEtc2RgbA1, srgb);

    public static TextureFormat Etc2Rgba(bool srgb) => Block(srgb ? "ETC2_RGBA8_SRGB" : "ETC2_RGBA8", "ETC2 + EAC", 16, EtcDecoder.DecodeEtc2Rgba8, srgb);

    public static TextureFormat EacR11(bool signed) => Block(signed ? "EAC_R11_SNORM" : "EAC_R11_UNORM", "EAC R11", 8, (b, o) => EtcDecoder.DecodeEacR11(b, o, signed), alpha: false);

    public static TextureFormat EacRg11(bool signed) => Block(signed ? "EAC_RG11_SNORM" : "EAC_RG11_UNORM", "EAC RG11", 16, (b, o) => EtcDecoder.DecodeEacRg11(b, o, signed), alpha: false);

    public static TextureFormat Astc(int bw, int bh, bool srgb) => Block($"ASTC_{bw}x{bh}{(srgb ? "_SRGB" : "_UNORM")}", $"ASTC {bw}×{bh}", 16,
        (b, o) => AstcDecoder.DecodeBlock(b, bw, bh, o), srgb, bw: bw, bh: bh);

    public static TextureFormat Pvrtc(bool twoBpp, bool srgb, bool alpha) => new()
    {
        Name = $"PVRTC1_{(twoBpp ? 2 : 4)}BPP{(srgb ? "_SRGB" : "")}", Family = $"PVRTC {(twoBpp ? 2 : 4)} bpp", BlockWidth = twoBpp ? 8 : 4, BlockHeight = 4,
        BytesPerBlock = 8, Srgb = srgb, HasAlpha = alpha,
        Special = (data, w, h, rgba) => PvrtcDecoder.Decode(data.Span, w, h, twoBpp, rgba)
    };

    // Uncompressed – "Pixel" formats decode one pixel (block size 1).
    private static TextureFormat Pixel(string name, string family, int bytes, LdrBlock decode, bool srgb = false, bool alpha = true) =>
        new() { Name = name, Family = family, BytesPerBlock = bytes, Ldr = decode, Srgb = srgb, HasAlpha = alpha };

    private static TextureFormat PixelF(string name, string family, int bytes, HdrBlock decode, bool alpha = true) =>
        new() { Name = name, Family = family, BytesPerBlock = bytes, Hdr = decode, Kind = PixelKind.Hdr, HasAlpha = alpha };

    public static readonly TextureFormat Rgba8 = Pixel("R8G8B8A8_UNORM", "RGBA8", 4, (b, o) => b[..4].CopyTo(o));

    public static readonly TextureFormat Rgba8Srgb = Pixel("R8G8B8A8_UNORM_SRGB", "RGBA8", 4, (b, o) => b[..4].CopyTo(o), srgb: true);

    public static readonly TextureFormat Rgba8Snorm = Pixel("R8G8B8A8_SNORM", "RGBA8 SNORM", 4, (b, o) =>
    {
        for (var i = 0; i < 4; i++)
        {
            o[i] = Snorm8(b[i]);
        }
    });

    public static readonly TextureFormat Bgra8 = Pixel("B8G8R8A8_UNORM", "BGRA8", 4, (b, o) => { o[0] = b[2]; o[1] = b[1]; o[2] = b[0]; o[3] = b[3]; });

    public static readonly TextureFormat Bgra8Srgb = Pixel("B8G8R8A8_UNORM_SRGB", "BGRA8", 4, (b, o) => { o[0] = b[2]; o[1] = b[1]; o[2] = b[0]; o[3] = b[3]; }, srgb: true);

    public static readonly TextureFormat Bgrx8 = Pixel("B8G8R8X8_UNORM", "BGRX8", 4, (b, o) => { o[0] = b[2]; o[1] = b[1]; o[2] = b[0]; o[3] = 255; }, alpha: false);

    public static readonly TextureFormat Rgb8 = Pixel("R8G8B8_UNORM", "RGB8", 3, (b, o) => { o[0] = b[0]; o[1] = b[1]; o[2] = b[2]; o[3] = 255; }, alpha: false);

    public static readonly TextureFormat Bgr8 = Pixel("B8G8R8_UNORM", "BGR8", 3, (b, o) => { o[0] = b[2]; o[1] = b[1]; o[2] = b[0]; o[3] = 255; }, alpha: false);

    public static readonly TextureFormat R8 = Pixel("R8_UNORM", "R8", 1, (b, o) => { o[0] = o[1] = o[2] = b[0]; o[3] = 255; }, alpha: false);

    public static readonly TextureFormat R8Snorm = Pixel("R8_SNORM", "R8 SNORM", 1, (b, o) => { o[0] = o[1] = o[2] = Snorm8(b[0]); o[3] = 255; }, alpha: false);

    public static readonly TextureFormat A8 = Pixel("A8_UNORM", "A8", 1, (b, o) => { o[0] = o[1] = o[2] = 255; o[3] = b[0]; });

    public static readonly TextureFormat Rg8 = Pixel("R8G8_UNORM", "RG8", 2, (b, o) => { o[0] = b[0]; o[1] = b[1]; o[2] = 0; o[3] = 255; }, alpha: false);

    public static readonly TextureFormat Rg8Snorm = Pixel("R8G8_SNORM", "RG8 SNORM", 2, (b, o) => { o[0] = Snorm8(b[0]); o[1] = Snorm8(b[1]); o[2] = 0; o[3] = 255; }, alpha: false);

    public static readonly TextureFormat La8 = Pixel("L8A8", "LA8", 2, (b, o) => { o[0] = o[1] = o[2] = b[0]; o[3] = b[1]; });

    public static readonly TextureFormat R16 = Pixel("R16_UNORM", "R16", 2, (b, o) => { o[0] = o[1] = o[2] = b[1]; o[3] = 255; }, alpha: false);

    public static readonly TextureFormat Rg16 = Pixel("R16G16_UNORM", "RG16", 4, (b, o) => { o[0] = b[1]; o[1] = b[3]; o[2] = 0; o[3] = 255; }, alpha: false);

    public static readonly TextureFormat Rgba16 = Pixel("R16G16B16A16_UNORM", "RGBA16", 8, (b, o) => { o[0] = b[1]; o[1] = b[3]; o[2] = b[5]; o[3] = b[7]; });

    public static readonly TextureFormat B5G6R5 = Pixel("B5G6R5_UNORM", "RGB565", 2, (b, o) =>
    {
        var v = BinaryPrimitives.ReadUInt16LittleEndian(b);
        o[0] = Ext5(v >> 11);
        o[1] = (byte)(((v >> 5) & 63) * 255 / 63);
        o[2] = Ext5(v);
        o[3] = 255;
    }, alpha: false);

    public static readonly TextureFormat B5G5R5A1 = Pixel("B5G5R5A1_UNORM", "RGB5A1", 2, (b, o) =>
    {
        var v = BinaryPrimitives.ReadUInt16LittleEndian(b);
        o[0] = Ext5(v >> 10);
        o[1] = Ext5(v >> 5);
        o[2] = Ext5(v);
        o[3] = (v & 0x8000) != 0 ? (byte)255 : (byte)0;
    });

    public static readonly TextureFormat B4G4R4A4 = Pixel("B4G4R4A4_UNORM", "RGBA4", 2, (b, o) =>
    {
        var v = BinaryPrimitives.ReadUInt16LittleEndian(b);
        o[0] = (byte)(((v >> 8) & 15) * 17);
        o[1] = (byte)(((v >> 4) & 15) * 17);
        o[2] = (byte)((v & 15) * 17);
        o[3] = (byte)(((v >> 12) & 15) * 17);
    });

    public static readonly TextureFormat R10G10B10A2 = Pixel("R10G10B10A2_UNORM", "RGB10A2", 4, (b, o) =>
    {
        var v = BinaryPrimitives.ReadUInt32LittleEndian(b);
        o[0] = (byte)((v & 1023) >> 2);
        o[1] = (byte)(((v >> 10) & 1023) >> 2);
        o[2] = (byte)(((v >> 20) & 1023) >> 2);
        o[3] = (byte)((v >> 30) * 85);
    });

    public static readonly TextureFormat Rgba16F = PixelF("R16G16B16A16_FLOAT", "RGBA16F", 8, (b, o) =>
    {
        for (var i = 0; i < 4; i++)
        {
            o[i] = (float)BinaryPrimitives.ReadHalfLittleEndian(b[(i * 2)..]);
        }
    });

    public static readonly TextureFormat Rg16F = PixelF("R16G16_FLOAT", "RG16F", 4, (b, o) =>
    {
        o[0] = (float)BinaryPrimitives.ReadHalfLittleEndian(b);
        o[1] = (float)BinaryPrimitives.ReadHalfLittleEndian(b[2..]);
        o[2] = 0;
        o[3] = 1;
    }, alpha: false);

    public static readonly TextureFormat R16F = PixelF("R16_FLOAT", "R16F", 2, (b, o) =>
    {
        o[0] = o[1] = o[2] = (float)BinaryPrimitives.ReadHalfLittleEndian(b);
        o[3] = 1;
    }, alpha: false);

    public static readonly TextureFormat Rgba32F = PixelF("R32G32B32A32_FLOAT", "RGBA32F", 16, (b, o) =>
    {
        for (var i = 0; i < 4; i++)
        {
            o[i] = BinaryPrimitives.ReadSingleLittleEndian(b[(i * 4)..]);
        }
    });

    public static readonly TextureFormat Rgb32F = PixelF("R32G32B32_FLOAT", "RGB32F", 12, (b, o) =>
    {
        for (var i = 0; i < 3; i++)
        {
            o[i] = BinaryPrimitives.ReadSingleLittleEndian(b[(i * 4)..]);
        }

        o[3] = 1;
    }, alpha: false);

    public static readonly TextureFormat Rg32F = PixelF("R32G32_FLOAT", "RG32F", 8, (b, o) =>
    {
        o[0] = BinaryPrimitives.ReadSingleLittleEndian(b);
        o[1] = BinaryPrimitives.ReadSingleLittleEndian(b[4..]);
        o[2] = 0;
        o[3] = 1;
    }, alpha: false);

    public static readonly TextureFormat R32F = PixelF("R32_FLOAT", "R32F", 4, (b, o) =>
    {
        o[0] = o[1] = o[2] = BinaryPrimitives.ReadSingleLittleEndian(b);
        o[3] = 1;
    }, alpha: false);

    public static readonly TextureFormat R11G11B10F = PixelF("R11G11B10_FLOAT", "RG11B10F", 4, (b, o) =>
    {
        var v = BinaryPrimitives.ReadUInt32LittleEndian(b);
        o[0] = SmallFloat(v & 0x7FF, 6);
        o[1] = SmallFloat((v >> 11) & 0x7FF, 6);
        o[2] = SmallFloat((v >> 22) & 0x3FF, 5);
        o[3] = 1;
    }, alpha: false);

    public static readonly TextureFormat Rgb9E5 = PixelF("R9G9B9E5_SHAREDEXP", "RGB9E5", 4, (b, o) =>
    {
        var v = BinaryPrimitives.ReadUInt32LittleEndian(b);
        var scale = MathF.Pow(2, (int)(v >> 27) - 15 - 9);
        o[0] = (v & 511) * scale;
        o[1] = ((v >> 9) & 511) * scale;
        o[2] = ((v >> 18) & 511) * scale;
        o[3] = 1;
    }, alpha: false);

    private static byte Ext5(int v) => (byte)(((v & 31) << 3) | ((v & 31) >> 2));

    internal static byte Snorm8(byte v) => (byte)Math.Clamp((int)MathF.Round((Math.Max((sbyte)v, (sbyte)-127) / 127f * 0.5f + 0.5f) * 255f), 0, 255);

    /// <summary>Unsigned 11/10-bit float: 5-bit exponent, 6/5-bit mantissa.</summary>
    private static float SmallFloat(uint v, int mantissaBits)
    {
        var exponent = (int)(v >> mantissaBits);
        var mantissa = v & ((1u << mantissaBits) - 1);
        if (exponent == 0)
        {
            return mantissa / (float)(1 << mantissaBits) * MathF.Pow(2, -14);
        }

        if (exponent == 31)
        {
            return mantissa == 0 ? float.PositiveInfinity : float.NaN;
        }

        return (1 + mantissa / (float)(1 << mantissaBits)) * MathF.Pow(2, exponent - 15);
    }
}
