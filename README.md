<p align="center"><img src="preview/favicon.png" width="96" alt="PICTUREit"></p>

# PICTUREit

**A fast, modern image viewer for Windows 10/11 and Windows Server – with editing, effects and support for over 100 file extensions. No telemetry, no ads, no cloud.**

![PICTUREit](/preview/preview-collage.png)

PICTUREit opens your pictures **instantly** – a double-click while it is open shows the next file in the same window. Browse a folder with the arrow keys, the mouse wheel or a swipe, zoom to the pixel, see camera data at a glance, and fix a picture in seconds: **crop, straighten, rotate, adjust light and color, apply a look** – and save it as a copy without touching the original. Photoshop files, RAW photos, EXR, SVG and textures (DDS, KTX, TGA) open just like a JPEG.

## What's inside

| Area | Features |
| --- | --- |
| **Viewer** | Starts maximized · fit, 100 % (real pixels), zoom at the cursor, pan · mouse wheel, arrow keys, touch (pinch, swipe) · full screen · filmstrip · info panel (size, dimensions, color profile, camera, lens, exposure, GPS) |
| **Formats** | JPEG, PNG, WebP, GIF, BMP, ICO, TIFF, HEIF/HEIC, AVIF, JPEG XL, JPEG XR, camera RAW · PSD, XCF, SVG, JPEG 2000 · EXR, HDR · DDS, KTX, TGA, QOI, PCX, Netpbm, SGI and more – most of them without any extra codec, also on Windows Server |
| **Gallery** | Folders and images as tiles · breadcrumb navigation · **default picture folder** or the Windows library **Pictures** · search and type filters · sort by name, date, size, type (arrow shows the direction) · tile size by slider, wheel or preset button · keyboard (arrows/WASD, Enter, Space) · **round check mark** on each picture, click into an empty spot clears the selection · multi-select to edit, convert, copy, move, delete or show as slideshow · **right-click menu** on pictures and folders · rename (F2) · drag files out |
| **Slideshow** | **F5**, main menu, gallery or Explorer folder menu *Slideshow with PICTUREit* · classic transitions (crossfade, fade through black/white, push, cover, soft wipes, zoom fade, random) · time per picture (2–5 s recommended, free 1–60 s), Ken Burns, random order, repeat, subfolders, file name, black or blurred background · **video export** as MP4 (H.264, 720p to 4K, 16:9, 4:3, 1:1, 9:16) |
| **Files** | Delete to the recycle bin · copy, move, copy image or path · save as JPEG/PNG/WebP/BMP · resize · set as desktop background, lock screen or both · send to (e.g. Bluetooth) · open with · show in Explorer · print |
| **Editing** | Crop with aspect presets and exact pixel values · straighten · rotate and mirror (JPEG **lossless**) · light and color sliders · auto enhance · hold to compare · unlimited undo/redo |
| **Areas** | **Mask** the subject (brush, shapes, depth gradient) and blur the background like a fast lens with bokeh – no halo – or add **panning** motion · **Redact** licence plates, faces or text (blur, pixelate, fill) |
| **Effects & looks** | Blur for the whole image, **iris** or **tilt-shift** with a focus area you drag in the picture, bokeh, chromatic aberration, grain, glow, clarity, pixelate, posterize, vignette · **56 looks** in groups · **extended looks** with sliders (JDM two-tone, duotone, colour splash, paint colour, halation, anamorphic streaks …) · LUT import/export (.cube, Hald, Unity, Unreal) · **lens flares** (11 presets) built from parts – light, iris ring, rays, streak, reflections, lens dirt and **rain drops**, each adjustable, also behind the subject; **several flares as layers** (eye, copy, trash, order, Photoshop keys) · **HSL per colour**, histogram, before/after split · **lens focus** for chromatic aberration and vignette · own **recipes** in the Looks list (favourites, rename, export, import) |
| **Convert** | Right-click in Explorer: **PICTUREit ▸** open, edit, convert to JPG/PNG/WebP, compress for web or e-mail – also for many files at once · convert dialog with size, quality, metadata and name pattern · *Slideshow video* part in the convert dialog |
| **Extended analysis** (optional) | Color channels, mip levels, cube faces, exposure for HDR, pixel values under the cursor, tiling preview · thumbnail cache explorer (thumbcache, Thumbs.db) |
| **Admins** | Install for all users or only for me · choose the image types in the setup · default app for all users by policy · terminal server and Citrix ready (one window per session, no animations in remote sessions, software rendering) · settings fixed by group policy · **interface elements** hideable (also on a setup page) · Windows transparency switchable (off by default) · opt-in update check |


