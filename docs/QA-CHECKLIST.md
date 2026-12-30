# Audriva 0.7.0 — QA and release checklist

Audriva is a selected working name and has not undergone formal trademark clearance.

## A. Automated checks in the source tree

- [x] `python Test-StaticQuality.py` passes (93/93).
- [x] PowerShell static checks plus the unit tests pass with `Test-Quality.ps1` (89/89: 88 static checks and the unit test run, 20 tests).
- [x] C# delimiter scan passed for all `.cs` files.
- [x] Project and manifest XML parsed successfully.
- [x] ICO resource directory and image offsets validated.
- [x] Single-file x64 publish and SHA-256 generation verified in the CI build.
- [x] CI builds, tests, runs the static checks and uploads the release artifacts; the Release workflow publishes them on a `v*` tag.
- [ ] Run `Test-Quality.ps1` on both Windows PowerShell 5.1 and PowerShell 7.
- [x] `dotnet build Audriva.sln -c Release` passes with 0 warnings and 0 errors on the .NET 10 SDK.
- [x] `artifacts\win-x64\Audriva.exe` launches.

The static tests check source structure and safety invariants. They do not compile the C# code, call WinRT or Core Audio COM, render WinForms controls, or touch real Bluetooth hardware.

## B. Bluetooth connection stress tests

- [ ] 50 connect/disconnect cycles in a row without a crash or stale connection.
- [ ] Click Connect repeatedly; only one attempt stays active.
- [ ] Disconnect the phone while a connection attempt is in progress; no stuck UI or orphaned connection.
- [ ] Rapid Disconnect/Connect while the phone is streaming; `Opening audio stream…` ends within 12 seconds with `Timed out opening stream. Try reconnecting.` if Windows stalls, and the connection is released.
- [ ] Cancel automatic reconnect while it is waiting on the open deadline; the attempt stops and no further retries run.
- [ ] Refresh the device list while connecting; stale watcher callbacks are ignored.
- [ ] Turn the Bluetooth adapter off during playback; the status is clear and recovery is bounded.
- [ ] Turn Bluetooth back on; it recovers or offers a clear manual retry.
- [ ] Move the phone out of range; reconnect does not loop forever.
- [ ] Bring the phone back in range; reconnect attempts are bounded and can be cancelled.
- [ ] Remove and re-pair the phone in Windows; stale device IDs are not reused.
- [ ] Pair a second phone; the active connection is not silently replaced.
- [ ] At least 10 successful connect/disconnect cycles after each release candidate.

## C. Audio quality and routing tests

- [ ] Play phone and laptop media at the same time; both stay audible.
- [ ] Pause and resume phone media; Bluetooth audio resumes without restarting Audriva.
- [ ] Switch the Windows default output during playback; check the behaviour, and reconnect if Windows replaces the endpoint.
- [ ] Disconnect the active output device (headphones or earbuds) during playback; no crash or stuck state.
- [ ] Reconnect that output device, set it as default; audio resumes.
- [ ] Change Windows master volume; normal endpoint volume still works.
- [ ] Change default playback devices repeatedly; no stale COM session references.
- [ ] Play phone audio for 30 minutes, then for several hours; no gradual degradation.
- [ ] Trigger phone notification sounds; no crash.
- [ ] Measure latency, dropouts, clipping or distortion, sample-rate changes and unexpected interruptions.
- [ ] Confirm Audriva never changes shared endpoint master volume.
- [ ] Confirm the Input gain slider and Mute stay disabled when no A2DP capture endpoint or audio session matching the phone name exists.
- [ ] While connected, open Windows Sound settings: the hidden A2DP SNK input level starts at 90% while Audriva shows 100%, and dragging **Input gain** to 50% sets the Windows level to 45%. The Windows master volume and other apps do not change.
- [ ] The phone stream's Windows Volume mixer session stays at 100% while Input gain controls the capture level.
- [ ] At 100% Input gain (90% raw capture level), phone audio plays without static, distortion or clipping.
- [ ] Change the phone's volume in the Windows Volume Mixer; Audriva's slider follows it on the next poll.
- [ ] Mute and unmute while phone audio is playing; only the phone stream is silenced and resumed.

## D. Debugging and fault-injection tests

- [ ] Stop or disable the Windows Bluetooth service; Audriva shows a useful error and does not crash.
- [ ] Disconnect or disable the default audio endpoint; endpoint loss is handled gracefully.
- [ ] COM calls that return failure HRESULTs keep enough error detail without taking down the UI.
- [ ] Simulate device-enumeration delays or timeouts; the UI stays responsive.
- [ ] Let an audio session expire while it is being inspected; stale COM objects are skipped.
- [ ] Corrupt or remove user settings; defaults are restored without a crash.
- [ ] Remove the selected phone from paired devices; the app explains how to re-pair.
- [ ] Exit while a connection attempt is pending; connection and watcher resources are released.
- [ ] Shut down or restart Windows while connected; the next launch starts in a clean state.
- [ ] Review every `async void` event handler and background task for unobserved exceptions.
- [ ] Review catch blocks for swallowed errors; user-facing messages stay useful and no persistent logs are written.

