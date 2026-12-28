<div align="center">

<img src="docs/images/logo.svg" width="72" alt="">

# Clipora

**Cuts the part you need out of a long recording and makes it several times smaller.**<br>
Drop a video, set the edges, press “Save”.

  <a href="https://github.com/Vlad0s78/Clipora/releases/latest"><img src="https://img.shields.io/github/v/release/Vlad0s78/Clipora?style=flat-square&color=12694A&label=release" alt="release"></a>
  <a href="https://github.com/Vlad0s78/Clipora/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/Vlad0s78/Clipora/ci.yml?branch=main&style=flat-square&label=build" alt="build"></a>
  <img src="https://img.shields.io/badge/Windows_11-x64-3D3D3A?style=flat-square" alt="Windows 11 x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-3D3D3A?style=flat-square" alt="MIT"></a>

[**Download**](https://github.com/Vlad0s78/Clipora/releases/latest) · [Features](#features) · [Graphics cards](#which-graphics-card-do-i-need) · [Shortcuts](#shortcuts) · [Русский](README.md)

</div>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/window-en-dark.webp">
  <img src="docs/images/window-en-light.webp" alt="The Clipora window: video, a timeline with a selected fragment and the save panel" width="100%">
</picture>

<div align="center">
<sub>This 14-second fragment took 84 MB of the original recording and was saved as 12 MB.</sub>
</div>

## Features

### A timeline that is easy to grab

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/timeline-en-dark.webp">
  <img src="docs/images/timeline-en-light.webp" alt="A zoomed timeline with keyframes, the audio waveform and time fields" width="100%">
</picture>

- **The handles sit outside the fragment**, and the playhead is grabbed by its flag on the ruler. They never get in each other's way, even at the same point.
- **Zoom down to a single frame:** <kbd>Ctrl</kbd> + wheel zooms into the spot under the cursor, and a minimap shows where you are.
- **Snapping** to the playhead, keyframes and file edges. Hold <kbd>Alt</kbd> to turn it off for a moment.
- **Exact time** can be typed in: `2:31.20`, `2:31,2` or just `151.2`.
- **Undo** for every edge change: <kbd>Ctrl</kbd> + <kbd>Z</kbd>.

### You know the size in advance

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/panel-en-dark.webp">
  <img src="docs/images/panel-en-light.webp" alt="The save panel: quality and size estimate, saving without re-encoding, progress, result" width="100%">
</picture>

- **Three quality levels** instead of bitrates and profiles: “Like the original”, “Balanced” and “Smaller file”.
- **An estimate before saving.** Clipora encodes a few short samples with your own encoder and shows the expected size.
- **Without re-encoding.** The fragment is saved in seconds with the original quality, and the app tells you how far the start will move.
- **The file never grows.** If the new copy came out larger than the original, the original quality is kept.
- **Audio and subtitles stay:** every track is saved, and the ones you do not need can be unchecked.

### Several files at once

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/queue-en-dark.webp">
  <img src="docs/images/queue-en-light.webp" alt="The queue: the first file is saved, the second is being saved, the third is waiting" width="100%">
</picture>

Each file has its own edges, and one button saves them all. A finished file can be copied and pasted straight into a chat or a folder.

### Also

- **Everything stays on your computer.** Clipora does not go online, collects no statistics and never changes the source file.
- **Light and dark themes** that follow Windows, in English and Russian.
- **Explorer menu:** “Trim in Clipora” for one or several videos.

## Install

| File | Best for |
|---|---|
| [`clipora-win64-setup.exe`](https://github.com/Vlad0s78/Clipora/releases/latest) | A regular installation with a shortcut and an Explorer menu entry |
| [`clipora-win64-portable.zip`](https://github.com/Vlad0s78/Clipora/releases/latest) | Extract and run. Leaves the registry alone and keeps its data next to itself |

Requires Windows 11 x64. FFmpeg is included. Opens **MP4, MKV, MOV, WebM and AVI**.

## Which graphics card do I need

Any, and Clipora works even without one. At startup it checks what your computer can do and takes the first option that works:

| Your computer has | Clipora uses | Speed |
|---|---|---|
| A card that encodes **AV1**: GeForce RTX 40 or newer, Intel Arc, Radeon RX 7000 or newer | AV1 | Fast, the processor stays almost free |
| A card that encodes **HEVC**: most GeForce, Radeon and integrated Intel graphics of recent years | HEVC | Fast, the processor stays almost free |
| Neither | AV1 on the processor | Slower, with similar quality |

If an older card lacks the newer encoding modes, Clipora falls back to basic ones. If the card is busy or fails halfway, the processor finishes the file.

> [!NOTE]
> Tested on real hardware: GeForce RTX 2060 and running without a graphics card. If something goes wrong on yours, please [open an issue](https://github.com/Vlad0s78/Clipora/issues) and attach the log from Settings → Activity log. It shows which encoders are available and why. Check the log before sending it, since it contains paths to your files.

<details>
<summary><b>How visible is the compression</b></summary>

<br>

Quality was measured with VMAF, where 100 means identical to the source, on two 1080p clips.

| Level | HEVC on GeForce RTX 2060 | AV1 on the processor |
|---|---:|---:|
| Like the original | 97.7–99.2 | 96.8 |
| Balanced | 96.7–97.9 | 95.6 |
| Smaller file | 92.9–93.9 | 92.7 |

The other encoders use similar settings that have not been measured yet.

The container is kept, except for AVI and WebM, whose compressed copies become MP4. MOV also becomes MP4 when the video is encoded as AV1. Audio is copied as is, or converted to AAC when the new container requires it.

</details>

## Shortcuts

| Key | Action |
|---|---|
| <kbd>Space</kbd> | Play or pause |
| <kbd>I</kbd> <kbd>O</kbd> | Start and end the fragment at the playhead |
| <kbd>J</kbd> <kbd>K</kbd> <kbd>L</kbd> | Backward, stop, forward. Repeat to go up to 8× faster |
| <kbd>←</kbd> <kbd>→</kbd> | One frame, or one second with <kbd>Shift</kbd> |
| <kbd>+</kbd> <kbd>−</kbd> | Zoom |
| <kbd>Ctrl</kbd> + <kbd>Z</kbd>, <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>Z</kbd> | Undo and redo |
| <kbd>Ctrl</kbd> + <kbd>O</kbd> | Open a file |

The first six can be changed in the settings. The keyboard layout does not matter.

## Build from source

Requires [.NET SDK 10](https://dotnet.microsoft.com/download) and PowerShell 7.

```powershell
dotnet restore Clipora.sln --locked-mode
pwsh -NoProfile -File src/Clipora.Packaging/scripts/Get-VerifiedMediaTools.ps1 -Development
dotnet build Clipora.sln -c Release --no-restore
dotnet test Clipora.sln -c Release --no-build --no-restore
```

The second command downloads FFmpeg and checks its SHA-256 against [`ffmpeg/PROVENANCE.json`](ffmpeg/PROVENANCE.json), because the binaries are not in the repository. The architecture is described in [CLAUDE.md](CLAUDE.md).

---

<div align="center">
<sub>
<a href="LICENSE">MIT License</a> · <a href="THIRD_PARTY_NOTICES.md">Third-party notices</a> · C#, WinUI 3, FFmpeg<br>
Frames in the screenshots: Big Buck Bunny (peach.blender.org) and Tears of Steel (mango.blender.org), © Blender Foundation, CC BY 3.0
</sub>
</div>
