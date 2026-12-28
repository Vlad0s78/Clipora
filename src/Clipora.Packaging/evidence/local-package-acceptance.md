# Package acceptance

Clipora 0.3.0 build 3, verified on Windows 11 x64 build 26300 on 2026-12-29. Both packages were built by `Build-Packages.ps1` from a clean Git worktree.

## Setup

- silent per-user installation over Clipora 0.2.0 completed with exit code 0;
- the 0.2.0 Explorer entries `Clipora.Compress` were removed, `Clipora.Open` was present for all five extensions;
- installed application opened a video, saved a trimmed fragment, queued two more files passed on the command line and exited with code 0;
- shortcuts and the language stored by 0.2.0 were kept;
- bundled FFmpeg SHA-256: `6099366F31293CDC6C283EA44FFB32F07E3139CD0CAF6D0DB652A7D064D089CB`;
- license files and the font license were present, the portable marker was absent;
- silent uninstall completed with exit code 0, the installation directory and all Clipora-owned Explorer keys were absent afterwards, user settings were kept.

## Portable

- the published payload with `portable-data/.clipora-portable` opened three videos, saved them as a queue and exited with code 0;
- settings and logs were written below `portable-data`;
- without `ffmpeg.exe` the application reports the missing file and exits instead of staying in the background.

## Not covered

- display scaling above 100 % and high contrast themes;
- AMD and Intel graphics, NVIDIA cards with AV1 encoding and NVIDIA cards older than the RTX 20 series.

The release workflow repeats build, tests, payload validation and checksum generation on a fresh GitHub-hosted Windows runner.