## E. Memory and resource leak tests

- [ ] Measure process RAM before, during and after 100 connection cycles.
- [ ] RAM returns close to its baseline after disconnect and idle.
- [ ] Idle CPU shows no unnecessary background work.
- [ ] Thread count does not grow after repeated reconnects.
- [ ] Handle count does not grow steadily.
- [ ] COM objects are released after session refresh, disconnect and exit.
- [ ] Watcher event subscriptions are detached when refreshing devices or exiting.
- [ ] Repeated DeviceWatcher restarts do not accumulate duplicate callbacks.
- [ ] Timers stop when disconnected and are disposed on exit.
- [ ] Old Bluetooth connections and async operations do not remain alive after exit.

## F. Windows integration, DPI and theme tests

- [ ] Windows 11 startup and shutdown.
- [ ] Laptop sleep, hibernation and resume.
- [ ] Lock/unlock and fast user switching.
- [ ] One monitor, and multiple monitors with different scaling values.
- [ ] 100%, 125%, 150% and 200% scaling; no clipped or overlapping controls.
- [ ] Moving the window between monitors with different DPI rescales it correctly.
- [ ] Minimize and restore from the taskbar; the window comes back normally.
- [ ] Close to tray; the tray menu and tray double-click restore the window.
- [ ] While connected, close to tray; audio-session polling stops and the status dot stops pulsing. Show the window again; polling resumes, and the pulse returns if Audriva is still connecting or retrying.
- [ ] Drag the **Input gain** slider while connected; the 1.5-second poll does not pull the thumb back under the pointer.
- [ ] Launch a second instance; the existing window activates instead of starting another receiver.
- [ ] Change theme while running; controls update consistently.
- [ ] Press `Ctrl+T`; the theme toggles the same as clicking the theme button, and the choice is saved.
- [ ] Right-click the tray icon in light and dark mode; the menu, hover highlight, separators and check marks match the theme.
- [ ] Tray **Check for updates** opens the GitHub Releases page in the default browser; if no browser can start, a tray balloon reports the failure.
- [ ] With **Start with Windows** on and **Auto-connect on launch** off, sign in again; Audriva starts hidden in the tray (`--tray`) with no window, and double-clicking the tray icon shows it.
- [ ] Turn **Start with Windows** off; `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Audriva` is removed.
- [ ] In dark mode on Windows 11, the title bar is dark with light text even if Windows itself uses the light theme.
- [ ] In light mode, the title bar is light even if Windows uses the dark theme.
- [ ] The taskbar, title bar and tray icon still use the alien-with-headphones icon.
- [ ] Resize to the minimum size; no controls are clipped.

## G. UI and interaction regression tests

- [ ] Single-click a phone: selects only.
- [ ] Double-click a real device row: connects only.
- [ ] Double-click the connected phone: no reconnect.
- [ ] Double-click empty space in the device list: nothing happens.
- [ ] Double-click another phone while connected: no silent replacement.
- [ ] Click Disconnect repeatedly: no exception.
- [ ] Refresh repeatedly: no duplicate or stale device entries.
- [ ] Connect/Disconnect buttons enable and disable correctly for each state.
- [ ] Tab order, keyboard navigation, Enter/Space activation and slider arrow keys work.
- [ ] Empty list instructions and discovery error messages show.
- [ ] The connected label keeps the normal foreground colour (not green).
- [ ] Only the connection state, not volume-session discovery, controls the status readout (`Standby`, `Connecting`, `Live`, `Disconnected`).

## H. Configuration, install and security tests

- [ ] Theme preference survives a restart.
- [ ] Missing or corrupt settings fall back to defaults.
- [ ] Upgrade keeps settings.
- [ ] Clean install and clean uninstall both work; `Audriva-<version>.zip` extracts to the four release files and installs from the extracted folder.
- [ ] Start Menu and desktop shortcuts point at the right executable.
- [ ] App icon shows correctly in Explorer, Start, taskbar and the notification area.
- [ ] Run from a folder path containing spaces.
- [ ] Run under a standard user account without administrator rights.
- [ ] Check Defender/SmartScreen behaviour with the unsigned release assets, and that the README hash check matches the release.
- [ ] Confirm the app creates no telemetry, analytics, network traffic, audio files or persistent diagnostic logs, and writes only the documented registry keys and `%LOCALAPPDATA%\Audriva\NotificationIcon.png`.

## I. Performance measurements

Record real measurements; do not infer them from the source. Suggested targets for the test laptop:

