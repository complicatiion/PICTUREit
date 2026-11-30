# Magick.NET / ImageMagick

| | |
| --- | --- |
| Component | Magick.NET-Q16-HDRI-x64 15.1.0 (managed) · Magick.Native-Q16-HDRI-x64.dll (ImageMagick 7.1.2 and its delegate libraries) |
| License | Magick.NET: Apache-2.0 (Copyright Dirk Lemstra) · ImageMagick: ImageMagick License (Apache-2.0 based, Copyright ImageMagick Studio LLC) · delegate libraries: their own licenses (see below) |
| Source | https://github.com/dlemstra/Magick.NET · https://github.com/dlemstra/Magick.Native · https://imagemagick.org/script/license.php |
| Use in PICTUREit | Fallback decoder for formats that Skia, the own decoders and Windows cannot read (PSD/PSB, XCF, SVG, JPEG 2000, OpenEXR, DICOM, FITS, …) and HEIC/AVIF/JPEG XL/RAW on systems without Windows codecs (Windows Server) |

The managed library and the native library are shipped **unmodified** as separate files next to `PICTUREit.exe`. The native library can be replaced by another build of the same version (`Magick.Native-Q16-HDRI-x64.dll`).

## Delegate libraries in Magick.Native

Magick.Native is built from ImageMagick together with these libraries (build list of Magick.NET 15.1.0): aom, brotli, bzip2, cairo, croco, de265, OpenEXR, Imath, ffi, fontconfig, freetype, fribidi, gdk-pixbuf, glib, harfbuzz, libheif, highway, libjpeg-turbo, libjxl, lcms2, liblqr, liblzma, openh264, OpenJPEG, OpenJPH, pango, pixman, libpng, raqm, LibRaw, librsvg, libtiff, libwebp, libxml2, libzip, zlib, zstd.

They are under permissive licenses (BSD, MIT, zlib, Apache-2.0 and similar) or – for cairo, croco, de265, fribidi, gdk-pixbuf, glib, liblqr, pango, LibRaw and librsvg – under the **GNU LGPL** (LibRaw alternatively CDDL-1.0). The source code of every library and the exact revision used are listed in the Magick.Native repository (`metadata/libraries.md` in the Magick.NET repository). The LGPL components are part of the replaceable native library; PICTUREit does not modify them.

## Magick.NET license (Apache-2.0)

```
Copyright Dirk Lemstra https://github.com/dlemstra/Magick.NET

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

    http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
```

Full text: [LICENSE-APACHE-2.0.md](LICENSE-APACHE-2.0.md)

## ImageMagick license (notice)

```
Copyright 1999 ImageMagick Studio LLC, a non-profit organization dedicated to
making software imaging solutions freely available.

Licensed under the ImageMagick License (the "License"); you may not use this
file except in compliance with the License. You may obtain a copy of the
License at

    https://imagemagick.org/script/license.php

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS, WITHOUT
WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. See the
License for the specific language governing permissions and limitations
under the License.
```

The ImageMagick License is the Apache License 2.0 with ImageMagick-specific wording; the full text is at the address above.
