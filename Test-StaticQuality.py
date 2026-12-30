#!/usr/bin/env python3
"""Cross-platform static QA for Audriva source. Does not replace Windows runtime tests."""
from __future__ import annotations

import re
import struct
import sys
from pathlib import Path
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent
SRC = ROOT / "src" / "Audriva"
MAIN = (SRC / "MainForm.cs").read_text(encoding="utf-8")
PROGRAM = (SRC / "Program.cs").read_text(encoding="utf-8")
VOLUME = (SRC / "AudioSessionVolumeController.cs").read_text(encoding="utf-8")
TOGGLE = (SRC / "PlanetToggle.cs").read_text(encoding="utf-8")
SLIDER_AUTOMATION = (SRC / "SliderAutomation.cs").read_text(encoding="utf-8")
INPUT_MEMORY = (SRC / "InputGainMemory.cs").read_text(encoding="utf-8")
PROJECT_TEXT = (SRC / "Audriva.csproj").read_text(encoding="utf-8")
README = (ROOT / "README.md").read_text(encoding="utf-8")
PS_TESTS = (ROOT / "Test-Quality.ps1").read_text(encoding="utf-8")

checks: list[tuple[str, bool, str]] = []

def check(name: str, passed: bool, detail: str = "") -> None:
    checks.append((name, bool(passed), detail))


def method_body(source: str, signature: str) -> str:
    start = source.find(signature)
    if start < 0:
        return ""
    brace = source.find("{", start)
    if brace < 0:
        return ""
    depth = 0
    for idx in range(brace, len(source)):
        ch = source[idx]
        if ch == "{":
            depth += 1
        elif ch == "}":
            depth -= 1
            if depth == 0:
                return source[brace + 1:idx]
    return ""


def strip_csharp_comments_and_strings(source: str) -> str:
    """Replace comments/string/char literals with spaces while preserving newlines."""
    out = list(source)
    i = 0
    n = len(source)
    state = "code"
    verbatim = False
    while i < n:
        ch = source[i]
        nxt = source[i + 1] if i + 1 < n else ""
        if state == "code":
            if ch == "/" and nxt == "/":
                out[i] = out[i + 1] = " "
                i += 2
                state = "line"
                continue
            if ch == "/" and nxt == "*":
                out[i] = out[i + 1] = " "
                i += 2
                state = "block"
                continue
            # Recognize ordinary, interpolated, and verbatim string prefixes.
            if ch == '"' or (ch in "$@" and nxt == '"') or (ch in "$@" and nxt in "$@" and i + 2 < n and source[i + 2] == '"'):
                prefix_len = 0
                if ch == '"':
                    prefix_len = 0
                elif nxt == '"':
                    prefix_len = 1
                else:
                    prefix_len = 2
                for k in range(prefix_len):
                    out[i + k] = " "
                q = i + prefix_len
                out[q] = " "
                verbatim = "@" in source[i:q]
                state = "string"
                i = q + 1
                continue
            if ch == "'":
                out[i] = " "
                state = "char"
                i += 1
                continue
            i += 1
            continue
        if state == "line":
            if ch == "\n":
                state = "code"
            else:
                out[i] = " "
            i += 1
            continue
        if state == "block":
            if ch == "*" and nxt == "/":
                out[i] = out[i + 1] = " "
                i += 2
                state = "code"
            else:
                if ch != "\n":
                    out[i] = " "
                i += 1
            continue
        if state == "string":
            if verbatim and ch == '"' and nxt == '"':
                out[i] = out[i + 1] = " "
                i += 2
                continue
            if ch == "\\" and not verbatim:
                out[i] = " "
                if i + 1 < n:
                    out[i + 1] = " "
                i += 2
                continue
            if ch == '"':
                out[i] = " "
                state = "code"
                verbatim = False
            elif ch != "\n":
                out[i] = " "
            i += 1
            continue
        if state == "char":
            if ch == "\\":
                out[i] = " "
                if i + 1 < n:
                    out[i + 1] = " "
                i += 2
                continue
            if ch == "'":
                out[i] = " "
                state = "code"
            elif ch != "\n":
                out[i] = " "
            i += 1
    return "".join(out)


# Project and manifest validation.
try:
    project_root = ET.parse(SRC / "Audriva.csproj").getroot()
    check("Project XML parses", True)
