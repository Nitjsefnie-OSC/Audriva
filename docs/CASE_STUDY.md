# Case study: building Audriva

This is a short portfolio-ready write-up of the project. It sticks to facts that can be checked in the repository. Update the numbers when a new release ships.

## At a glance

- **What it is:** a Bluetooth audio relay for Windows 10/11 x64 that receives phone audio over A2DP and mixes it with PC sound.
- **Stack:** .NET 10, WinForms, WinRT `AudioPlaybackConnection`, Core Audio COM interop, Win32, PowerShell, GitHub Actions.
- **Constraints:** zero NuGet packages, no telemetry or network access, no diagnostic logs, no admin rights, no virtual audio driver, no background service.
- **Latest release:** v0.7.0 with an exe, SHA-256 file, one-download zip and install/uninstall scripts. Adds a screen-reader-accessible slider (UI Automation RangeValue/Value patterns), clearer status/Mute names and an opt-in per-phone Input gain memory.
- **Repo:** https://github.com/6sEvEn-420/Audriva
- **License:** MIT.

## Problem

Phones hold more of our audio than the PC does: calls, voice notes, videos, music from apps that never came to Windows. Sending that audio to PC speakers is possible, but the common answer is a virtual audio cable: a kernel driver, usually admin rights, and often a background service. Many Bluetooth adapters also cannot act as an audio sink at all.

I wanted the opposite of "send PC audio to the phone": receive phone audio on the PC, mix it with whatever is already playing, and stay out of the way.

## Constraints and non-goals

| Constraint | Why |
| --- | --- |
| No virtual audio driver or admin rights | Keep install simple and reversible for a normal user account |
| No telemetry, network calls or logs | Audio behavior stays local and predictable |
| No NuGet packages | Small surface area; every dependency is visible and maintained here |
| Never touch output endpoint master volume or other apps | The app only controls the phone stream it can identify |
| Single small WinForms app | Fast start, familiar Windows controls, small tray footprint |

Non-goals: macOS/Linux, ARM64, multiple simultaneous phones, general purpose audio routing, and an auto-updater.

## Architecture

```mermaid
flowchart LR
    Phone[Phone: Bluetooth A2DP source] -->|A2DP| Stack[Windows Bluetooth stack]
    Stack --> APC[AudioPlaybackConnection]
    APC --> Mix[Windows audio engine]
    PC[PC apps and games] --> Mix
    Mix --> Out[Default speakers or headphones]
    Registry[Capture endpoint registry, read-only] --> Capture[AudioSessionVolumeController]
    Capture -->|phone A2DP SNK input level| Mix
```

The core is small:

- `MainForm.cs` owns discovery, connection lifecycle, tray state and window rendering.
- `AudioSessionVolumeController.cs` declares flat COM interfaces for `IAudioSessionManager2`, `IAudioSessionControl2`, `ISimpleAudioVolume` and the capture endpoint's `IAudioCaptureVolume`.
- `TimedOperation.cs` wraps asynchronous calls with a hard deadline, cancellation and late-fault observation.
- `ConstellationHeaderRenderer.cs`, `PlanetToggle.cs`, `CelestialEventController.cs` and `TrayMenuRenderer.cs` hold the visual identity.

More detail lives in [ARCHITECTURE.md](ARCHITECTURE.md).

## Hard problems

### 1. Finding the phone's volume control

`AudioPlaybackConnection` has no per-connection volume property. Windows plays incoming Bluetooth audio itself, so the phone's render session is owned by a system process, not Audriva.

While testing, I found that Windows creates a hidden capture endpoint for the phone's A2DP sink input, named like `Microphone (Nothing Phone (4a) Pro A2DP SNK)`, plus a render session named after it. The app reads the endpoint name from the audio capture registry key (read-only), matches the connected phone name strictly inside parentheses followed by whitespace and `A2DP`, and adjusts that capture endpoint's input level through its COM volume interface.

Slider 100% maps to 90% of the Windows capture level. That ceiling leaves headroom that reduced distortion, clipping and static on the test machine. If the capture endpoint is missing, the controller falls back to the matched phone render session; if neither matches, the slider and Mute stay disabled. The output endpoint master volume and other apps are never touched.

### 2. "Opening audio stream…" could hang forever

An early version allowed `AudioPlaybackConnection.OpenAsync()` to run without a deadline. A stalled Windows call could leave the UI stuck with Disconnect disabled.

I added `TimedOperation.RunAsync`: a linked cancellation token, a hard 12-second deadline, best-effort cancellation of the underlying operation and observation of late faults. On timeout `MainForm` releases the connection and shows `Timed out opening stream. Try reconnecting.` Four unit tests cover timeout, caller cancellation, pre-cancelled calls, exception pass-through and null/empty results.

### 3. High-DPI and accessible theme transitions

The dark theme draws a procedural sky behind the header and a 220 ms Sun/Saturn crossfade. The transition renders old and new snapshots at real pixel size so it stays sharp at 125–200% scaling, reverses smoothly on rapid clicks, switches instantly when Windows animation effects are off, and falls back to system colors in High Contrast themes.

### 4. Releasing without hiding the seams

The repository ships with:

- 93 Python static checks and 89 PowerShell checks (including 20 unit tests: 5 Eclipse IPC tests, 4 phone session matcher tests, 2 input gain ceiling tests, 3 input gain memory tests, 6 `TimedOperation` tests).
- GitHub Actions for build, test, static QA and release tagging, plus CodeQL and Dependabot.
- A release workflow that checks the tag against `Audriva.csproj` and `Install-Audriva.ps1`, builds a single-file x64 exe, and attaches a SHA-256 file with install and uninstall scripts.
- An installer that runs under the user's account, registers Start Menu and Installed apps entries, and cleans up after itself.
- A winget manifest submitted to `microsoft/winget-pkgs` (PR pending review when this was written).

## Verification

Verified on Windows 11 build 26300, a MediaTek MT7921 Bluetooth adapter and a Nothing Phone (4a) Pro. Tests cover the Eclipse IPC bridge, the phone session matcher, `TimedOperation` and static safety invariants.

Known limits are documented instead of hidden: only one hardware setup has been tested; Windows 10, USB adapters and other phones are open compatibility checks; the exe is unsigned and SmartScreen warns on first run; ARM64 is not supported.

## What this project demonstrates

- Shipping a native Windows desktop tool with WinRT and hand-declared Core Audio COM interfaces.
- Debugging a real hardware/audio routing problem (the hidden A2DP SNK capture endpoint) and designing a safe fallback.
- Building automated checks that guard privacy and volume-safety invariants, not just compilation.
- Release engineering: installer, uninstaller, hashes, CI, CodeQL, versioning and winget manifest.
- Welcoming outside contributors with scoped issues, a contributor page and review notes.

## Next steps

See [ROADMAP.md](../ROADMAP.md) and [LAUNCH.md](LAUNCH.md): more hardware reports, winget review, code signing, a demo clip, and outside contributions on the accessibility and test issues.
