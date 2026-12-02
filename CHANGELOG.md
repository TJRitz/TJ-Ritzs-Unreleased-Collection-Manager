# Changelog

## 1.0.0 — 2026-12-02

First release of TJ's Unreleased Collection Manager.

- Bundled 419-song checklist parsed from The Weeknd Tracker, with resync
  from an updated `tracker-master.json`.
- Library scan with Chromaprint fingerprinting: Have / Upgrade available /
  Missing / Needs ears per song, plus an unmatched-files list.
- Grab queue sorted by upgrade value (grails first, full songs before
  snippets): open link, open next 5, skip/unskip, mark grabbed, and
  status-only link liveness checks (never downloads audio).
- Downloads watcher: fingerprint-verified replacement (same recording +
  same length replaces; uncertain keeps both and flags needs-ears),
  spectral fake-lossless detection, automatic tagging and filing into
  year-first era folders. Backups, duplicates, and needs-ears folders —
  nothing is deleted.
- TJ's tagging method: plain `disc - track - title` filenames with icons
  only in tags; per-song title icons, per-era album icons; birth-name
  lyricists, slash-joined producer composers, sample comments; WAV to
  FLAC conversion, lossy formats kept honest.
- Explicit icons are never guessed: tracker-proven statuses are pre-filled
  with evidence, unknowns wait for TJ's ears with a per-song toggle and
  one-click retagging.
- Dashboard with overall and per-era progress, grails secured, and a full
  activity log.
- Verification suite (88 checks): title/duration matching, Chromaprint
  match/mismatch decisions on real encodes, spectral transcode detection
  on known fixtures, tagging round-trips across WAV/FLAC/MP3/M4A, queue
  ordering, and state transitions.