except ET.ParseError as exc:
    project_root = None
    check("Project XML parses", False, str(exc))
try:
    ET.parse(SRC / "app.manifest")
    check("Application manifest XML parses", True)
except ET.ParseError as exc:
    check("Application manifest XML parses", False, str(exc))

check("Windows Forms is enabled", "<UseWindowsForms>true</UseWindowsForms>" in PROJECT_TEXT)
check("Target framework is Windows .NET 10", "net10.0-windows10.0.19041.0" in PROJECT_TEXT)
check("x64 release optimization enabled", "<PlatformTarget>x64</PlatformTarget>" in PROJECT_TEXT and re.search(r"<Optimize\s+Condition=\"'\$\(Configuration\)' == 'Release'\">true</Optimize>", PROJECT_TEXT) is not None and re.search(r"<DebugType\s+Condition=\"'\$\(Configuration\)' == 'Release'\">none</DebugType>", PROJECT_TEXT) is not None)
check("Version metadata is 0.7.0", "<Version>0.7.0</Version>" in PROJECT_TEXT and "<AssemblyVersion>0.7.0.0</AssemblyVersion>" in PROJECT_TEXT)
check("PerMonitorV2 high-DPI mode configured", "<ApplicationHighDpiMode>PerMonitorV2</ApplicationHighDpiMode>" in PROJECT_TEXT and "Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)" in PROGRAM)
check("Single-file publish retained", "<PublishSingleFile>true</PublishSingleFile>" in PROJECT_TEXT)

# Icon structure and archive integrity.
ico = (SRC / "Audriva.ico").read_bytes()
if len(ico) >= 6:
    reserved, icon_type, image_count = struct.unpack_from("<HHH", ico, 0)
    entry_table_end = 6 + image_count * 16
    valid_entries = reserved == 0 and icon_type == 1 and image_count >= 1 and entry_table_end <= len(ico)
    if valid_entries:
        for i in range(image_count):
            width, height, colors, reserved_byte, planes, bit_count, size, offset = struct.unpack_from("<BBBBHHII", ico, 6 + i * 16)
            if size <= 0 or offset < entry_table_end or offset + size > len(ico):
                valid_entries = False
                break
    check("Embedded ICO directory and image ranges are valid", valid_entries)
else:
    check("Embedded ICO directory and image ranges are valid", False, "ICO too small")

# C# lexical delimiter balance (not a compiler).
for source_file in sorted(SRC.glob("*.cs")):
    code = strip_csharp_comments_and_strings(source_file.read_text(encoding="utf-8"))
    stack: list[tuple[str, int]] = []
    pairs = {")": "(", "]": "[", "}": "{"}
    okay = True
    for idx, char in enumerate(code):
        if char in "([{":
            stack.append((char, idx))
        elif char in ")]}" :
            if not stack or stack[-1][0] != pairs[char]:
                okay = False
                break
            stack.pop()
    okay = okay and not stack
    check(f"C# delimiters balanced: {source_file.name}", okay)

