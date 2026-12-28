# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build and test

Requires .NET SDK 10 (pinned in `global.json`) and PowerShell 7. Windows 11 x64 only.

```powershell
dotnet restore Clipora.sln --locked-mode                 # packages.lock.json files are committed
dotnet build Clipora.sln -c Release --no-restore -p:IncludeBundledMediaTools=false
dotnet test Clipora.sln -c Release --no-build --no-restore
```

`IncludeBundledMediaTools=false` is what CI uses: `ffmpeg.exe`/`ffprobe.exe` are **not** in git (only `ffmpeg/PROVENANCE.json` and license files are), and `Clipora.App.csproj` fails the build with a clear error if they are missing. A build with that flag also **removes** `Tools/ffmpeg` from the output directory, and the app does not start without it: build again without the flag before running or handing over the executable. To build/run the app for real, fetch the pinned, SHA-256-verified binaries first:

```powershell
pwsh -NoProfile -File src/Clipora.Packaging/scripts/Get-VerifiedMediaTools.ps1 -Development
```

Single project / single test:

```powershell
dotnet test tests/Clipora.Core.Tests/Clipora.Core.Tests.csproj
dotnet test tests/Clipora.Core.Tests/Clipora.Core.Tests.csproj --filter "FullyQualifiedName~TrimRangeTests"
```

`TreatWarningsAsErrors` is on solution-wide (`Directory.Build.props`), so any new warning breaks the build.

Packaging scripts read the version from `VersionPrefix` and `CliporaBuild` in `Directory.Build.props` and reject anything but three numeric components. A version bump also has to update the literals that do not derive from them: `AssemblyVersion` and `FileVersion` in the same file, and `assemblyIdentity` in `src/Clipora.App/app.manifest`. Add a `CHANGELOG.md` entry (in Russian).

Packaging (Inno Setup 6 required, including for the tests):

```powershell
pwsh -NoProfile -File src/Clipora.Packaging/scripts/Get-VerifiedMediaTools.ps1   # no -Development: also fills artifacts/release-inputs
pwsh -NoProfile -File src/Clipora.Packaging/tests/Test-Packaging.ps1             # parses scripts, checks ZIP determinism, asserts gates pass
pwsh -NoProfile -File src/Clipora.Packaging/scripts/Build-Packages.ps1 -DryRun   # JSON plan and gate report only
```

If `Test-Packaging.ps1` fails only on the Candidate gate, `artifacts/release-inputs` is missing: the `-Development` fetch does not create it.

## Architecture

Layered by dependency direction: `Core` ← `FFmpeg` ← `Media`, plus `Shell`, all consumed by the WinUI `App`.

- **Clipora.Core** (`net10.0`, no dependencies) — interfaces, records/models, and pure policy classes that hold the testable decisions: encoder quality values (`CompressionProfile`), containers and tracks (`OutputContainerPolicy`, `OutputStreamPolicy`), GPU decoding (`HardwareDecodingPolicy`), error reasons (`FailureClassifier`), and everything the timeline does apart from drawing (`TimelineViewport`, `TimelineRuler`, `TimelineHitTest`, `TimelineSnapping`, `TrimSelectionMath`, `TimeFieldEditor`, `TrimHistory`). Most unit tests target this project.
- **Clipora.FFmpeg** — process-level implementations. `VideoProcessingService` orchestrates one job: detect encoder → build command → run → keep the original streams instead if the encoded copy is larger → finalize, always writing to a temp file and deleting it in `finally`. `EncoderDetector` probes names in `PreferredEncoderNames` order (NVENC/QSV/AMF AV1, then HEVC, then `libsvtav1`) by encoding one black frame, stops at the first that works, and caches that result for the process lifetime (a result with no available encoder is deliberately not cached, so a transient driver failure is retried). `App` warms the probe up in the background at startup and logs what it found. `VideoEncoderArguments` is the only place that spells out encoder options; the probe, `SizeSampler` (size estimate) and the real encode share it. `FFmpegCommandBuilder` emits an argument *list* (never a shell string); `FFmpegProgressParser` reads `-progress pipe:1` output. `FfmpegRunner` cancels by writing `q` to stdin, then kills the process tree if FFmpeg does not exit. Every child process must be passed to `ChildProcessJob.Shared.Attach` right after it starts, otherwise it outlives a crash of the app.
- **Clipora.Media** — `FrameStripService` (timeline frames, cached under the app data cache directory) and `WaveformService`. Bump `CacheSchemaVersion` when the rendered output changes, otherwise old cached frames are reused.
- **Clipora.Shell** — `CliporaCommandLine` (`<path>` = open; `--compress <path>` is still accepted from old menu entries) and HKCU-only Explorer registration: one verb, `Clipora.Open`; the `Clipora.Compress` keys of 0.2.0 are only ever deleted. Portable installs get `DisabledExplorerIntegrationService` instead — portable mode never touches the registry.
- **Clipora.App** — WinUI 3, unpackaged and self-contained. `App.ConfigureServices()` is the single composition root (`Microsoft.Extensions.DependencyInjection`); MVVM via `CommunityToolkit.Mvvm` `[ObservableProperty]`/`[RelayCommand]`; Serilog rolling file logs. There is one working window: `MainView` (title bar, tabs, video, timeline, dialogs), `SavePanel` and `SettingsDialog`. `WorkspaceViewModel` holds the open files; its partial files cover the save panel (`.Panel.cs`, `SavePhase`) and saving (`.Saving.cs`), `ClipViewModel` holds one file. `Controls/TimelineView` draws the timeline and turns pointer input into edges, `Playback/` drives the preview.
- **Strings** live in `Strings/{en-US,ru-RU}/Resources.resw` as flat keys and are read through `Loc.T/F/N` (`x:Uid` is not used) — never hard-code user-facing text. `LocalizationTests` fails on keys that are missing in either language. Changing the language recreates `MainView`; state survives in the view models.
- **Look**: colours, fonts and icons come from `Themes/Tokens.xaml`, `Icons.xaml` and `Controls.xaml`. Green (`CliporaFragment*`) means only the selected fragment and saving it.

