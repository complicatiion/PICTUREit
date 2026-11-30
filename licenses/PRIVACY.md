# Privacy

PICTUREit is **local-first**:

- **No telemetry, no account, no cloud.** PICTUREit does not send any usage data anywhere.
- **No automatic downloads or online look-ups.** Codecs, filters and fonts ship with the program or come from Windows.
- **Network connections** only occur when you
  - click the map button next to a GPS position in the info panel – your browser opens `openstreetmap.org` with the coordinates (OpenStreetMap's privacy policy applies);
  - click a link in the settings (GitHub project page, sksdesign.de) – it opens in your browser.

Images are read and written only where you open or save them. The info panel shows metadata of the file (camera, date, GPS) – it is read locally and not stored elsewhere.

## Data stored by PICTUREit

| Location | Content |
| --- | --- |
| `%AppData%\PICTUREit\settings.json` (portable: `data\settings.json`) | your settings (language, theme, viewer and save options, window size, last folder) |
| `%AppData%\PICTUREit\LUTs\` (portable: `data\LUTs`) | LUTs you imported or created (.cube) |
| `%AppData%\PICTUREit\defaults.json` | initial design chosen in the setup ("only for me" installations) |
| `%LocalAppData%\PICTUREit\Cache\thumbs\` (portable: `data\cache`) | thumbnails of viewed folders (WebP, size-limited, deleted oldest first); file names are hashes |
| `%LocalAppData%\PICTUREit\Cache\temp\` | the converted picture when you set a non-JPEG image as desktop background |
| `%ProgramData%\PICTUREit\defaults.json`, `…\LUTs\` | machine-wide defaults and shared LUTs (setup / administrator, read only) |

Settings → *Clear cache* removes the thumbnails at any time; uninstalling offers to remove your settings and LUTs.
