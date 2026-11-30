using System.Buffers.Binary;
using PICTUREit.Core.Files;
using PICTUREit.Core.Imaging;
using Xunit;

namespace PICTUREit.Core.Tests;

public class MetadataTests
{
    private static byte[] SampleExif(int orientation, bool littleEndian)
    {
        // IFD0: Make, Orientation, ExifIFD → ExifIFD: FNumber, ISO.
        var b = new byte[200];
        void W16(int o, int v)
        {
            if (littleEndian) BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o), (ushort)v);
            else BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(o), (ushort)v);
        }

        void W32(int o, uint v)
        {
            if (littleEndian) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), v);
            else BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(o), v);
        }

        b[0] = b[1] = (byte)(littleEndian ? 'I' : 'M');
        W16(2, 42);
        W32(4, 8);
        W16(8, 3);
        // Make "Cam" (ASCII, 4 bytes inline)
        W16(10, 0x010F); W16(12, 2); W32(14, 4); b[18] = (byte)'C'; b[19] = (byte)'a'; b[20] = (byte)'m'; b[21] = 0;
        W16(22, 0x0112); W16(24, 3); W32(26, 1); W16(30, orientation);
        W16(34, 0x8769); W16(36, 4); W32(38, 1); W32(42, 60);
        W32(46, 0);
        // Exif IFD at 60
        W16(60, 2);
        W16(62, 0x829D); W16(64, 5); W32(66, 1); W32(70, 100);
        W16(74, 0x8827); W16(76, 3); W32(78, 1); W16(82, 400);
        W32(86, 0);
        W32(100, 28); W32(104, 10); // f/2.8
        return b;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ParsesCameraData(bool littleEndian)
    {
        var exif = ExifData.Parse(SampleExif(6, littleEndian));
        Assert.NotNull(exif);
        Assert.Equal(6, exif!.Orientation);
        Assert.Equal("Cam", exif.Make);
        Assert.Equal(2.8, exif.FNumber!.Value, 3);
        Assert.Equal(400, exif.Iso);
        Assert.Equal("f/2.8", exif.ApertureText);
    }

    [Fact]
    public void JpegKeepsExifAfterReencode()
    {
        using var bitmap = TestImages.Gradient(40, 20);
        var plain = ImageEncoder.Encode(bitmap, OutputFormat.Jpeg, 90);
        var withExif = MetadataWriter.Embed(plain, OutputFormat.Jpeg, SampleExif(6, true), null);
        var meta = ImageMetadata.Read(withExif);
        Assert.Equal(6, meta.ExifData?.Orientation);

        // Re-encode with the original as source: orientation is reset to 1, camera data stays.
        var source = ImageMetadata.Read(withExif);
        var reencoded = ImageEncoder.Encode(bitmap, OutputFormat.Jpeg, 90, source);
        var after = ImageMetadata.Read(reencoded);
        Assert.Equal(1, after.ExifData?.Orientation);
        Assert.Equal(400, after.ExifData?.Iso);

        using var decoded = ImageDecoder.Decode(Write(reencoded, ".jpg"));
        Assert.Equal(40, decoded.Bitmap.Width);
    }

    [Fact]
    public void PngKeepsExif()
    {
        using var bitmap = TestImages.Gradient(16, 16, alpha: true);
        var source = new ImageMetadata { Exif = SampleExif(1, false) };
        var png = ImageEncoder.Encode(bitmap, OutputFormat.Png, 100, source);
        Assert.Equal(400, ImageMetadata.Read(png).ExifData?.Iso);
        using var decoded = ImageDecoder.Decode(Write(png, ".png"));
        Assert.True(decoded.HasAlpha);
    }

    [Fact]
    public void LosslessJpegOrientationWithoutExif()
    {
        using var bitmap = TestImages.Gradient(40, 20);
        var jpeg = ImageEncoder.Encode(bitmap, OutputFormat.Jpeg, 90);
        var rotated = MetadataWriter.SetJpegOrientation(jpeg, 6);
        Assert.Equal(6, ImageMetadata.Read(rotated).ExifData?.Orientation);

        using var decoded = ImageDecoder.Decode(Write(rotated, ".jpg"));
        Assert.Equal(20, decoded.Bitmap.Width);
        Assert.Equal(40, decoded.Bitmap.Height);
        Assert.Equal(6, decoded.SourceOrientation.ToExif());

        // Patch the existing tag again.
        var back = MetadataWriter.SetJpegOrientation(rotated, 1);
        Assert.Equal(1, ImageMetadata.Read(back).ExifData?.Orientation);
        Assert.Equal(rotated.Length, back.Length);
    }

    [Fact]
    public void LosslessJpegOrientationAddsTagToExistingExif()
    {
        using var bitmap = TestImages.Gradient(40, 20);
        var jpeg = ImageEncoder.Encode(bitmap, OutputFormat.Jpeg, 90);
        // EXIF without orientation tag: take the sample and drop the orientation entry by building a smaller one.
        var exif = SampleExif(1, true);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(22), 0x0131); // turn the orientation entry into "Software"
        var withExif = MetadataWriter.Embed(jpeg, OutputFormat.Jpeg, exif, null);
        Assert.Null(ImageMetadata.Read(withExif).ExifData?.Orientation);

        var rotated = MetadataWriter.SetJpegOrientation(withExif, 8);
        var meta = ImageMetadata.Read(rotated).ExifData;
        Assert.Equal(8, meta?.Orientation);
        Assert.Equal(400, meta?.Iso);
    }

    [Fact]
    public void BmpRoundTrip()
    {
        using var bitmap = TestImages.Gradient(13, 7, alpha: true);
        var bmp = ImageEncoder.Encode(bitmap, OutputFormat.Bmp);
        using var decoded = ImageDecoder.Decode(Write(bmp, ".bmp"));
        Assert.Equal(13, decoded.Bitmap.Width);
        Assert.Equal(7, decoded.Bitmap.Height);
        Assert.Equal(bitmap.GetPixel(12, 6).Alpha, decoded.Bitmap.GetPixel(12, 6).Alpha);
    }

    [Fact]
    public void AtomicWriteReplacesAndKeepsDate()
    {
        var folder = TestImages.TempFolder();
        var file = Path.Combine(folder, "a.bin");
        File.WriteAllBytes(file, [1, 2, 3]);
        var date = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, date);
        AtomicFile.Write(file, new byte[] { 9, 9 }, keepModificationDate: true);
        Assert.Equal(new byte[] { 9, 9 }, File.ReadAllBytes(file));
        Assert.Equal(date, File.GetLastWriteTimeUtc(file));
        Assert.Single(Directory.GetFiles(folder));
    }

    private static string Write(byte[] data, string extension)
    {
        var path = Path.Combine(TestImages.TempFolder(), "img" + extension);
        File.WriteAllBytes(path, data);
        return path;
    }
}
