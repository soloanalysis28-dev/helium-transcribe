# Helium Transcribe

Private, offline transcription for Windows 10+. Drop in a recording, watch the
transcript build itself section by section, on your own machine. Nothing is uploaded to the cloud.

By **Helium Systems**. Alpha 10 (0.10.0-alpha.10) — built for confidence first,
shipped when it earns it.

## Changelog

- **Alpha 10** — **Microsoft Store beta prep.** MSIX packaging
  (`packaging/`, placeholder Partner Center identity, self-contained
  publish, version 0.10.0.0, Logo D Store assets, CI builds an unsigned
  .msix the Store re-signs), Store build flag (`-p:StoreBuild=true`)
  disabling the GitHub updater ("Updates via Microsoft Store"), settings
  dated backups + corrupt-file restore with a plain message (no silent
  Names loss), honest README gates. Not submitted — Halo reserves the
  name and uploads. Listing assets: `docs/store/`.

- **Alpha 1** — core: Rail interface, logo A/D picker, section engine
  (pause-split, overlap-stitched, crash-resume), Whisper Small first-run
  download, TXT/SRT/Copy export, Names dictionary.
- **Alpha 2** — polish + accuracy: dark/light themes, one geometry system
  (balanced buttons/icons), modern scrollbar, smooth animations,
  virtualized transcript, join-repeat fix, Done-in counter, auto-harvested
  names + context carryover, temperature-fallback speed cap, timing log.
- **Alpha 9** — sidebar restored to Alpha 1 size (88px rail, stacked icon+label, Helium/Transcribe wordmark, no expand toggle).
- **Alpha 8** — **EXPORT animation bug fix.** Chevron no longer
  snaps back after rotating, collapse no longer flashes opaque,
  staggered format buttons no longer flash before their delay,
  rapid EXPORT clicks reverse smoothly from the current height,
  expanded grid returns to exact Auto height (no clipping on
  resize). Motion helpers (Rotate/GlideY/FadeOut) fixed at the
  root: base value = final state, so nothing snaps back. Plus
  quirky sidebar micro-animations (Muse-style): nav icon wiggle
  on hover / overshoot pop on select, theme sun-moon spin-flip,
  logo balloon bob on hover, model artwork life (shoe tilt,
  scales sway, globe turn) — hover/select only, no loops.
  Ghost-artifact fix: page transitions are sequential (old page
  fully hidden before new appears, no overlapping double-text),
  hover pill snaps instead of trailing. Sidebar back to original
  slim 64px rail — expand-to-220 removed, animations only.
- **Alpha 7** — **Manus trio complete + console motion.** Balanced
  (scales) and World (earth globe with continents) are Manus artwork
  used exactly as-is beside Halo's winged shoe. One motion system
  (`Services/Motion.cs`): page crossfade/slide with a gliding nav
  selection pill, model-tile pop with colour-faded selection and
  explanation crossfade, EXPORT height expand with rotating chevron
  and staggered format buttons, button hover lift / press squash /
  focus-ring fade, radio dot pop, theme crossfade, progress glide +
  shimmer while transcribing, section append rise, status fade-swap,
  dialog rise/scale, scrollbar thumb fade, window-open entrance. Left rail is Muse-style: slim 64px icon rail, sliding hover tooltips, expand/collapse to 220px with staggered labels (persisted), hover pill glide; model tiles share the language (hover lift, label slide, sliding tooltip, select pop).
  Opacity/transform only, quintic ease-out, 180–320 ms; respects the
  Windows animation-effects setting (reduced motion = instant).
  Engine version unchanged (4).
