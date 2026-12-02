# TJ's Unreleased Collection Manager

A Windows companion app for building the complete collection of every leaked
unreleased Weeknd song — organized by era, tagged TJ's way.

**This app never downloads audio.** You click download on the host page in
your own browser. The app does everything around that click: it knows what
you have, what upgrades exist, and what's missing; it queues the grabs;
and when a download lands it verifies the recording, tags it, and files it
into your collection automatically.

## What it does

- **Library scan** — point it at your music folders and Downloads. It reads
  tags, durations, and bitrates, fingerprints every file with Chromaprint,
  and matches your copies against the bundled 419-song checklist from
  The Weeknd Tracker. Every song lands in one state: **Have**,
  **Upgrade available**, **Missing**, or **Needs ears**.
- **Grab queue** — missing songs and upgrades sorted by value: grails first,
  full songs before snippets, biggest quality jumps first. **Open link**
  opens the tracker link in your browser; **Open next 5** opens five at
  once. **Check links** verifies which links are still alive (status only —
  it never downloads the audio). Skip songs and come back later.
- **Downloads watcher** — watches your Downloads folder. When a song lands:
  - fingerprint-matches it against your existing copy (same recording +
    same length replaces; anything uncertain keeps both copies and flags
    **needs ears** — snippets never replace full songs),
  - runs a spectral fake-lossless check (MP3s dressed up as FLAC get
    flagged, warn-only),
  - tags it TJ's way and files it into `2013 - Kiss Land`-style era
    folders. Replaced copies go to `_Backups`, lower-quality duplicates to
    `_Duplicates`, uncertain arrivals to `_NeedsEars`. Nothing is deleted.
- **Dashboard** — progress across all 419 songs, per-era bars, grails
  secured, recent activity.

## TJ's tagging method (built in)

- Filenames: `1 - 3 - Title.flac` — plain, single-digit numbers, **icons
  never in filenames**.
- Title tag icon per song: 🅴 explicit, 🅲 clean, 🅸 instrumental.
  Album tag icon per era as a whole (an explicit era is 🅴 even though its
  clean songs keep their 🅲 title tags — that's why every track has its
  own tag).
- LYRICIST in full birth names (Abel Makkonen Tesfaye, plus featured
  artists where known), COMPOSER in producer artist names, `/`-separated
  with no spaces. Samples documented in COMMENT. Embedded cover art is
  preserved from your source file.
- WAV converts to FLAC; lossy sources keep their format (never
  fake-upconverted). Track order is chronological inside each era.

### The honest limit: explicit icons

The app cannot listen to lyrics, so it never guesses an explicit icon.
Songs the tracker notes prove explicit/clean/instrumental are pre-filled
with their evidence; everything else starts as **Unknown — needs ears**.
Set each song's status in the Library tab as you hear them (or after
Aurora's transcription pass), then hit **Apply tags to collection** and
every filed copy updates — including era album icons when they flip.

## First run

1. **Settings**: add your music folders (where your unreleased album
   lives), confirm the Downloads folder, and pick a collection folder.
   Save.
2. **Library**: hit **Scan library**. Your copies get matched against the
   419-song checklist.
3. **Grab Queue**: hit **Open next 5**, download each song in your
   browser, and watch the watcher file them. Use **Check links** to skip
   dead links, **Skip** to defer, **Grabbed** to file a download manually.
4. **Activity**: anything unmatched or uncertain waits here for your call.
   Pick the checklist song and hit **File it** — fingerprint verification
   still runs.

## Updating the checklist

The 419-song checklist is bundled in the exe. When the tracker moves,
drop an updated `tracker-master.json` path into Settings and hit
**Resync checklist**.

## Building

Requires the .NET 8 SDK on Windows.

```powershell
.\build.ps1
```

That downloads the official Chromaprint `fpcalc.exe` and FLAC tools into
`tools\`, runs the verification suite, and publishes a single-file
self-contained `win-x64` exe to `publish\`.

### Enabling CI (one-time)

The GitHub integration used to create this repo cannot write workflow
files (GitHub returns `403 Resource not accessible by integration`), so
the ready-made workflow ships as `build-workflow.yml` in the repo root.
To turn CI on: on GitHub, **Add file → Create new file**, name it
`.github/workflows/build.yml`, paste the contents of `build-workflow.yml`,
and commit. Every push to `main` then builds, runs the verification
suite, checks the embedded 419-song checklist, and uploads the exe as an
artifact.

## Third-party tools

- [Chromaprint](https://acoustid.org/chromaprint) `fpcalc` — audio
  fingerprinting (LGPL 2.1+; see THIRD-PARTY-NOTICES.md).
- [FLAC](https://xiph.org/flac/) — lossless conversion (BSD-style Xiph
  license).
- [TagLibSharp](https://github.com/mono/taglib-sharp) — metadata.
- [NAudio](https://github.com/naudio/NAudio) — Windows audio decoding for
  the spectral check.

Song data comes from The Weeknd Tracker community spreadsheet. This app
contains no audio and downloads none.

## License

zlib — see LICENSE.
