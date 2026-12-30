using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace Audriva;

/// <summary>
/// Controls the input level of the connected phone's audio on Windows.
/// Windows creates a hidden "A2DP SNK" capture endpoint for the phone (the
/// same device Windows lists as a microphone) and a render session named
/// after it. Input gain uses the capture endpoint's own level, reset to 100%
/// when a connection starts. If that endpoint is unavailable, the phone's
/// Core Audio render session volume is adjusted instead.
///
/// Only a capture endpoint or session whose display name strictly identifies
/// the connected phone and an A2DP stream is touched. Output endpoint master
/// volume and other apps are never changed.
/// </summary>
internal sealed class AudioSessionVolumeController : IDisposable
{
    private const int AudclntSNoSingleProcess = 0x0889000D;
    private const uint DeviceStateActive = 0x1;
    private const float InputLevelEpsilon = 0.0001f;
    // 100% on the Input gain slider maps to 90% of the Windows capture level.
    private const float CaptureInputGainCeiling = 0.9f;
    private const string CaptureEndpointsKey =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture";
    private const string CaptureEndpointIdPrefix = "{0.0.1.00000000}";
    private const string CaptureDeviceTypeValue = "{a45c254e-df1c-4efd-8020-67d146a850e0},2";
    private const string CaptureDeviceNameValue = "{b3f8fa53-0004-438e-9003-51a46e139bfc},6";

    private readonly List<IAudioSessionControl2> _sessions = new();
    private IAudioCaptureVolume? _captureVolume;
    private string? _captureEndpointId;
    private bool _captureInitialized;
    private string? _phoneName;
    private bool _disposed;