Four encode modes: `Compress` (whole file, re-encode), `TrimAndCompress` (`-ss`/`-t` + re-encode), `TrimOnly` and `Copy` (`-c copy`, no encoder detection). The user never picks a mode: it follows from the selection and the "without re-encoding" switch. Stream copies keep the source container. Re-encoded AVI and WebM become `.mp4`, and so does `.mov` when the encoder produces AV1, which FFmpeg cannot write to MOV (`OutputContainerPolicy`).

**Other people's hardware.** The project is public, and the maintainer's RTX 2060 only encodes HEVC and cannot decode AV1, so a bug on AV1-capable, older or missing GPUs will not show up locally. Every GPU step needs a way out, and these exist: basic options when a device rejects the preferred ones (`EncoderCapability.UsesBasicOptions`), software decoding when GPU decoding fails, `libsvtav1` when the GPU encoder fails mid-job, sequential size samples when a driver limits parallel sessions. Setting `CUDA_VISIBLE_DEVICES=-1` before starting the app simulates a computer without an NVIDIA card. Quality values of QSV, AMF and AV1 GPU encoders have not been measured.

**GPU decoding** (`HardwareDecodingPolicy`) is enabled for NVENC only; QSV and AMF still decode on the CPU because they have not been tested. AV1 sources are decoded on the GPU only when it also encodes AV1: unlike for other codecs, FFmpeg has no silent software fallback there and reads the whole file with an error per frame. Frames stay in video memory (`-hwaccel_output_format cuda`) unless the video is rotated or needs a pixel format conversion: FFmpeg silently drops the rotation of frames kept on the GPU.

**WinUI pitfall**: inside a `ControlTemplate`, never combine `OpacityTransition`/`TranslationTransition` with `VisualState.Setters` on the same element. After a garbage collection it crashes natively in coreclr. Use storyboards with a `VisualTransition`.

**Timeline**: `TimelineHitTest` in `Core` decides what a pointer grabs. The ruler always belongs to the playhead and the edge handles sit outside the selection, so the two never compete.

**Supported input formats** (`.mp4/.mkv/.mov/.avi/.webm`) are not defined in one place. Adding one means updating `VideoFileSupport`, `OutputContainerPolicy`, `ExplorerIntegrationService`, `Clipora.iss` (both `[Registry]` and `DeleteOwnedExplorerKeys`), the `DropHint` and `OpenErrorUnsupported` strings in both languages, and `$forbiddenExtensions` in `Test-PublishPayload.ps1`.

**Single instance**: the custom `Program.Main` (`DISABLE_XAML_GENERATED_MAIN`) redirects a second launch to the running window. A launch request therefore arrives by two routes, `App.OnLaunched` and `App.HandleRedirectedActivation`, which both end in the pending launch-request queue in `App`.

**Settings** (`JsonSettingsService`): unknown JSON members are rejected, so removing or renaming an `AppSettings` property makes existing `settings.json` files unreadable; they are moved to `settings.json.invalid.json` and the user gets defaults. New properties are written only when they differ from the default (`JsonIgnoreCondition.WhenWritingDefault`), so an older version can still read the file. `MainWindow` blocks on this service from the UI thread, so its awaits must keep `ConfigureAwait(false)`.

**Portable vs installed** is decided at startup by `AppDataPathResolver`: a `portable-data/.clipora-portable` marker next to the executable redirects settings, logs, and thumbnail cache into `portable-data/`; otherwise `%LOCALAPPDATA%\Clipora`. This split affects Explorer integration and the packaging gates, so keep new state paths going through `AppDataPaths`.

## Testing conventions

xunit, one test project per library. `Clipora.App` has none, so put logic worth testing in `Core` rather than in view models or code-behind. `Clipora.FFmpeg` and `Clipora.Media` expose internals via `InternalsVisibleTo` so process-construction helpers (`CreateStartInfo`) can be asserted directly. Process-execution tests do not invoke FFmpeg: they run `Clipora.FFmpeg.TestHost.exe`, a small stub copied into the test output by an MSBuild target that emits scripted progress/failure/hang behaviour. Tests deliberately use paths with spaces and Cyrillic characters — keep quoting/encoding behaviour intact.

## Release gates (do not "fix" by disabling)

`src/Clipora.Packaging/scripts/Test-ReleaseInputs.ps1` blocks real binary releases unless license inventory, signing policy, clean-Windows acceptance, and portable data isolation are confirmed in `release-policy.json`, and FFmpeg Corresponding Source in `ffmpeg/PROVENANCE.json`. All of them are currently confirmed; `src/Clipora.Packaging/README.md` still describes the earlier blocked state. If a gate starts blocking, that is intended. Never mark a gate complete, relax a check, or add a bypass flag without the evidence file the policy points at. `Get-VerifiedMediaTools.ps1` similarly refuses binaries whose SHA-256 does not match `ffmpeg/PROVENANCE.json`.

## Conventions

`.editorconfig` rules: LF endings, 4-space indent for C#/XAML, file-scoped namespaces, `System` usings first, brace on a new line. Nullable and implicit usings are enabled everywhere. Log messages, inline comments, PowerShell error text, and in-repo docs are written in Russian; identifiers, XML/summary-level API text, and exception messages thrown from library code are English — match whichever the surrounding file uses.
