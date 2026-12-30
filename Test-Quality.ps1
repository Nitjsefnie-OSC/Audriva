param([switch]$Build)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$projectPath = Join-Path $root 'src\Audriva\Audriva.csproj'
$manifestPath = Join-Path $root 'src\Audriva\app.manifest'
$sourceDir = Join-Path $root 'src\Audriva'
$mainPath = Join-Path $sourceDir 'MainForm.cs'
$programPath = Join-Path $sourceDir 'Program.cs'
$volumePath = Join-Path $sourceDir 'AudioSessionVolumeController.cs'
$togglePath = Join-Path $sourceDir 'PlanetToggle.cs'
$sliderAutomationPath = Join-Path $sourceDir 'SliderAutomation.cs'
$inputMemoryPath = Join-Path $sourceDir 'InputGainMemory.cs'
$main = Get-Content $mainPath -Raw
$program = Get-Content $programPath -Raw
$volume = Get-Content $volumePath -Raw
$toggle = Get-Content $togglePath -Raw
$sliderAutomation = Get-Content $sliderAutomationPath -Raw
$inputMemory = Get-Content $inputMemoryPath -Raw
$project = [xml](Get-Content $projectPath -Raw)
$manifest = [xml](Get-Content $manifestPath -Raw)
$readme = Get-Content (Join-Path $root 'README.md') -Raw
$checks = [System.Collections.Generic.List[object]]::new()

function Add-Check([string]$Name, [bool]$Passed, [string]$Details = '') {
    $script:checks.Add([pscustomobject]@{ Name = $Name; Passed = $Passed; Details = $Details })
}
function Contains([string]$Text, [string]$Pattern) {
    return $Text.Contains($Pattern)
}

