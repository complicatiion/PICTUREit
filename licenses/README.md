# Licenses

## PICTUREit

PICTUREit is released under the **MIT License** – see [LICENSE.md](LICENSE.md).
Copyright © 2026 **sksdesign | complicatiion**.

| Document | Content |
| --- | --- |
| [LICENSE.md](LICENSE.md) | MIT License of PICTUREit |
| [COPYRIGHT.md](COPYRIGHT.md) | Copyright and trademark notes |
| [LEGAL-NOTICE.md](LEGAL-NOTICE.md) | Disclaimer, limitation of liability, notes on overwriting and deleting |
| [PRIVACY.md](PRIVACY.md) | Privacy notes (local-first, no telemetry) |

## Third-party components

Components shipped with PICTUREit keep their own copyrights and licenses. Full license texts are in [third-party/](third-party/).

| Component | Version | License | Shipped as | File |
| --- | --- | --- | --- | --- |
| .NET Runtime | 10.0 | MIT | self-contained runtime | [third-party/DOTNET.md](third-party/DOTNET.md) |
| Avalonia UI (incl. Fluent theme, Inter font package) | 11.3.14 | MIT | library | [third-party/AVALONIA.md](third-party/AVALONIA.md) |
| SkiaSharp / HarfBuzzSharp | 2.88.9 / 8.3.1.1 | MIT (+ Skia BSD-3-Clause, HarfBuzz MIT-style) | library and native libraries | [third-party/SKIASHARP.md](third-party/SKIASHARP.md) |
| CommunityToolkit.Mvvm | 8.4.0 | MIT | library | [third-party/COMMUNITYTOOLKIT-MVVM.md](third-party/COMMUNITYTOOLKIT-MVVM.md) |
| Material Design Icons (Pictogrammers) | 7.4.47 | Apache-2.0 | vector icons in the UI | [third-party/MATERIAL-DESIGN-ICONS.md](third-party/MATERIAL-DESIGN-ICONS.md) |
| Inter (font) | 4.x | SIL OFL 1.1 | embedded font | [third-party/INTER-FONT.md](third-party/INTER-FONT.md) |
| Magick.NET / ImageMagick 7 (incl. delegate libraries) | 15.1.0 / 7.1.2 | Apache-2.0 · ImageMagick License · delegates: BSD/MIT/zlib and LGPL | library and native library (unmodified, replaceable) | [third-party/MAGICK-NET.md](third-party/MAGICK-NET.md) |
| ZstdSharp | 0.8.8 | MIT (Zstandard: BSD-3-Clause) | library | [third-party/ZSTDSHARP.md](third-party/ZSTDSHARP.md) |
| Windows Imaging Component and codec extensions | part of Windows | Microsoft | **not shipped** – the codecs installed in Windows are used | – |

Shared license texts: [Apache License 2.0](third-party/LICENSE-APACHE-2.0.md) · [SIL Open Font License 1.1](third-party/LICENSE-OFL-1.1.md) · [MIT](third-party/LICENSE-MIT.md) · [BSD 3-Clause](third-party/LICENSE-BSD-3-CLAUSE.md)

**Built-in filters (looks):** computed by PICTUREit at runtime – own work under the MIT License; no third-party LUT files are shipped. LUTs you import stay subject to their own licenses; a library export records the source of each LUT.

**Own decoders** (BC1–BC7, ETC1/ETC2/EAC, ASTC, PVRTC, DDS, KTX/KTX2, TGA, QOI, PCX, Netpbm, SGI, Radiance HDR) and the **thumbcache/Thumbs.db explorer** are own work under the MIT License, written from public format specifications (clean room); no code from GPL-licensed viewers or decoders is used.

Build-time only (not shipped): xUnit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT), Inno Setup (own license, installer only), Pillow (image generation script, HPND).