# UI layout and requested theme behaviour.
check("Original simple WinForms dimensions retained", "Size = new System.Drawing.Size(660, 500)" in MAIN and "MinimumSize = new System.Drawing.Size(560, 430)" in MAIN)
check("WinForms Size references are fully qualified", "new System.Drawing.Size(660, 500)" in MAIN and "new System.Drawing.Size(560, 430)" in MAIN and not re.search(r"\bnew\s+Size\s*\(", MAIN))
check("Studio WinForms layout and custom controls configured", "StudioDeviceListBox _deviceList = new();" in MAIN and "new SeamFreeGroupBox" in MAIN and "FlatVolumeSlider _phoneVolumeTrackBar = new();" in MAIN and "StatusIndicatorLabel _audioStatusLabel = new();" in MAIN and "OwnerDraw" not in MAIN)
check("Alien application icon compiled and used", "<ApplicationIcon>Audriva.ico</ApplicationIcon>" in PROJECT_TEXT and "Icon = (Icon)_applicationIcon.Clone()" in MAIN)
check("Sun/Saturn theme toggle retained", "PlanetToggle _themeButton" in MAIN and "ToggleTheme" in MAIN and "_themeButton.SetValue" in MAIN and "DrawPlanet" in TOGGLE and "Saturn" in TOGGLE)
check("Theme transition uses a 220 ms eased WinForms timer", "ThemeTransitionDurationMs = 220" in MAIN and "AdvanceThemeTransition" in MAIN and "System.Windows.Forms.Timer _themeTransitionTimer" in MAIN and "progress * progress * (3d - (2d * progress))" in MAIN)
check("Rapid theme toggles resume from the currently displayed palette", "_transitionStartPalette = _currentPalette;" in MAIN and "_themeTransitionTimer.Stop();" in MAIN)
check("Theme animation retains original 0.3.6 palette values", "Color.FromArgb(30, 30, 30)" in MAIN and "Color.FromArgb(38, 38, 38)" in MAIN and "Color.FromArgb(50, 50, 50)" in MAIN and "Color.FromArgb(64, 64, 64)" in MAIN)
check("MainForm stays free of raw double-buffer overrides", "ControlStyles.OptimizedDoubleBuffer" not in MAIN and "palette.Accent" not in MAIN and "_deviceList.BorderStyle = BorderStyle.FixedSingle" not in MAIN)
check("Theme animation resources are stopped and disposed on exit", "_themeTransitionTimer.Dispose();" in MAIN and "_themeTransitionClock.Stop();" in MAIN)
color_body = method_body(MAIN, "private void ApplyAudioStatusColor()")
check("Phone-connected label stays neutral, not green", bool(color_body) and not re.search(r"DarkGreen|Color\.Green|128\s*,\s*210\s*,\s*164", color_body) and "_currentPalette.Foreground" in color_body)
check("DWM title bar follows dark/light theme", "DwmSetWindowAttribute" in MAIN and "DwmwaUseImmersiveDarkMode" in MAIN)
check("Windows 11 caption and title text colors are explicit", "DwmwaCaptionColor = 35" in MAIN and "DwmwaTextColor = 36" in MAIN and "ToColorRef" in MAIN)
check("Light theme resets DWM caption/text colors", MAIN.count("DwmwaColorDefault") >= 3)

# DeviceWatcher lifecycle and race handling.
for token in ["watcher.Added += addedHandler", "watcher.Removed += removedHandler", "watcher.Updated += updatedHandler", "watcher.EnumerationCompleted += enumerationCompletedHandler"]:
    check(f"DeviceWatcher subscription present: {token.split('.')[1].split()[0]}", token in MAIN)
for token in ["watcher.Added -= addedHandler", "watcher.Removed -= removedHandler", "watcher.Updated -= updatedHandler", "watcher.EnumerationCompleted -= completedHandler"]:
    check(f"DeviceWatcher unsubscribe present: {token.split('.')[1].split()[0]}", token in MAIN)
check("Partial DeviceWatcher start failure invokes cleanup", "ReferenceEquals(_watcher, watcher)" in MAIN and "StopDeviceWatcher();" in MAIN)
check("DeviceWatcher metadata updates are fetched asynchronously", "RefreshUpdatedDeviceAsync" in MAIN and "DeviceInformation.CreateFromIdAsync" in MAIN)
check("Watcher generation is thread-safe", "Interlocked.Increment(ref _watcherGeneration)" in MAIN and "Volatile.Read(ref _watcherGeneration)" in MAIN)
check("Device discovery remains event-driven", "DeviceInformation.CreateWatcher" in MAIN and "Thread.Sleep" not in MAIN)
check("DeviceWatcher unexpected Aborted state is reported", "watcher.Stopped += stoppedHandler" in MAIN and "DeviceWatcherStatus.Aborted" in MAIN and "stopped unexpectedly" in MAIN)
check("DeviceWatcher status query failure is contained", "DeviceWatcherStatus watcherStatus;" in MAIN and "catch (Exception ex)" in method_body(MAIN, "TypedEventHandler<DeviceWatcher, object> stoppedHandler"))
check("DeviceWatcher Stopped handler is detached during cleanup", "watcher.Stopped -= stoppedHandler" in MAIN)
check("Tray ContextMenuStrip is owned and disposed during shutdown", "private readonly ContextMenuStrip _trayMenu = new();" in MAIN and "ContextMenuStrip = _trayMenu" in MAIN and "_trayMenu.Dispose();" in MAIN)