Add-Check 'Project XML parses' ($null -ne $project)
Add-Check 'Application manifest XML parses' ($null -ne $manifest)
Add-Check 'Windows Forms is enabled' ($project.Project.PropertyGroup.UseWindowsForms -eq 'true')
Add-Check 'Windows 10 2004+ API target' ($project.Project.PropertyGroup.TargetFramework -eq 'net10.0-windows10.0.19041.0')
Add-Check 'x64 target' ($project.Project.PropertyGroup.PlatformTarget -eq 'x64')
Add-Check 'Per-monitor V2 high-DPI mode is configured' (($project.Project.PropertyGroup.ApplicationHighDpiMode -eq 'PerMonitorV2') -and (Contains $program 'Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)'))
$optimizeNode = $project.SelectSingleNode('//PropertyGroup/Optimize')
$optimizeCondition = if ($optimizeNode -is [System.Xml.XmlElement]) { $optimizeNode.GetAttribute('Condition') } else { '' }
Add-Check 'Release optimization enabled' (($optimizeNode.InnerText -eq 'true') -and ($optimizeCondition -like "*'Release'*"))
Add-Check 'Assembly is named Audriva' ($project.Project.PropertyGroup.AssemblyName -eq 'Audriva')
Add-Check 'Version metadata is 0.7.0' ($project.Project.PropertyGroup.Version -eq '0.7.0')
Add-Check 'Custom multi-resolution application icon exists' ((Test-Path (Join-Path $sourceDir 'Audriva.ico')) -and ($project.Project.PropertyGroup.ApplicationIcon -eq 'Audriva.ico'))
Add-Check 'Studio WinForms layout and custom controls configured' ((Contains $main 'SeamFreeGroupBox') -and (Contains $main 'StudioDeviceListBox') -and (Contains $main 'FlatVolumeSlider') -and (Contains $main 'StatusIndicatorLabel') -and (Contains $main 'StudioFonts') -and (Contains $main 'Size = new System.Drawing.Size(660, 500)') -and (Contains $main 'MinimumSize = new System.Drawing.Size(560, 430)'))
Add-Check 'WinForms Size references are fully qualified to avoid Windows.Foundation ambiguity' ((Contains $main 'new System.Drawing.Size(660, 500)') -and (Contains $main 'new System.Drawing.Size(560, 430)') -and (-not ($main -match '\bnew\s+Size\s*\(')))
Add-Check 'Custom owner-draw and double-buffer styles remain isolated in StudioControls.cs' ((-not ($main -match 'CardPanel|OwnerDraw|DrawMode\.OwnerDraw')) -and (Test-Path (Join-Path $sourceDir 'StudioControls.cs')))
Add-Check 'Native title bar follows light/dark theme through DWM' ((Contains $main 'DwmSetWindowAttribute') -and (Contains $main 'ApplyTitleBarTheme') -and (Contains $main 'OnHandleCreated'))
Add-Check 'Windows 11 title-bar caption and text colors explicitly follow the app theme' ((Contains $main 'DwmwaCaptionColor = 35') -and (Contains $main 'DwmwaTextColor = 36') -and (Contains $main 'DwmwaColorDefault') -and (Contains $main 'ToColorRef'))
Add-Check 'Sun / Saturn theme toggle exists' ((Contains $main 'PlanetToggle _themeButton') -and (Contains $main 'ToggleTheme') -and (Contains $main '_themeButton.SetValue') -and (Contains $toggle 'DrawPlanet') -and (Contains $toggle 'Saturn'))
Add-Check 'Theme transition uses a 220 ms eased WinForms timer' ((Contains $main 'ThemeTransitionDurationMs = 220') -and (Contains $main 'AdvanceThemeTransition') -and (Contains $main 'progress * progress * (3d - (2d * progress))'))
Add-Check 'Rapid theme toggles resume from the current palette' ((Contains $main '_transitionStartPalette = _currentPalette;') -and (Contains $main '_themeTransitionTimer.Stop();'))
Add-Check 'Original 0.3.6 theme palette values are retained' ((Contains $main 'Color.FromArgb(30, 30, 30)') -and (Contains $main 'Color.FromArgb(38, 38, 38)') -and (Contains $main 'Color.FromArgb(50, 50, 50)') -and (Contains $main 'Color.FromArgb(64, 64, 64)'))
Add-Check 'No 0.3.9 UI redesign styles were introduced' ((-not (Contains $main 'ControlStyles.OptimizedDoubleBuffer')) -and (-not (Contains $main 'palette.Accent')) -and (-not (Contains $main '_deviceList.BorderStyle = BorderStyle.FixedSingle')))
Add-Check 'Theme transition timer is stopped and disposed on exit' ((Contains $main '_themeTransitionTimer.Dispose();') -and (Contains $main '_themeTransitionClock.Stop();'))
Add-Check 'Theme preference is stored locally' ((Contains $main 'Registry.CurrentUser.CreateSubKey') -and (Contains $main 'DarkMode'))
Add-Check 'Alien icon is loaded by form and tray icon' ((Contains $main 'Icon.ExtractAssociatedIcon') -and (Contains $main 'Icon = (Icon)_applicationIcon.Clone()'))
Add-Check 'Bluetooth receiver API present' (Contains $main 'AudioPlaybackConnection.TryCreateFromId')
Add-Check 'DeviceWatcher event-driven discovery present' (Contains $main 'DeviceInformation.CreateWatcher')
Add-Check 'DeviceWatcher handles Added, Removed, Updated, and EnumerationCompleted' ((Contains $main 'watcher.Added += addedHandler') -and (Contains $main 'watcher.Removed += removedHandler') -and (Contains $main 'watcher.Updated += updatedHandler') -and (Contains $main 'watcher.EnumerationCompleted += enumerationCompletedHandler'))
Add-Check 'DeviceWatcher subscriptions are detached during stop' ((Contains $main 'watcher.Added -= addedHandler') -and (Contains $main 'watcher.Removed -= removedHandler') -and (Contains $main 'watcher.Updated -= updatedHandler') -and (Contains $main 'watcher.EnumerationCompleted -= completedHandler'))
Add-Check 'Partially-started DeviceWatcher is cleaned up on startup failure' ((Contains $main 'if (watcher is not null && ReferenceEquals(_watcher, watcher)') -and (Contains $main 'StopDeviceWatcher();'))
Add-Check 'Unexpected DeviceWatcher Aborted state is reported' ((Contains $main 'watcher.Stopped += stoppedHandler') -and (Contains $main 'DeviceWatcherStatus.Aborted') -and (Contains $main 'stopped unexpectedly'))
Add-Check 'DeviceWatcher status query failure is contained' ((Contains $main 'DeviceWatcherStatus watcherStatus;') -and (Contains $main 'catch (Exception ex)'))
Add-Check 'DeviceWatcher Stopped handler is detached during cleanup' (Contains $main 'watcher.Stopped -= stoppedHandler')
Add-Check 'Tray ContextMenuStrip is disposed during shutdown' ((Contains $main 'private readonly ContextMenuStrip _trayMenu = new();') -and (Contains $main '_trayMenu.Dispose();'))
Add-Check 'DeviceWatcher generation changes are thread-safe' ((Contains $main 'Interlocked.Increment(ref _watcherGeneration)') -and (Contains $main 'Volatile.Read(ref _watcherGeneration)'))
Add-Check 'DeviceWatcher Updated events refresh current metadata asynchronously' ((Contains $main 'RefreshUpdatedDeviceAsync') -and (Contains $main 'DeviceInformation.CreateFromIdAsync'))
Add-Check 'Bluetooth start and open sequence present' ((Contains $main 'connection.StartAsync()') -and (Contains $main 'connection.OpenAsync()'))
Add-Check 'Connection waits for Opened state' ((Contains $main 'Task.WhenAny') -and (Contains $main 'AudioPlaybackConnectionState.Opened'))
Add-Check 'Stuck half-open connection is released after timeout' (Contains $main 'Timed out opening stream')
$timedOperationPath = Join-Path $sourceDir 'TimedOperation.cs'
$timedOperation = if (Test-Path $timedOperationPath) { Get-Content $timedOperationPath -Raw } else { '' }
Add-Check 'OpenAsync wait is bounded by a hard timeout' ((Contains $main 'TimedOperation.RunAsync(') -and (Contains $main 'connection.OpenAsync().AsTask(token)') -and (Contains $main 'ConnectionOpenTimeout') -and (Contains $main 'catch (TimeoutException)') -and (Contains $timedOperation 'Task.WhenAny(operationTask, timeoutTask)') -and (Contains $timedOperation 'OnlyOnFaulted'))
Add-Check 'Connection state events are detached during teardown' (Contains $main 'StateChanged -= OnConnectionStateChanged')
Add-Check 'Automatic reconnection is bounded and cancellable' ((Contains $main 'attempt <= 5') -and (Contains $main 'CancelAutoReconnect') -and (Contains $main 'CancellationToken'))
Add-Check 'Phone volume uses session-level Core Audio control' ((Contains $volume 'ISimpleAudioVolume') -and (Contains $volume 'SetMasterVolume') -and (Contains $volume 'SetMute'))
$manager2Match = [regex]::Match($volume, 'private interface IAudioSessionManager2\s*\{(?<body>[\s\S]*?)\n\s*\}')
$manager2Body = $manager2Match.Groups['body'].Value
$control2Match = [regex]::Match($volume, 'private interface IAudioSessionControl2\s*\{(?<body>[\s\S]*?)\n\s*\}')
$control2Body = $control2Match.Groups['body'].Value
function Has-OrderedMembers {
    param(
        [string]$Body,
        [string[]]$Members
    )

    $previous = -1
    foreach ($member in $Members) {
        $position = $Body.IndexOf($member, [System.StringComparison]::Ordinal)
        if ($position -lt 0 -or $position -le $previous) { return $false }
        $previous = $position
    }
    return $true
}
Add-Check 'IAudioSessionManager2 uses an explicit flat COM vtable' ($manager2Match.Success -and ($manager2Body -notmatch '^\s*:\s*IAudioSessionManager'))
$manager2OrderPassed = Has-OrderedMembers -Body $manager2Body -Members @('GetAudioSessionControl(', 'GetSimpleAudioVolume(', 'GetSessionEnumerator(', 'RegisterSessionNotification(', 'UnregisterSessionNotification(', 'RegisterDuckNotification(', 'UnregisterDuckNotification(')
Add-Check 'IAudioSessionManager2 base and v2 methods are in native vtable order' $manager2OrderPassed
Add-Check 'IAudioSessionControl2 uses an explicit flat COM vtable' ($control2Match.Success -and ($control2Body -notmatch '^\s*:\s*IAudioSessionControl'))
$control2OrderPassed = Has-OrderedMembers -Body $control2Body -Members @('GetState(', 'GetDisplayName(', 'SetDisplayName(', 'GetIconPath(', 'SetIconPath(', 'GetGroupingParam(', 'SetGroupingParam(', 'RegisterAudioSessionNotification(', 'UnregisterAudioSessionNotification(', 'GetSessionIdentifier(', 'GetSessionInstanceIdentifier(', 'GetProcessId(', 'IsSystemSoundsSession(', 'SetDuckingPreference(')
Add-Check 'IAudioSessionControl2 base and v2 methods are in native vtable order' $control2OrderPassed
Add-Check 'Core Audio failures retain exception type and HRESULT for inspection' ((Contains $volume 'FormatError(Exception exception)') -and (Contains $volume 'exception.HResult:X8'))
Add-Check 'Session manager activation object is released if interface casting fails' ((Contains $volume 'object? managerObject = null;') -and (Contains $volume 'ReleaseComObject(managerObject)'))
Add-Check 'Expired COM sessions are skipped without aborting the scan' ((Contains $volume 'if (session is null)') -and (Contains $volume 'catch (InvalidComObjectException ex)'))
Add-Check 'Stale COM volume sessions are removed safely' (Contains $volume 'catch (InvalidComObjectException)')
Add-Check 'Session errors are shown in a transient tooltip, not persisted logs' ((Contains $main 'Windows audio-session inspection failed:') -and (Contains $main 'SetToolTipIfChanged(_audioStatusLabel'))
Add-Check 'Volume control is restricted to the matched phone A2DP endpoints' ((Contains $volume 'IsPhoneMusicSession(displayName, phoneName)') -and (Contains $volume 'TryGetDisplayName') -and (Contains $volume 'FindCaptureEndpointId') -and (Contains $volume 'IAudioCaptureVolume') -and (Contains $volume 'CaptureInputGainCeiling = 0.9f') -and (Contains $volume 'SetMasterVolumeLevelScalar(CaptureInputGainCeiling') -and (Contains $volume 'level / CaptureInputGainCeiling') -and (Contains $volume 'level = CaptureLevelToGain(level)') -and (Contains $volume 'level = GainToCaptureLevel(gain)') -and (Contains $volume 'OpenSubKey(CaptureEndpointsKey, writable: false)') -and (Contains $volume 'A2DP') -and (-not (Contains $volume 'Environment.ProcessId')))
Add-Check 'Mixed-process Core Audio sessions are excluded' ((Contains $volume 'AudclntSNoSingleProcess') -and (Contains $volume 'session spans multiple'))
Add-Check 'No endpoint master-volume fallback is present' (-not ($volume -match 'IAudioEndpointVolume|EndpointVolume'))
Add-Check 'Phone controls are gated until the phone audio session is found' ((Contains $main '_activeConnection is not null && _audioSessionAvailable') -and (Contains $main 'The control stays disabled'))
Add-Check 'Phone mute state is explicitly maintained' (Contains $main 'private bool _phoneMuted;')
Add-Check 'Volume slider maps linearly to Windows session volume' ((Contains $main 'Math.Clamp(value, 0, 100) / 100f') -and (Contains $main 'Math.Clamp(gain, 0f, 1f) * 100f'))
Add-Check 'Late state-change events from replaced connections are ignored' (Contains $main 'Volatile.Read(ref _activeConnection)')
Add-Check 'Audio-session refresh errors are contained' (Contains $main 'Core Audio / device-switch failure must not crash the UI timer')
Add-Check 'Audio-session checks run only while connected and adapt polling rate' ((Contains $main '_audioSessionTimer.Start()') -and (Contains $main '_audioSessionTimer.Stop()') -and (Contains $main 'AudioSessionUnavailableRefreshMs = 5000') -and (Contains $main 'AudioSessionAvailableRefreshMs = 1500'))
Add-Check 'Single-instance mutex guard present' (Contains $program 'Local\Audriva')
Add-Check 'Second launch activates existing window through Win32 message' ((Contains $program 'FindWindow') -and (Contains $program 'PostMessage') -and (Contains $main 'ActivateExistingMessage'))
Add-Check 'Normal taskbar minimize is not converted to tray hide' (-not ($main -match 'Resize\s*\+=.*HideToTray|WindowState == FormWindowState.Minimized\s*\)\s*HideToTray'))
Add-Check 'Tray restore normalizes state before showing' ((Contains $main 'private void RestoreFromTray') -and (Contains $main 'WindowState = FormWindowState.Normal;') -and (Contains $main 'if (!Visible)'))
Add-Check 'Notification-area tray support present' (Contains $main 'HideToTray')
Add-Check 'Tray-only suspension pauses animations and releases sky cache' ((Contains $main 'PauseAllWorkForTray') -and (Contains $main 'ConstellationHeaderRenderer.ReleaseCache()'))
Add-Check 'Tray notification uses minimalist telemetry wording' ((Contains $main 'BalloonTipText = "Hidden in the tray.";') -and (-not (Contains $main 'Right-click the icon to disconnect or exit')))
Add-Check 'Device list double-click hit-tests a real row' ((Contains $main 'MouseDoubleClick') -and (Contains $main 'IndexFromPoint(e.Location)') -and (Contains $main 'ListBox.NoMatches'))
Add-Check 'Blank list double-click cannot connect' ((Contains $main 'if (hitIndex == ListBox.NoMatches)') -and (-not (Contains $main '_deviceList.DoubleClick')))
Add-Check 'Already-connected device cannot be toggled by double-click' ((Contains $main 'Already connected') -and (Contains $main 'activeState == AudioPlaybackConnectionState.Opened'))
Add-Check 'A different live device is not silently replaced' (Contains $main 'Disconnect the active device before switching.')
Add-Check 'Unknown connection state is not treated as Closed' (Contains $main 'Unknown is not equivalent to Closed.')
Add-Check 'Connection label uses minimalist Live readout' ((Contains $main 'SetAudioStatus("Live"') -and (-not (Contains $main 'Phone audio: Connected · volume unavailable')))
$audioColorMatch = [regex]::Match($main, 'private void ApplyAudioStatusColor\(\)\s*\{(?<body>[\s\S]*?)\n    \}')
Add-Check 'Live readout uses neutral foreground, not neon green' ($audioColorMatch.Success -and ($audioColorMatch.Groups['body'].Value -notmatch 'DarkGreen|Color\.Green|128, 210, 164'))
Add-Check 'Idle and disconnected labels use minimalist telemetry copy' ((Contains $main 'SetAudioStatus("Standby")') -and (Contains $main 'SetAudioStatus(_activeConnection is null ? "Standby" : _autoReconnectRunning ? "Connecting" : "Disconnected")'))
Add-Check 'Windows Sound Settings action present' (Contains $main 'ms-settings:sound')
Add-Check 'Input gain slider exposes UI Automation slider patterns' ((Contains $sliderAutomation 'IRawElementProviderSimple') -and (Contains $sliderAutomation 'IRangeValueProvider') -and (Contains $sliderAutomation 'IValueProvider') -and (Contains $sliderAutomation 'RangeValuePatternIdentifiers.Pattern') -and (Contains $sliderAutomation 'ValuePatternIdentifiers.Pattern') -and (Contains $sliderAutomation 'AutomationInteropProvider.ReturnRawElementProvider') -and (Contains $sliderAutomation 'ElementNotEnabledException') -and (Contains $sliderAutomation 'AutomationElementIdentifiers.ItemStatusProperty') -and (Contains $sliderAutomation 'AutomationElementIdentifiers.HelpTextProperty') -and (Contains $sliderAutomation 'CreateAccessibilityInstance'))
Add-Check 'Slider value and mute changes raise automation events' ((Contains $sliderAutomation 'RaiseAutomationPropertyChangedEvent') -and (Contains $sliderAutomation 'RangeValuePatternIdentifiers.ValueProperty') -and (Contains $sliderAutomation 'ValuePatternIdentifiers.ValueProperty') -and (Contains $sliderAutomation 'AccessibilityNotifyClients(AccessibleEvents.ValueChange') -and (Contains $main '_phoneVolumeTrackBar.Muted = _phoneMuted'))
Add-Check 'Status labels and Mute button expose clear accessible names' ((Contains $main '_statusLabel.AccessibleName = $"Connection status: {message}"') -and (Contains $main '_audioStatusLabel.AccessibleName = $"Audio status: {message}"') -and (Contains $main '_phoneVolumeTrackBar.AccessibleName = "Input gain"') -and (Contains $main '"Mute phone stream"') -and (Contains $main '"Unmute phone stream"') -and (Contains $main '_statusLabel.AccessibleDescription = message') -and (Contains $main '_audioStatusLabel.AccessibleDescription = message'))
Add-Check 'Slider accessibility uses the framework UIA reference without packages' ((Contains $project.OuterXml 'Microsoft.WindowsDesktop.App.WPF') -and (-not (Contains $project.OuterXml '<PackageReference')))
Add-Check 'Remember input gain is opt-in and stored per phone' ((Contains $main '_rememberInputGain = _inputGainMemory.Enabled') -and (Contains $main 'ToggleRememberInputGain') -and (Contains $main '"Remember input gain per phone"') -and (Contains $main '_activeDeviceGainRestored') -and (Contains $main 'GetSavedPercent(_activeDeviceId)') -and (Contains $main 'SavePercent(_activeDeviceId, level)') -and (Contains $main 'snapshot = snapshot with { Volume = SliderToGain(savedPercent) }') -and (Contains $inputMemory 'RememberInputGain') -and (Contains $inputMemory 'InputGainLevels') -and (Contains $inputMemory 'SHA256.HashData') -and (Contains $inputMemory 'ClearSavedLevels') -and (Contains $inputMemory 'DeleteSubKeyTree'))
Add-Check 'Remember input gain defaults off and clears levels when disabled' ((Contains $inputMemory 'if (!enabled)') -and (Contains $inputMemory 'if (percent < 0 || percent > 100 || !Enabled)') -and (Contains $inputMemory 'GetSavedPercent') -and (Contains $main 'if (_rememberInputGain && !string.IsNullOrWhiteSpace(_activeDeviceId))'))

