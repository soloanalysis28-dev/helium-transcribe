# Helium Transcribe

Private, offline transcription for Windows 10+. Drop in a recording, watch the
transcript build itself section by section, on your own laptop. Nothing uploaded, ever.

By **Helium Systems**. Alpha 4 (0.4.0-alpha.4) — built for confidence first,
shipped when it earns it.

## Changelog

- **Alpha 1** — core: Rail interface, logo A/D picker, section engine
  (pause-split, overlap-stitched, crash-resume), Whisper Small first-run
  download, TXT/SRT/Copy export, Names dictionary.
- **Alpha 2** — polish + accuracy: dark/light themes, one geometry system
  (balanced buttons/icons), modern scrollbar, smooth animations,
  virtualized transcript, join-repeat fix, Done-in counter, auto-harvested
  names + context carryover, temperature-fallback speed cap, timing log.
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

## What Alpha 4 does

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

- [ ] Core tests green (section planner, stitcher, SRT, job resume)
- [ ] Windows CI build green, installer artifact produced
- [ ] Halo's laptop: real speed + memory on the benchmark clips
- [ ] 1-hour real recording: sections append live, no skipped sentences at joins
- [ ] Kill the app mid-job, reopen: resumes, no lost or duplicated sections
- [ ] Old/low-end machine: UI never hangs, Stop always responds
- [ ] Installer on a clean Windows 10 machine (SmartScreen path decided)
- [ ] Logo A/D picker, Names, export txt/srt checked by hand

## Deferred (honest list)

Speaker labels · Fast/Parakeet engine · World/Turbo model · batch queue ·
watch folder · second "perfect" pass · licence keys / Dodo checkout · Microsoft
Store package · auto-update · code signing · macOS build (Windows first;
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
