# Helium Transcribe

Private, offline transcription for Windows 10+. Drop in a recording, watch the
transcript build itself section by section, on your own laptop. Nothing uploaded, ever.

By **Helium Systems**. Alpha 1 — built for confidence first, shipped when it earns it.

## What Alpha 1 does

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
  reopen the same file, and it resumes where it left off.
- Names dictionary: add people/place/company spellings once; they are fed to the
  engine so names stop being the main source of mistakes.
- Export .txt (with timestamps), .srt subtitles, or copy plain text.
- Fast (Parakeet, Pro) and World languages (Whisper Turbo, Pro) are shown in the
  model picker and honestly marked as coming later. They do not pretend to work.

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
| org.k2fsa.sherpa.onnx | not yet referenced (latest 2.0.4, Apache-2.0) | Planned for Alpha 2 Fast/Parakeet. Not added until wired, to keep Alpha 1 lean. |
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

Speaker labels · Fast/Parakeet engine (Alpha 2) · World/Turbo model · batch queue ·
watch folder · second "perfect" pass · licence keys / Dodo checkout · Microsoft
Store package · auto-update · code signing · macOS build (Windows first;
Core is cross-platform so a Mac UI can reuse the engine later — WPF itself
is Windows-only, Mac will need its own UI shell).

## Licence

Proprietary, © Helium Systems, all rights reserved (Halo to confirm wording).
Third-party notices: see `THIRD-PARTY-NOTICES.md`.