$allSource = (Get-ChildItem $sourceDir -Filter '*.cs' | ForEach-Object { Get-Content $_.FullName -Raw }) -join "`n"
Add-Check 'No diagnostic logger references' (-not ($allSource -match 'DiagnosticLog|OpenCurrentLog|StreamWriter|FileStream'))
$writePattern = 'Directory\.CreateDirectory|File\.Write|File\.Append|StreamWriter|FileStream|\.Save\(\s*[^)\s]'
$unexpectedWrites = @(Get-ChildItem $sourceDir -Filter '*.cs' | Where-Object { $_.Name -ne 'NotificationIdentity.cs' -and (Get-Content $_.FullName -Raw) -match $writePattern } | ForEach-Object { $_.Name })
$notificationSource = Get-Content (Join-Path $sourceDir 'NotificationIdentity.cs') -Raw
$notificationWrites = [regex]::Matches($notificationSource, $writePattern).Count
Add-Check 'Only the notification icon cache is written to disk' (($unexpectedWrites.Count -eq 0) -and (Contains $notificationSource 'NotificationIcon.png') -and (Contains $notificationSource 'Environment.SpecialFolder.LocalApplicationData') -and ($notificationWrites -eq 2) -and (Contains $notificationSource 'bitmap.Save(path') -and (Contains $notificationSource 'Directory.CreateDirectory'))
Add-Check 'No telemetry or network client' (-not ($allSource -match 'HttpClient|ApplicationInsights|TelemetryClient|Sentry'))
$packageReferences = $project.SelectNodes('//PackageReference')
Add-Check 'No external NuGet package dependencies' ($packageReferences.Count -eq 0)
Add-Check 'README identifies the working-name caveat' (Contains $readme 'not undergone formal trademark clearance')
Add-Check 'README documents independent-volume limitation' (Contains $readme 'remain disabled')