## Requirements

- Windows 10 / 11 or Windows Server 2016 – 2025, 64-bit. **Nothing to install** – the .NET runtime is included.
- HEIF/HEIC, AVIF, JPEG XL and RAW use the Windows codecs if they are installed, otherwise the built-in ImageMagick. JPEG XR needs the Windows codec.

## Quick start

1. Download `pictureit_vX.Y.Z_setup.exe` (or the portable ZIP) from the [releases](https://github.com/complicatiion/PICTUREit/releases) and start it.
2. Setup: **For all users** (recommended, needs administrator rights) or **only for me**. Choose the image types PICTUREit should open (*Recommended* is a good start).
3. Make PICTUREit your viewer: **Settings (gear) → File types → Default apps**, or – as administrator – **Set for all users**.
4. Double-click a picture. **←/→** browse, **Ctrl+wheel** zooms, **double-click** toggles fit/100 %, **E** edits, **G** shows the gallery, **I** the info panel. The **logo** top left opens the menu.

## Editing in short

- **Edit** (E) opens five tabs: *Crop*, *Adjust*, *Effects*, *Areas*, *Looks*. Everything you change can be undone (Ctrl+Z / Ctrl+Y).
- **Crop** works like in Photoshop: drag inside the frame to move the picture, turn the mouse wheel to zoom it, drag corners and edges to change the frame.
- **Blur** in the *Effects* tab: choose *Whole image*, *Iris*, *Tilt-shift*, *Focus plane*, *Spin*, *Zoom* or *Motion*; up to four focus areas; *Protect subject* keeps the masked car sharp. For iris and tilt-shift the focus area is drawn in the picture – drag the centre, the outer line (size), the dashed line (transition) or the round knob (angle).
- **Areas → Mask** (vehicle photos): paint over the car or drag an ellipse around it, then raise *Strength* – the background gets lens blur with bokeh or *Panning* motion. The *gradient* tool lets the blur grow with the depth (*Real depth*). Brush up to size 200 with *Opacity* for soft transitions; the cursor shows **+** (paint) or **−** (Alt: remove). **O** shows the mask, **[ ]** size, **Shift+[ ]** hardness, **B/E/X** brush/eraser, **Shift+click** draws a straight line.
- **Areas → Redact**: drag a frame over a licence plate or face – *Blur*, *Pixelate* or *Fill*, rectangle or ellipse. Click an area to move or resize it, Ctrl+corner for perspective, right-click for the menu, **Del** removes it.
- **Areas → Brush**: paint blur exactly where you want it (size, flow, hardness, softness).
- **Looks**: *Basic* and *Extended* looks by group, favourites with the heart; light leaks, gradients and zoom/speed looks are placed with handles in the picture.
- **Flares** are layers: **Shift+click** adds one, **Alt+click** removes, **Alt+drag** duplicates, **Del** deletes, **H** hides, **Ctrl+J** duplicates, right-click opens the menu. The layer list (eye, copy, trash) sits under the presets; drag a row to change the order.
- **Slideshow** (**F5**): from the gallery selection or the current folder; ← → step, Space pauses, Esc ends. *Create slideshow video* (gallery right-click or convert dialog) writes an MP4.
- **Batch**: *Copy settings* in the editor (arrow next to *Save*), then *Paste settings* on a gallery selection – or save it as a recipe.
- **Collage** (C): up to 50 pictures in a layout or free, own canvas size, spacing, corners, background (colour with presets and own colour, gradient, blurred photo or **transparent**), text that you scale and turn with handles, layers (forward/backward, Ctrl+↑/↓); export as JPG/PNG/WebP – a transparent collage is saved as PNG.
- **Convert** (K, button next to *Edit*) or right-click images in Explorer → **PICTUREit ▸** → *Convert to JPG/PNG/WebP* or *Compress*. The result lands next to the original, nothing is overwritten.
- Hold the compare button (bottom left) to see the original.
- **Save** (disk icon, top right) overwrites the original after a confirmation (*Cancel*, *Save copy* or *Overwrite*) – there is no backup. The **arrow** next to it offers *Save as copy* (`name_copy.jpg`, suffix with `{date}` and `{time}` in the settings) and *Save as …*.
- Rotating a JPEG only changes its orientation tag – no quality loss.

## Keyboard

| Key | Action | Key | Action |
| --- | --- | --- | --- |
| ← → / A D / Space | Previous / next | Ctrl+0 / Ctrl+1 | Fit / 100 % |
| Home / End | First / last | ↑ ↓ / W S / + − | Zoom (also the wheel over the zoom slider) |
| Enter | Full screen | Gallery: arrows / WASD | Move the frame (Shift = select), Enter opens, Space selects |
| E | Edit | R / L | Rotate right / left |
| G | Gallery | I | Info panel |
| F | Filmstrip | T | Checkerboard |
| Del | Recycle bin | F11 / Esc | Full screen / back |
| Ctrl+C | Copy image | Ctrl+Shift+C | Copy path |
| Ctrl+S | Save as (viewer) / Save (editor) | Ctrl+R | Resize |
| Ctrl+Alt+S | Save copy as (viewer) | Alt+← / Alt+→ (gallery) | Folder back / forward |
| Ctrl+O / Ctrl+Shift+O | Open file / folder | Ctrl+, | Settings |
| F2 (gallery) | Rename | Ctrl+A (gallery) | Select all / none |
| K | Convert | C | Collage |
| Ctrl+Alt+C (editor) | Copy settings | Ctrl+Alt+V | Paste settings / batch |
| F5 | Slideshow | Ctrl+J / Del / H (flares) | Duplicate / delete / hide flare |

All keys: **F1** or *Settings → Keyboard*. Lists also scroll with a middle click (like a browser).

## Important notes

- **"Save" overwrites the original.** Use *Save as copy* if you want to keep it. Overwriting is done safely (a crash never leaves a half-written file).
- Edited images are saved in **sRGB**; wide-gamut originals (Display P3, Adobe RGB) are converted. Lossless JPEG rotation keeps everything.
- EXIF data (camera, date, GPS) is carried over when saving JPEG and PNG. Think about GPS data before you share pictures.
- Deleted files go to the recycle bin. On network drives without a recycle bin, Windows asks before deleting permanently.
- If something goes wrong, PICTUREit shows a message and keeps running. To report a problem switch on **Settings → Error analysis → Write log** (*Verbose* for details), reproduce it and attach the log from `%LocalAppData%\PICTUREit\Logs` (also under *Settings → Storage locations → Logs*). The log is **off by default**; crash reports have their own switch (on).
- **Safe mode** for broken graphics drivers: hold **Shift** while starting PICTUREit, use the start menu entry *PICTUREit (safe mode)* or start `PICTUREit.exe --safe` – software rendering, no animations, no preloading. Your settings stay as they are.

## Privacy

Everything runs locally: no account, no telemetry, no online services. A connection is only made when you click the map button in the info panel (opens OpenStreetMap in your browser) or a link in the settings. Settings and your LUTs: `%AppData%\PICTUREit`, thumbnail cache: `%LocalAppData%\PICTUREit\Cache` (portable: `data` next to the app). Details: [licenses/PRIVACY.md](licenses/PRIVACY.md).

## Uninstall

*Windows Settings → Apps → PICTUREit.* The uninstaller asks whether your own settings and LUTs should be deleted too. Portable: delete the folder.

## Credits

The interface is made with **[Avalonia UI](https://avaloniaui.net/)** and **[CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)** on **[.NET](https://dotnet.microsoft.com/)**, images are decoded with **[SkiaSharp](https://github.com/mono/SkiaSharp)**, own decoders, the Windows Imaging Component and **[Magick.NET](https://github.com/dlemstra/Magick.NET)** / **[ImageMagick](https://imagemagick.org/)**; KTX 2 uses **[ZstdSharp](https://github.com/oleg-st/ZstdSharp)**. Icons: **[Material Design Icons](https://pictogrammers.com/library/mdi/)**, font: **[Inter](https://rsms.me/inter/)**. Licenses: [licenses/README.md](licenses/README.md).

## Project & Copyright

PICTUREit is a personal software project by **sksdesign | complicatiion**.

**Project repository:** [github.com/complicatiion/PICTUREit](https://github.com/complicatiion/PICTUREit)
**Website:** [sksdesign.de](https://sksdesign.de)

PICTUREit is released under the **MIT License** ([LICENSE.md](LICENSE.md), copy in [licenses/LICENSE.md](licenses/LICENSE.md)). It is provided without warranty; liability is limited to the extent permitted by law – see [licenses/LEGAL-NOTICE.md](licenses/LEGAL-NOTICE.md) and [licenses/COPYRIGHT.md](licenses/COPYRIGHT.md).

Windows, Windows Server, Unity, Unreal Engine, DaVinci Resolve, Adobe, Photoshop, ImageMagick, Citrix and all other names are trademarks of their respective owners. PICTUREit is not affiliated with or endorsed by them.