# Bluetooth connection protection and taskbar behaviour.
check("Bluetooth AudioPlaybackConnection receiver path retained", "AudioPlaybackConnection.TryCreateFromId" in MAIN and "connection.StartAsync()" in MAIN and "connection.OpenAsync()" in MAIN)
check("Open state confirmation and timeout retained", "Task.WhenAny" in MAIN and "AudioPlaybackConnectionState.Opened" in MAIN and "Timed out opening stream" in MAIN)
TIMED_OPERATION = (SRC / "TimedOperation.cs").read_text(encoding="utf-8")
check("OpenAsync wait is bounded by a hard timeout", "TimedOperation.RunAsync(" in MAIN and "connection.OpenAsync().AsTask(token)" in MAIN and "ConnectionOpenTimeout" in MAIN and "catch (TimeoutException)" in MAIN and "Task.WhenAny(operationTask, timeoutTask)" in TIMED_OPERATION and "OnlyOnFaulted" in TIMED_OPERATION)
check("Double-click hit-tests an actual device row", "MouseDoubleClick" in MAIN and "IndexFromPoint(e.Location)" in MAIN and "ListBox.NoMatches" in MAIN)
check("Already-open selected device does not reconnect", "Already connected" in MAIN and "activeState == AudioPlaybackConnectionState.Opened" in MAIN)
check("Different active device cannot be silently replaced", "Disconnect the active device before switching." in MAIN)
check("Unknown connection state is not mistaken for Closed", "Unknown is not equivalent to Closed." in MAIN and "return null;" in method_body(MAIN, "private static AudioPlaybackConnectionState? GetConnectionState"))
check("Auto-reconnect is bounded and cancellable", "attempt <= 5" in MAIN and "CancellationToken" in MAIN and "CancelAutoReconnect" in MAIN)
check("Normal minimize is not redirected to tray", not re.search(r"Resize\s*\+=.*HideToTray|WindowState\s*==\s*FormWindowState\.Minimized\s*\)\s*HideToTray", MAIN, re.S))
check("Tray restoration normalizes before showing", "private void RestoreFromTray" in MAIN and MAIN.find("WindowState = FormWindowState.Normal;", MAIN.find("private void RestoreFromTray")) < MAIN.find("Show();", MAIN.find("private void RestoreFromTray")))
check("Tray notification uses minimalist telemetry wording", 'BalloonTipText = "Hidden in the tray.";' in MAIN and "Right-click the icon to disconnect or exit" not in MAIN)
check("Second launch activates existing app instance", "Local\\Audriva" in PROGRAM and "FindWindow" in PROGRAM and "PostMessage" in PROGRAM and "ActivateExistingMessage" in MAIN)
check("Shutdown stops watcher and disconnects audio", "ReleaseOwnedResources();" in method_body(MAIN, "private void OnFormClosing") and "StopDeviceWatcher();" in method_body(MAIN, "private void ReleaseOwnedResources") and "DisconnectActiveConnection();" in method_body(MAIN, "private void ReleaseOwnedResources"))

# COM and audio safety.
manager_body = method_body(VOLUME, "private interface IAudioSessionManager2")
control_body = method_body(VOLUME, "private interface IAudioSessionControl2")
manager_order = ["GetAudioSessionControl(", "GetSimpleAudioVolume(", "GetSessionEnumerator(", "RegisterSessionNotification(", "UnregisterSessionNotification(", "RegisterDuckNotification(", "UnregisterDuckNotification("]
control_order = ["GetState(", "GetDisplayName(", "SetDisplayName(", "GetIconPath(", "SetIconPath(", "GetGroupingParam(", "SetGroupingParam(", "RegisterAudioSessionNotification(", "UnregisterAudioSessionNotification(", "GetSessionIdentifier(", "GetSessionInstanceIdentifier(", "GetProcessId(", "IsSystemSoundsSession(", "SetDuckingPreference("]
def ordered(body: str, members: list[str]) -> bool:
    positions = [body.find(member) for member in members]
    return all(p >= 0 for p in positions) and positions == sorted(positions) and len(set(positions)) == len(positions)