| Measurement | Suggested target |
|---|---|
| Visible idle CPU (5 min) | Average below 1% after discovery settles |
| Tray idle CPU (5 min) | Average below 0.5% |
| Idle private working set | Target below 100 MB; record actual |
| Idle GPU activity | No continuous Audriva-driven activity |
| Idle disk writes | None after launch, apart from OS-managed activity |
| Long playback | No sustained RAM or handle growth over a 30 min and multi-hour run |
| UI responsiveness | No noticeable blocking during device refresh or audio-session inspection |
| Startup | Measure cold and warm start; compare with the previous release |
| Shutdown | No hanging process or background tasks after exit |

## J. Release gate

Do not call a release production-ready until the Windows build, PowerShell tests, WinForms/DWM rendering, Bluetooth hardware tests, stress and fault tests and performance measurements above have been done on the target laptop. Phone volume stays conditional on Windows exposing a matching A2DP capture endpoint or audio session for the connected phone; there is no shared output endpoint-volume fallback.

### Additional watcher and resource checks

- [ ] Force a DeviceWatcher abort (for example, restart the Windows Bluetooth service) and confirm Audriva reports that discovery stopped unexpectedly instead of leaving the list frozen.
- [ ] Refresh devices repeatedly and confirm the old watcher does not update the list after it is replaced.
- [ ] Exit after opening the tray menu; the process exits cleanly with no lingering tray icon.

### Tray notification wording

- [ ] The close-to-tray balloon title is "Audriva" and the body is "Hidden in the tray."
- [ ] No promotional wording or instructions appear in the notification.

### Theme transition regression checks

- [ ] The app opens with the saved light/dark preference immediately (no startup animation).
- [ ] Toggle light to dark and back; the native light-mode control layout and button appearances do not change.
- [ ] The transition takes about 220 ms and animates the client colours and Windows 11 caption/text colours where supported.
- [ ] Click the theme button several times quickly; the transition reverses from the current frame without snapping.
- [ ] Close Audriva during a transition; shutdown finishes without a timer callback or disposal exception.
- [ ] Bluetooth discovery, connection, reconnection and tray behaviour are unchanged.

### Accessibility and reduced motion

- [ ] With a Windows High Contrast theme on, Audriva uses system colours, the sky and celestial events are hidden, and the tray menu uses the system style.
- [ ] Turn High Contrast off while Audriva is open; the saved light/dark theme comes back and the current theme is kept.
- [ ] Turn off Settings > Accessibility > Visual effects > Animation effects; the theme toggle is instant, the status dot stops pulsing, and no celestial events appear.
- [ ] With animations on, theme toggle, crossfade and tray notifications behave as before.
- [x] UI Automation client confirms Input gain is a Slider named `Input gain` (RangeValue 0-100, step 1, page 10; Value pattern as `N%` / `N% (muted)`), reports disabled/read-only and muted `ItemStatus`, updates when changed through `RangeValue.SetValue`, and status/Mute controls expose clear names.
- [ ] Manual Narrator or NVDA listening pass confirms the spoken announcements on 0.7.0 (the UI Automation tree and patterns it reads were verified with a UIA client).
- [ ] With **Remember input gain per phone** off, every new connection starts at 100%. With it on, a changed level is saved per phone, restored after reconnecting and relaunching, and turning the option off clears the saved levels.

## K. Access, release and launch readiness

- [ ] `main` branch protection requires a pull request and one approving review for non-admin collaborators, with CI and both CodeQL checks required; force pushes and deletions remain disabled.
- [ ] Only the owner account has Admin; Write access is limited to trusted active contributors and unused invites are removed.
- [ ] Release signing status is recorded. If signed, `Get-AuthenticodeSignature .\Audriva.exe` reports `Valid`; if not, the README and launch notes say the exe is unsigned.
- [ ] The social preview in GitHub Settings matches the current README visual (1280×640, under 1 MB).
- [ ] The landing page at <https://6seven-420.github.io/Audriva/> is live, matches the current release, install steps and testers links, and loads with no console errors or horizontal overflow from 320 px to 1920 px. Desktop shows the live WebGL2 stage after first paint; screens under 1024 px, browsers without WebGL and `prefers-reduced-motion` get the poster and 2D scope. The Signal lab controls, FAQ, copy buttons, mobile menu and footer motion pause work, and the page makes no third-party requests.
- [ ] The release was tested on a clean Windows VM or PC and the result is written down ([TESTING.md](TESTING.md) Track A; volunteer reports in [#23](https://github.com/6sEvEn-420/Audriva/issues/23)).
- [ ] A metrics snapshot from `.\scripts\Get-RepoMetrics.ps1` is recorded in [METRICS.md](METRICS.md). No telemetry or analytics were added to the app.
- [ ] The working name **Audriva** has a recorded trademark/handle check before wide promotion. Similar marks exist in audio/software categories; get legal advice before commercial use.
- [ ] No launch post goes out until the demo clip, quickstart steps, limits and hardware-report links are ready ([LAUNCH.md](LAUNCH.md)).