    public AudioSessionSnapshot Refresh(string? phoneName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!string.Equals(_phoneName, phoneName, StringComparison.Ordinal))
        {
            ReleaseCaptureVolume();
            _captureInitialized = false;
        }
        _phoneName = phoneName;
        return Scan();
    }

    /// <summary>
    /// True when this Core Audio session is the music stream Windows creates
    /// for <paramref name="phoneName"/>. The phone name must sit inside the
    /// endpoint parentheses, followed by the A2DP marker. Merely containing the
    /// name would let "Pixel" match "Pixel 8" or "Alice's Pixel".
    /// </summary>
    internal static bool IsPhoneMusicSession(string? sessionDisplayName, string? phoneName)
    {
        if (string.IsNullOrWhiteSpace(sessionDisplayName) || string.IsNullOrWhiteSpace(phoneName))
            return false;

        var name = phoneName.Trim();
        for (var at = sessionDisplayName.IndexOf(name, StringComparison.OrdinalIgnoreCase);
             at >= 0;
             at = sessionDisplayName.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var before = sessionDisplayName.AsSpan(0, at).TrimEnd();
            var after = sessionDisplayName.AsSpan(at + name.Length);
            var opensHere = before.IsEmpty || before[^1] is '(' or '（';
            if (opensHere && after.Length > 0 && char.IsWhiteSpace(after[0]) &&
                after.TrimStart().StartsWith("A2DP", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Windows capture level (0-1) to Input gain (0-1): the ceiling and any level above it read as 100%.</summary>
    internal static float CaptureLevelToGain(float level) =>
        Math.Clamp(level / CaptureInputGainCeiling, 0f, 1f);

    /// <summary>Input gain (0-1) to Windows capture level: 100% is the ceiling, never more.</summary>
    internal static float GainToCaptureLevel(float gain) =>
        Math.Clamp(gain, 0f, 1f) * CaptureInputGainCeiling;

    private void EnsureCaptureVolume(string phoneName)
    {
        if (_captureVolume is not null)
            return;

        _captureEndpointId ??= FindCaptureEndpointId(phoneName);
        if (_captureEndpointId is null)
            return;

        _captureVolume = TryOpenCaptureVolume(_captureEndpointId);
        if (_captureVolume is null)
            _captureEndpointId = null;
    }

    private bool PrepareCaptureVolume(out float level, out bool muted)
    {
        level = 1f;
        muted = false;
        if (_captureVolume is null)
            return false;

        if (!_captureInitialized)
        {
            var eventContext = Guid.NewGuid();
            if (_captureVolume.SetMute(false, ref eventContext) < 0 ||
                _captureVolume.SetMasterVolumeLevelScalar(CaptureInputGainCeiling, ref eventContext) < 0)
            {
                ReleaseCaptureVolume();
                return false;
            }
            _captureInitialized = true;
        }

        if (_captureVolume is null ||
            _captureVolume.GetMasterVolumeLevelScalar(out level) < 0 ||
            _captureVolume.GetMute(out muted) < 0)
        {
            ReleaseCaptureVolume();
            return false;
        }

        level = CaptureLevelToGain(level);
        return true;
    }

    private static string? FindCaptureEndpointId(string phoneName)
    {
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(CaptureEndpointsKey, writable: false);
            if (root is null)
                return null;

            string? fallbackEndpointId = null;
            foreach (var keyName in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(keyName, writable: false);
                if (key is null)
                    continue;

                using var properties = key.OpenSubKey("Properties", writable: false);
                if (properties is null ||
                    properties.GetValue(CaptureDeviceNameValue) is not string deviceName ||
                    string.IsNullOrWhiteSpace(deviceName))
                {
                    continue;
                }

                var endpointType = properties.GetValue(CaptureDeviceTypeValue) as string;
                var displayName = string.IsNullOrWhiteSpace(endpointType)
                    ? deviceName
                    : $"{endpointType} ({deviceName})";
                if (!IsPhoneMusicSession(displayName, phoneName))
                    continue;

                var guid = keyName.Trim('{', '}').ToUpperInvariant();
                var endpointId = $"{CaptureEndpointIdPrefix}.{{{guid}}}";
                if (key.GetValue("DeviceState") is int state && state == (int)DeviceStateActive)
                    return endpointId;
                fallbackEndpointId ??= endpointId;
            }

            return fallbackEndpointId;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or ObjectDisposedException)
        {
            // Registry access is best-effort; the session fallback still works.
        }

        return null;
    }

    private static IAudioCaptureVolume? TryOpenCaptureVolume(string endpointId)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        object? activated = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            Check(enumerator.GetDevice(endpointId, out device));
            var iid = typeof(IAudioCaptureVolume).GUID;
            Check(device.Activate(ref iid, ClassContext.All, IntPtr.Zero, out activated));
            return activated as IAudioCaptureVolume
                ?? throw new InvalidCastException("The capture device did not expose its volume interface.");
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (activated is not IAudioCaptureVolume)
                ReleaseComObject(activated);
            ReleaseComObject(device);
            ReleaseComObject(enumerator);
        }
    }

    private AudioSessionSnapshot Scan()
    {
        ReleaseSessions();
        var phoneName = _phoneName;
        if (string.IsNullOrWhiteSpace(phoneName))
        {
            ReleaseCaptureVolume();
            return AudioSessionSnapshot.Unavailable;
        }

        EnsureCaptureVolume(phoneName);
        var captureReady = PrepareCaptureVolume(out var captureLevel, out var captureMuted);

        IMMDeviceEnumerator? deviceEnumerator = null;
        IMMDeviceCollection? devices = null;
        string? sessionReadError = null;

        try
        {
            deviceEnumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            Check(deviceEnumerator.EnumAudioEndpoints(DataFlow.Render, DeviceStateActive, out var enumeratedDevices));
            devices = enumeratedDevices;
            Check(devices.GetCount(out var deviceCount));

            var activeCount = 0;
            var candidates = new List<SessionCandidate>();

            for (var deviceIndex = 0; deviceIndex < deviceCount; deviceIndex++)
            {
                IMMDevice? device = null;
                IAudioSessionManager2? manager = null;
                object? managerObject = null;
                IAudioSessionEnumerator? sessionEnumerator = null;
                try
                {
                    Check(devices.Item(deviceIndex, out device));
                    var managerId = typeof(IAudioSessionManager2).GUID;
                    Check(device.Activate(ref managerId, ClassContext.All, IntPtr.Zero, out managerObject));
                    manager = managerObject as IAudioSessionManager2
                        ?? throw new InvalidCastException("The activated device did not expose IAudioSessionManager2.");

                    Check(manager.GetSessionEnumerator(out sessionEnumerator));
                    Check(sessionEnumerator.GetCount(out var sessionCount));

                    for (var index = 0; index < sessionCount; index++)
                    {
                        IAudioSessionControl? session = null;
                        var retained = false;
                        try
                        {
                            Check(sessionEnumerator.GetSession(index, out session));
                            if (session is null)
                                continue;

                            var session2 = (IAudioSessionControl2)session;
                            Check(session2.GetState(out var state));
                            if (state == AudioSessionState.Expired)
                                continue;

                            var processIdResult = session2.GetProcessId(out _);
                            // Windows returns this success code when a session spans multiple
                            // processes; the reported PID is only the initial creator. Do not
                            // control that session because it may include another application's audio.
                            if (processIdResult == AudclntSNoSingleProcess)
                                continue;
                            Check(processIdResult);

                            if (!TryGetDisplayName(session2, out var displayName) ||
                                !IsPhoneMusicSession(displayName, phoneName))
                                continue;

                            var simpleVolume = (ISimpleAudioVolume)session2;
                            Check(simpleVolume.GetMasterVolume(out var currentVolume));
                            Check(simpleVolume.GetMute(out var currentMute));
                            if (captureReady && Math.Abs(currentVolume - 1f) >= InputLevelEpsilon)
                            {
                                var eventContext = Guid.Empty;
                                Check(simpleVolume.SetMasterVolume(1f, ref eventContext));
                                currentVolume = 1f;
                            }

                            _sessions.Add(session2);
                            retained = true;
                            if (state == AudioSessionState.Active)
                                activeCount++;
                            candidates.Add(new SessionCandidate(currentVolume, currentMute, state == AudioSessionState.Active));
                        }
                        catch (COMException ex)
                        {
                            // A session can disappear while Windows is enumerating it. Keep a
                            // useful error only when no controllable session survives the scan.
                            sessionReadError ??= FormatError(ex);
                        }
                        catch (InvalidCastException ex)
                        {
                            // A session may not expose the optional volume interface.
                            sessionReadError ??= FormatError(ex);
                        }
                        catch (InvalidComObjectException ex)
                        {
                            // Windows can expire a session while the enumerator is being read.
                            sessionReadError ??= FormatError(ex);
                        }
                        finally
                        {
                            if (!retained && session is not null)
                                ReleaseComObject(session);
                        }
                    }
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException)
                {
                    // One output can disappear while another still carries the phone stream.
                    sessionReadError ??= FormatError(ex);
                }
                finally
                {
                    ReleaseComObject(sessionEnumerator);
                    if (manager is not null)
                        ReleaseComObject(manager);
                    else
                        ReleaseComObject(managerObject);
                    ReleaseComObject(device);
                }
            }

            if (!captureReady && candidates.Count == 0)
                return sessionReadError is null
                    ? AudioSessionSnapshot.Unavailable
                    : AudioSessionSnapshot.Failed(sessionReadError);

            // A previous link's stream can linger briefly beside the new one. Show the
            // loudest unmuted stream, or the first muted one if everything is muted.
            var primary = default(SessionCandidate);
            if (candidates.Count > 0)
            {
                primary = candidates[0];
                for (var i = 1; i < candidates.Count; i++)
                {
                    if (IsBetterPrimary(candidates[i], primary))
                        primary = candidates[i];
                }
            }

            return new AudioSessionSnapshot(
                Available: true,
                StreamActive: activeCount > 0,
                Volume: Math.Clamp(captureReady ? captureLevel : primary.Volume, 0f, 1f),
                Muted: candidates.Count > 0 ? primary.Muted : captureMuted,
                SessionCount: candidates.Count + (captureReady ? 1 : 0),
                Error: null);
        }
        catch (Exception ex)
        {
            // Keep a timer tick failure visible in the UI tooltip without allowing
            // Core Audio enumeration to terminate the WinForms message loop.
            return AudioSessionSnapshot.Failed(FormatError(ex));
        }
        finally
        {
            ReleaseComObject(devices);
            ReleaseComObject(deviceEnumerator);
        }
    }

    private static bool IsBetterPrimary(SessionCandidate candidate, SessionCandidate current)
    {
        if (candidate.Muted != current.Muted)
            return !candidate.Muted;
        if (Math.Abs(candidate.Volume - current.Volume) > 0.0001f)
            return candidate.Volume > current.Volume;
        return candidate.Active && !current.Active;
    }

    private static bool TryGetDisplayName(IAudioSessionControl2 session, out string displayName)
    {
        displayName = string.Empty;
        if (session.GetDisplayName(out var namePtr) < 0)
            return false;

        try
        {
            if (namePtr == IntPtr.Zero)
                return false;
            displayName = Marshal.PtrToStringUni(namePtr) ?? string.Empty;
            return displayName.Length > 0;
        }
        finally
        {
            if (namePtr != IntPtr.Zero)
                Marshal.FreeCoTaskMem(namePtr);
        }
    }

    public bool SetVolume(float volume)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var clamped = Math.Clamp(volume, 0f, 1f);
        if (SetCaptureLevel(clamped))
            return true;

        void ApplyVolume(IAudioSessionControl2 session)
        {
            var simpleVolume = (ISimpleAudioVolume)session;
            var eventContext = Guid.Empty;
            Check(simpleVolume.SetMasterVolume(clamped, ref eventContext));
        }

        if (ApplyToSessions(ApplyVolume))
            return true;
        if (string.IsNullOrWhiteSpace(_phoneName))
            return false;

        // The capture endpoint or phone stream can be recreated after a pause or reconnect.
        Scan();
        return SetCaptureLevel(clamped) || ApplyToSessions(ApplyVolume);
    }

    public bool SetMuted(bool muted)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        void ApplyMute(IAudioSessionControl2 session)
        {
            var simpleVolume = (ISimpleAudioVolume)session;
            var eventContext = Guid.Empty;
            Check(simpleVolume.SetMute(muted, ref eventContext));
        }

        if (ApplyToSessions(ApplyMute))
            return true;
        if (SetCaptureMuted(muted))
            return true;
        if (string.IsNullOrWhiteSpace(_phoneName))
            return false;

        Scan();
        return ApplyToSessions(ApplyMute) || SetCaptureMuted(muted);
    }

    private bool SetCaptureLevel(float gain)
    {
        if (_captureVolume is null)
            return false;

        var eventContext = Guid.NewGuid();
        var level = GainToCaptureLevel(gain);
        if (_captureVolume.SetMasterVolumeLevelScalar(level, ref eventContext) >= 0)
            return true;

        ReleaseCaptureVolume();
        return false;
    }

    private bool SetCaptureMuted(bool muted)
    {
        if (_captureVolume is null)
            return false;

        var eventContext = Guid.NewGuid();
        if (_captureVolume.SetMute(muted, ref eventContext) >= 0)
            return true;

        ReleaseCaptureVolume();
        return false;
    }

    private bool ApplyToSessions(Action<IAudioSessionControl2> action)
    {
        if (_sessions.Count == 0)
            return false;

        var applied = 0;
        for (var index = _sessions.Count - 1; index >= 0; index--)
        {
            try
            {
                action(_sessions[index]);
                applied++;
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException)
            {
                // The output device or audio session may have been replaced.
                ReleaseComObject(_sessions[index]);
                _sessions.RemoveAt(index);
            }
        }
        return applied > 0;
    }

    public void Reset()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _phoneName = null;
        _captureInitialized = false;
        ReleaseCaptureVolume();
        ReleaseSessions();
    }

    private void ReleaseCaptureVolume()
    {
        ReleaseComObject(_captureVolume);
        _captureVolume = null;
        _captureEndpointId = null;
    }

    private void ReleaseSessions()
    {
        foreach (var session in _sessions)
            ReleaseComObject(session);
        _sessions.Clear();
    }

    private static void Check(int result)
    {
        if (result < 0)
            Marshal.ThrowExceptionForHR(result);
    }

    private static string FormatError(Exception exception)
    {
        var message = string.IsNullOrWhiteSpace(exception.Message)
            ? exception.GetType().Name
            : exception.Message.Replace('\r', ' ').Replace('\n', ' ');
        return $"{exception.GetType().Name}: {message} (0x{exception.HResult:X8})";
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            try { Marshal.ReleaseComObject(value); }
            catch (InvalidComObjectException) { }
            catch (COMException) { }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ReleaseCaptureVolume();
        ReleaseSessions();
    }

    private readonly record struct SessionCandidate(float Volume, bool Muted, bool Active);

    internal readonly record struct AudioSessionSnapshot(
        bool Available,
        bool StreamActive,
        float Volume,
        bool Muted,
        int SessionCount,
        string? Error)
    {
        public static AudioSessionSnapshot Unavailable => new(false, false, 1f, false, 0, null);
        public static AudioSessionSnapshot Failed(string error) => new(false, false, 1f, false, 0, error);
    }

    private enum DataFlow { Render, Capture, All }
    private enum Role { Console, Multimedia, Communications }
    private enum AudioSessionState { Active, Inactive, Expired }

    [Flags]
    private enum ClassContext : uint
    {
        InProcessServer = 0x1,
        InProcessHandler = 0x2,
        LocalServer = 0x4,
        RemoteServer = 0x10,
        All = InProcessServer | InProcessHandler | LocalServer | RemoteServer
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(DataFlow dataFlow, uint stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(DataFlow dataFlow, Role role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid interfaceId, ClassContext classContext, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
        [PreserveSig] int OpenPropertyStore(uint accessMode, out IntPtr properties);
        [PreserveSig] int GetId(out IntPtr id);
        [PreserveSig] int GetState(out uint state);
    }

    // IMPORTANT: Do not model these COM interfaces with managed interface
    // inheritance. The .NET COM importer does not reliably lay inherited
    // members into a derived IUnknown vtable. Redeclare every base member in
    // native order before the version-2 additions.
    [ComImport]
    [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        // IAudioSessionManager (base) vtable slots 3-4.
        [PreserveSig] int GetAudioSessionControl(ref Guid sessionGuid, uint streamFlags, out IntPtr sessionControl);
        [PreserveSig] int GetSimpleAudioVolume(ref Guid sessionGuid, uint streamFlags, out IntPtr audioVolume);

        // IAudioSessionManager2 vtable slots 5-9.
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnumerator);
        [PreserveSig] int RegisterSessionNotification(IntPtr notification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr notification);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr notification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr notification);
    }

    [ComImport]
    [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int sessionCount);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl session);
    }

    [ComImport]
    [Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out AudioSessionState state);
        [PreserveSig] int GetDisplayName(out IntPtr displayName);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);
        [PreserveSig] int GetIconPath(out IntPtr iconPath);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid groupingId);
        [PreserveSig] int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr notification);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notification);
    }

    [ComImport]
    [Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl (base) vtable slots 3-11.
        [PreserveSig] int GetState(out AudioSessionState state);
        [PreserveSig] int GetDisplayName(out IntPtr displayName);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);
        [PreserveSig] int GetIconPath(out IntPtr iconPath);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid groupingId);
        [PreserveSig] int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr notification);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notification);

        // IAudioSessionControl2 vtable slots 12-16.
        [PreserveSig] int GetSessionIdentifier(out IntPtr sessionIdentifier);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr sessionInstanceIdentifier);
        [PreserveSig] int GetProcessId(out uint processId);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
    }

    [ComImport]
    [Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }

    // Volume interface for the hidden A2DP SNK capture device only. This is the
    // phone's input level, not the output endpoint master volume.
    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