check("IAudioSessionManager2 is flat and native-vtable ordered", bool(manager_body) and ": IAudioSessionManager" not in manager_body and ordered(manager_body, manager_order))
check("IAudioSessionControl2 is flat and native-vtable ordered", bool(control_body) and ": IAudioSessionControl" not in control_body and ordered(control_body, control_order))
check("Only the phone's matched A2DP endpoints can be adjusted", "IsPhoneMusicSession(displayName, phoneName)" in VOLUME and "TryGetDisplayName" in VOLUME and "FindCaptureEndpointId" in VOLUME and "IAudioCaptureVolume" in VOLUME and "CaptureInputGainCeiling = 0.9f" in VOLUME and "SetMasterVolumeLevelScalar(CaptureInputGainCeiling" in VOLUME and "level / CaptureInputGainCeiling" in VOLUME and "level = CaptureLevelToGain(level)" in VOLUME and "level = GainToCaptureLevel(gain)" in VOLUME and "OpenSubKey(CaptureEndpointsKey, writable: false)" in VOLUME and "A2DP" in VOLUME and "Environment.ProcessId" not in VOLUME)
check("Mixed-process sessions are excluded", "AudclntSNoSingleProcess" in VOLUME)
check("Endpoint master volume is never used", "IAudioEndpointVolume" not in VOLUME and "EndpointVolume" not in VOLUME)
check("Core Audio session expiry is handled", "catch (InvalidComObjectException" in VOLUME and "session is null" in VOLUME)
check("COM manager object is released on failed cast", "ReleaseComObject(managerObject)" in VOLUME)
check("Session controls remain disabled without a safe session", "_activeConnection is not null && _audioSessionAvailable" in MAIN)
check("No audio capture, DSP or loopback pipeline added", not re.search(r"WasapiLoopback|AudioGraph|MediaCapture|ProcessLoopback|WaveInEvent", MAIN + VOLUME))

# Error handling, privacy, optimization, and packaging.
check("Audio timer exceptions are contained", "Core Audio / device-switch failure must not crash the UI timer" in MAIN)
check("No permanent app logging or direct file writes", not re.search(r"DiagnosticLog|StreamWriter|FileStream|File\.Write|File\.Append", MAIN + PROGRAM + VOLUME))
write_pattern = re.compile(r"Directory\.CreateDirectory|File\.Write|File\.Append|StreamWriter|FileStream|\.Save\(\s*[^)\s]")
source_files = {path.name: path.read_text(encoding="utf-8") for path in sorted(SRC.glob("*.cs"))}
unexpected_writes = [name for name, text in source_files.items() if name != "NotificationIdentity.cs" and write_pattern.search(text)]
notification_source = source_files.get("NotificationIdentity.cs", "")
check(
    "Only the notification icon cache is written to disk",
    not unexpected_writes
    and "NotificationIcon.png" in notification_source
    and "Environment.SpecialFolder.LocalApplicationData" in notification_source
    and len(write_pattern.findall(notification_source)) == 2
    and "bitmap.Save(path" in notification_source
    and "Directory.CreateDirectory" in notification_source,
    ("Unexpected file writes in: " + ", ".join(unexpected_writes)) if unexpected_writes else "",
)
check("No telemetry or network client", not re.search(r"HttpClient|ApplicationInsights|TelemetryClient|Sentry", MAIN + PROGRAM + VOLUME))
check("No external NuGet package dependencies", "<PackageReference" not in PROJECT_TEXT)
check("Adaptive audio-session polling retained", "AudioSessionUnavailableRefreshMs = 5000" in MAIN and "AudioSessionAvailableRefreshMs = 1500" in MAIN)
check("Release publish script targets x64 framework-dependent single file", "win-x64" in (ROOT / "Build-Release.ps1").read_text(encoding="utf-8") and "--self-contained false" in (ROOT / "Build-Release.ps1").read_text(encoding="utf-8"))
check("README documents the current volume limitation", "remain disabled" in README)
check("Input gain slider exposes UI Automation slider patterns", all(token in SLIDER_AUTOMATION for token in ["IRawElementProviderSimple", "IRangeValueProvider", "IValueProvider", "RangeValuePatternIdentifiers.Pattern", "ValuePatternIdentifiers.Pattern", "AutomationInteropProvider.ReturnRawElementProvider", "ElementNotEnabledException", "AutomationElementIdentifiers.ItemStatusProperty", "AutomationElementIdentifiers.HelpTextProperty", "CreateAccessibilityInstance"]))
check("Slider value and mute changes raise automation events", all(token in SLIDER_AUTOMATION for token in ["RaiseAutomationPropertyChangedEvent", "RangeValuePatternIdentifiers.ValueProperty", "ValuePatternIdentifiers.ValueProperty", "AccessibilityNotifyClients(AccessibleEvents.ValueChange"]) and "_phoneVolumeTrackBar.Muted = _phoneMuted" in MAIN)
check("Status labels and Mute button expose clear accessible names", all(token in MAIN for token in ['_statusLabel.AccessibleName = $"Connection status: {message}"', '_audioStatusLabel.AccessibleName = $"Audio status: {message}"', '_phoneVolumeTrackBar.AccessibleName = "Input gain"', '"Mute phone stream"', '"Unmute phone stream"', "_statusLabel.AccessibleDescription = message", "_audioStatusLabel.AccessibleDescription = message"]))
check("Slider accessibility uses the framework UIA reference without packages", "Microsoft.WindowsDesktop.App.WPF" in PROJECT_TEXT and "<PackageReference" not in PROJECT_TEXT)
check("Remember input gain is opt-in and stored per phone", all(token in MAIN for token in ["_rememberInputGain = _inputGainMemory.Enabled", "ToggleRememberInputGain", '"Remember input gain per phone"', "_activeDeviceGainRestored", "GetSavedPercent(_activeDeviceId)", "SavePercent(_activeDeviceId, level)", "snapshot = snapshot with { Volume = SliderToGain(savedPercent) }"]) and all(token in INPUT_MEMORY for token in ["RememberInputGain", "InputGainLevels", "SHA256.HashData", "ClearSavedLevels", "DeleteSubKeyTree"]))
check("Remember input gain defaults off and clears levels when disabled", all(token in INPUT_MEMORY for token in ["if (!enabled)", "if (percent < 0 || percent > 100 || !Enabled)", "GetSavedPercent"]) and "if (_rememberInputGain && !string.IsNullOrWhiteSpace(_activeDeviceId))" in MAIN)
check("PowerShell test script targets current version", "Version metadata is 0.7.0" in PS_TESTS and "0.7.0" in PS_TESTS and "0.3.4" not in PS_TESTS)
check("PowerShell QA includes minimalist tray notification check", "Tray notification uses minimalist telemetry wording" in PS_TESTS and "Hidden in the tray." in PS_TESTS)

