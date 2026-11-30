namespace PICTUREit.Core.Imaging.Textures;

/// <summary>Picks the own decoder by signature (and extension for TGA, which has none).</summary>
public static class OwnDecoders
{
    public static TextureImage? TryRead(string path, byte[] bytes)
    {
        ReadOnlySpan<byte> d = bytes;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (DdsReader.IsDds(d))
        {
            return DdsReader.Read(bytes);
        }

        if (KtxReader.IsKtx1(d))
        {
            return KtxReader.ReadKtx1(bytes);
        }

        if (KtxReader.IsKtx2(d))
        {
            return KtxReader.ReadKtx2(bytes);
        }

        if (SimpleFormats.IsQoi(d))
        {
            return SimpleFormats.ReadQoi(bytes);
        }

        if (SimpleFormats.IsRadiance(d))
        {
            return SimpleFormats.ReadRadiance(bytes);
        }

        if (ext is ".pbm" or ".pgm" or ".ppm" or ".pnm" or ".pam" or ".pfm" && SimpleFormats.IsNetpbm(d))
        {
            return SimpleFormats.ReadNetpbm(bytes);
        }

        if (ext == ".pcx" && SimpleFormats.IsPcx(d))
        {
            return SimpleFormats.ReadPcx(bytes);
        }

        if (ext is ".sgi" or ".rgb" or ".rgba" or ".bw" && SimpleFormats.IsSgi(d))
        {
            return SimpleFormats.ReadSgi(bytes);
        }

        if (ext is ".tga" or ".tpic" or ".vda" or ".icb" or ".vst")
        {
            return SimpleFormats.ReadTga(bytes);
        }

        return null;
    }
}
