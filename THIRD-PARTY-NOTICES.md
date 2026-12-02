# Third-party notices

TJ's Unreleased Collection Manager bundles or depends on the following
third-party components. Their licenses remain in force for those
components.

## Chromaprint (fpcalc)

- Project: https://acoustid.org/chromaprint
- Version bundled: 1.6.2 (`chromaprint-fpcalc-1.6.2-windows-x86_64.zip`)
- License: GNU Lesser General Public License v2.1 or later.
- Use: the unmodified official `fpcalc.exe` binary is embedded in the
  app and extracted at runtime to compute audio fingerprints. Source is
  available from the project site above.

## FLAC

- Project: https://xiph.org/flac/
- Version bundled: 1.4.3 (`flac-1.4.3-win.zip`, Win64 build)
- License: BSD-style Xiph.org license for the FLAC libraries and tools
  (see COPYING.Xiph in the FLAC distribution).
- Use: the unmodified official `flac.exe` and `libFLAC.dll` are embedded
  and extracted at runtime to convert WAV sources to FLAC.

## TagLibSharp

- Project: https://github.com/mono/taglib-sharp
- Version: 2.3.0
- License: GNU Lesser General Public License v2.1.

## NAudio

- Project: https://github.com/naudio/NAudio
- Version: 2.2.1
- License: MIT.

## Song data

Checklist data (titles, eras, portions, qualities, links, notes) is
derived from The Weeknd Tracker community spreadsheet. No audio is
included in this repository or the app, and the app never downloads
audio.