# Every place that RELEASING.md, step 1, lists for a version bump. Test-Quality.ps1 has the same list.
version_match = re.search(r"<Version>([^<]+)</Version>", PROJECT_TEXT)
version = version_match.group(1) if version_match else "(no <Version> in Audriva.csproj)"
version_places = {
    "src/Audriva/Audriva.csproj": [f"<AssemblyVersion>{version}.0</AssemblyVersion>", f"<FileVersion>{version}.0</FileVersion>"],
    "Install-Audriva.ps1": [f"$appVersion = '{version}'"],
    "README.md": [f"badge/version-{version}-", f"**{version}** is the latest tagged release."],
    "SECURITY.md": [f"| `{version}` | Yes |", f"| `< {version}` | No |"],
    "docs/QA-CHECKLIST.md": [f"# Audriva {version} "],
    ".github/ISSUE_TEMPLATE/bug_report.yml": [f'placeholder: "{version}"'],
    ".github/ISSUE_TEMPLATE/hardware_report.yml": [f'placeholder: "{version}"'],
    ".github/ISSUE_TEMPLATE/test_report.yml": [f'placeholder: "{version}"'],
    "Test-Quality.ps1": [f"'Version metadata is {version}'"],
    "Test-StaticQuality.py": [f'"Version metadata is {version}"'],
}
version_misses = [
    f"{name} does not contain: {text}"
    for name, texts in version_places.items()
    for text in texts
    if text not in (ROOT / name).read_text(encoding="utf-8")
]
check("Version matches across project files and docs", not version_misses, "\n       ".join(version_misses))

# Summary.
failed = [item for item in checks if not item[1]]
for name, passed, detail in checks:
    print(("[PASS] " if passed else "[FAIL] ") + name)
    if detail:
        print("       " + detail)
print(f"\nStatic source QA: {len(checks) - len(failed)}/{len(checks)} passed")
if failed:
    sys.exit(1)