- **Alpha 6** — **sidebar, Halo's design.** Right panel is now the
  Model icon trio: Fast (Halo's exact winged-shoe artwork, used as-is),
  Balanced (scales), World (globe); the explanation appears neatly
  below for the selected model only, EXPORT is one button that expands
  the format grid, and the Private by design card uses neutral
  language: "Everything stays on your machine. Nothing is uploaded to
  the cloud." Engine version unchanged (4).
- **Alpha 5** — **in-app updates.** Settings → Updates: check, download
  (progress + SHA-256 verified), restart to update. GitHub Releases is
  the feed (prereleases, `v0.5.0-alpha.5` tags, win-x64 zip + `.sha256`);
  quiet check on startup (toggle in Settings), never interrupts a
  transcription, models/transcripts in LocalAppData are never touched,
  replaced files are backed up under `updates\backup-<version>`.
  Engine version unchanged (4). Also in Alpha 5: **Logo D app icon**
  (taskbar/Alt-Tab, multi-size .ico) and **exports** — Word (.docx),
  PDF, Text, Markdown, Subtitles (.srt + WebVTT), JSON, Copy; document
  formats carry title/date + timestamp headings, hand-rolled in Core
  with zero dependencies (PDF: Helvetica/WinAnsi, Latin accents safe).
- **Alpha 4** — **Fast engine: NVIDIA Parakeet TDT 0.6B v3 (int8) via
  sherpa-onnx.** Selectable in the model picker, persisted; ~466 MB
  checksum-verified download on first use (official sherpa-onnx release
  archive, unpacked with Windows' built-in tar), then fully offline.
  English + 24 European languages, several times faster on long files,
  ~2–3.5 GB RAM while running (plain warning under 4 GB free, Balanced
  fallback offered if download/unpack fails). Names list does not apply
  to Fast (no prompt input); delete-model in Settings. Engine version 4:
  older saved transcripts re-transcribe fresh.
- **Alpha 3** — Edit tab (listen per section, fix in place, learn corrected
  names), themed custom title bar, and **Transcribe again** with
  engine-version stamping: saved transcripts from older versions are
  re-transcribed fresh instead of silently reused (edited sections kept),
  and the status line says plainly what was resumed vs freshly done.

## What Alpha 10 does

- Rail interface (clean, slim sidebar): Transcribe / Edit / Library / Names / Settings.
- Edit tab: play any section from its timestamp (loop + 0.75×/1×/1.25× speed),
  fix names/spellings in place — edits save instantly, persist across resume,
  flow into export, and corrected names are learned into the Names dictionary.
- Both official logos ship: **D** (side-profile balloon talking into a mic, default)
  and **A** (talking face). The user picks in Settings; the choice is remembered.
- Drop or choose wav / mp3 / m4a / flac / ogg (and video with audio).
- **Balanced model works end to end**: Whisper Small, downloaded once on first use
  (about 190 MB, checksum-verified, resumable), then fully offline.
- Long recordings are split at natural pauses into sections of at most ~28 seconds
  with a small overlap, transcribed in order, stitched clean, and appended live
  ("Section 12 of 48"). This is not optional polish: feeding Whisper a whole long
  file makes it skip sentences (benchmarked 2026-12-30).
- Every finished section is saved immediately. Close the app or stop halfway,
  reopen the same file, and it resumes where it left off. Saved jobs carry an
  engine version: after an update that changes transcription output, old
  sections are re-transcribed fresh (hand-edited sections are kept), the
  status line says what was resumed vs freshly done, and **Transcribe again**
  deletes the saved job and starts from scratch any time.
- Names dictionary: add people/place/company spellings once; they are fed to the
  engine so names stop being the main source of mistakes.
- Export .txt (with timestamps), .srt subtitles, or copy plain text.
- **Fast model works end to end**: NVIDIA Parakeet TDT 0.6B v3 int8 via
  sherpa-onnx, same section engine/Edit/export. World languages (Whisper
  Turbo) is shown in the picker and honestly marked as coming later.

## Build

Needs the .NET 8 SDK. On Windows:

```
dotnet build HeliumTranscribe.sln -c Release
dotnet test tests/HeliumTranscribe.Core.Tests -c Release
dotnet run --project src/HeliumTranscribe.App
```

Core (`src/HeliumTranscribe.Core`) is cross-platform net8.0 and its tests run
anywhere. The app is net8.0-windows WPF; `EnableWindowsTargeting` lets it
compile-check on Linux, but it only runs on Windows 10+.

## Packages pinned (checked 2026-12-30)

| Package | Version | Why this version |
|---|---|---|
| Whisper.net + Whisper.net.Runtime (+ NoAvx) | **1.8.1** | Newest Whisper.net (1.9.6) needs Windows 11 and .NET 10. 1.8.1 keeps Windows 10 + .NET 8 working. MIT. |
| NAudio | **2.4.0** | NAudio 3.x needs .NET 9+. 2.4.0 is the last .NET 8 line. MIT. |
| org.k2fsa.sherpa.onnx | **2.0.4** | Parakeet Fast runtime; net8.0 + win-x64 native runtime verified 2026-12-31. Apache-2.0. |
| xunit / Microsoft.NET.Test.Sdk | 2.9.2 / 17.11.1 | Core tests. |

Model: `ggml-small-q5_1.bin` (190,085,487 bytes, SHA-256
`ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb`, verified
against the benchmark copy) from the whisper.cpp model repository on Hugging Face.
Downloaded on first use into `%LocalAppData%\HeliumTranscribe\models`, never
committed to this repo. A bundled-model installer is a later option.

## Confidence gates (before anyone pays)

- [x] Core tests green in CI on every push (planner, stitcher, harvester,
      editing, exports, updater parsing, model catalog, settings backup)
- [x] Windows CI build green; Alpha 5-10 prereleases publish automatically
- [x] Halo's laptop real files: 7-min in ~30s (~14x realtime), 15-min
      complete, 31-min in 10 min vs TurboScribe 30, zero join repeats
- [ ] Fast/Parakeet completes a real file on Halo's machine (speed/RAM/accuracy)
- [ ] 1-hour real recording: sections append live, no skipped sentences
- [ ] Kill the app mid-job, reopen: resumes clean on hardware
- [ ] Updater swap end-to-end on Halo's machine; Alpha 9/10 sidebar eyeballed
- [ ] Word/PDF exports opened in real Word; Edit playback feel checked
- [ ] Clean Windows 10 install (Store MSIX or installer; SmartScreen path)
- [ ] Licence keys + Dodo checkout + free/Pro limits decided and proven

## Deferred (honest list)

Speaker labels · World/Turbo model · batch queue · watch folder · second
"perfect" pass · licence keys / Dodo checkout · Store submission (package
ready, awaiting name reservation) · code signing for direct downloads ·
macOS build (Windows first;
Core is cross-platform so a Mac UI can reuse the engine later — WPF itself
is Windows-only, Mac will need its own UI shell).

## Licence

Proprietary, © Helium Systems, all rights reserved (Halo to confirm wording).
Third-party notices: see `THIRD-PARTY-NOTICES.md`.

Fast model: `sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8.tar.bz2`
(488,140,948 bytes, SHA-256
`45894326b0394a80b928be7f80dad937e94275acd0ebbd8de356c95f4d539f9d`,
verified against the benchmark copy) from the official sherpa-onnx
GitHub release. NVIDIA Parakeet weights are CC BY 4.0 — credit NVIDIA.
Downloaded on first use into `%LocalAppData%\HeliumTranscribe\models`,
never committed to this repo.

## Releasing (so the in-app updater sees it)

Every shippable change bumps the alpha number (`AppVersion.Display` /
`Version`, csproj `Version`, sidebar badge) — the updater compares
semver tags, so an unbumped build is invisible to it. CI must publish a
GitHub **prerelease** per push to main, tagged from `AppVersion`, with
`HeliumTranscribe-Alpha<N>-win-x64.zip` + `.sha256` sidecar assets.
The workflow in `.github/workflows/build.yml` is synced with GitHub (Alpha 10) and already does this, plus builds the unsigned Store .msix artifact. Note: the GitHub App cannot push workflow files — workflow changes go via the GitHub web editor in Halo's browser.