# Every place that RELEASING.md, step 1, lists for a version bump. Test-StaticQuality.py has the same list.
$version = $project.SelectSingleNode('//PropertyGroup/Version').InnerText
$versionPlaces = [ordered]@{
    'src/Audriva/Audriva.csproj' = @("<AssemblyVersion>$version.0</AssemblyVersion>", "<FileVersion>$version.0</FileVersion>")
    'Install-Audriva.ps1' = @("`$appVersion = '$version'")
    'README.md' = @("badge/version-$version-", "**$version** is the latest tagged release.")
    'SECURITY.md' = @("| ``$version`` | Yes |", "| ``< $version`` | No |")
    'docs/QA-CHECKLIST.md' = @("# Audriva $version ")
    '.github/ISSUE_TEMPLATE/bug_report.yml' = @("placeholder: ""$version""")
    '.github/ISSUE_TEMPLATE/hardware_report.yml' = @("placeholder: ""$version""")
    '.github/ISSUE_TEMPLATE/test_report.yml' = @("placeholder: ""$version""")
    'Test-Quality.ps1' = @("'Version metadata is $version'")
    'Test-StaticQuality.py' = @("""Version metadata is $version""")
}
$versionMisses = @(foreach ($file in $versionPlaces.Keys) {
    $text = Get-Content (Join-Path $root $file) -Raw
    foreach ($expected in $versionPlaces[$file]) {
        if (-not (Contains $text $expected)) { "$file does not contain: $expected" }
    }
})
Add-Check 'Version matches across project files and docs' ($versionMisses.Count -eq 0) ($versionMisses -join "`n")

& dotnet run --project (Join-Path $root 'tests\Audriva.Tests\Audriva.Tests.csproj') -c Release | Out-Null
Add-Check 'Unit tests pass' ($LASTEXITCODE -eq 0)

$checks | ForEach-Object {
    if ($_.Passed) {
        Write-Host ("[PASS] " + $_.Name) -ForegroundColor Green
    }
    else {
        Write-Host ("[FAIL] " + $_.Name) -ForegroundColor Red
        if ($_.Details) { Write-Host $_.Details }
    }
}

$failed = @($checks | Where-Object { -not $_.Passed })
Write-Host "`nStatic QA: $($checks.Count - $failed.Count)/$($checks.Count) passed" -ForegroundColor Cyan
if ($failed.Count -gt 0) { exit 1 }

if ($Build) {
    & (Join-Path $root 'Build-Release.ps1')
    $exe = Join-Path $root 'artifacts\win-x64\Audriva.exe'
    if (-not (Test-Path $exe)) { throw 'Publish completed without an Audriva.exe output.' }
    $length = (Get-Item $exe).Length
    Write-Host "[PASS] Published executable exists ($length bytes): $exe" -ForegroundColor Green
}
