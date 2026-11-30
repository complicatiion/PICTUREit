# Dependencies

| Package | Version | Used for | License |
| --- | --- | --- | --- |
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Fonts.Inter | 11.3.14 | user interface | MIT |
| Avalonia.Diagnostics | 11.3.14 | Debug builds only (F12 dev tools) | MIT |
| SkiaSharp | 2.88.9 (same as Avalonia 11.3) | decoding, encoding, resampling, drawing | MIT / BSD-3-Clause |
| CommunityToolkit.Mvvm | 8.4.0 | view models (source generators) | MIT |
| ZstdSharp.Port | 0.8.8 | KTX 2 Zstandard supercompression (pure C#) | MIT (Zstandard: BSD-3-Clause) |
| Magick.NET-Q16-HDRI-x64 (+ Magick.NET.Core) | 15.1.0 | fallback decoder (`PICTUREit.Codecs.Magick`): PSD, XCF, SVG, JPEG 2000, EXR, DICOM, FITS …, HEIC/AVIF/JXL/RAW without Windows codecs | Apache-2.0, ImageMagick License; native delegates BSD/MIT/zlib/LGPL – see [licenses/third-party/MAGICK-NET.md](../licenses/third-party/MAGICK-NET.md) |
| Microsoft.NET.Test.Sdk, xunit, xunit.runner.visualstudio | 17.12.0 / 2.9.3 / 3.0.2 | tests | MIT / Apache-2.0 |
| SkiaSharp.NativeAssets.Linux | 2.88.9 | tests on Linux build agents only | MIT |

Versions are managed centrally in `Directory.Packages.props`.

**Own code instead of libraries:** EXIF, ICC, metadata transplant, LUT formats, the texture decoders (BC1–BC7, ETC/EAC, ASTC, PVRTC), the DDS/KTX/TGA/QOI/PCX/Netpbm/SGI/HDR readers, the OLE compound file reader for Thumbs.db and the thumbcache parser are part of `PICTUREit.Core` (clean room, MIT). The earlier plans for BCnEncoder.NET and OpenMcdf were dropped.

**Native libraries:** `libSkiaSharp`, `libHarfBuzzSharp`, `av_libglesv2` (Avalonia) and `Magick.Native-Q16-HDRI-x64.dll` (ImageMagick). Windows codecs are used through COM (WIC) and are not shipped.

**Build without ImageMagick:** `dotnet build -p:PICTUREitMagick=false` leaves out `PICTUREit.Codecs.Magick` (smaller output; the ImageMagick-only formats are then unavailable and greyed out in the file type list).
