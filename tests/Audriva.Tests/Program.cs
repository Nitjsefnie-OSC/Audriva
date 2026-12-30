using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace Audriva.Tests;

/// <summary>
/// Unit tests for the Audriva Eclipse bridge client, the phone audio session
/// matcher and timed operations. A fake Eclipse server listens on a private
/// test pipe, checks the request JSON, and sends the reply JSON back.
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static async Task<int> Main()
    {
        Console.WriteLine("Audriva Unit Tests");
        Console.WriteLine("==================");

        await RunAsync("status request parses the reply into headset status", TestStatusAsync);
        await RunAsync("set_anc request sends mode and level and parses the reply", TestSetAncAsync);
        await RunAsync("show request returns true only when Eclipse replies ok", TestShowAsync);
        await RunAsync("status request returns null when Eclipse is not running", TestNoServerAsync);
        await RunAsync("status request gives up when Eclipse accepts it and never replies", TestSilentServerAsync);
        await RunAsync("phone A2DP sink session matches the connected phone", TestMusicSessionMatches);
        await RunAsync("similar phone names do not match another phone's session", TestMusicSessionRejectsSimilarNames);
        await RunAsync("non-A2DP sessions are never treated as phone music", TestMusicSessionRejectsOtherStreams);
        await RunAsync("empty names and surrounding whitespace are handled safely", TestMusicSessionInputHandling);
        await RunAsync("capture level reads as input gain below the 90% ceiling", TestCaptureLevelToGain);
        await RunAsync("input gain never sets the capture level above the 90% ceiling", TestGainToCaptureLevel);
        await RunAsync("input gain memory stores per-phone percentages when enabled", TestInputGainMemoryRoundTrip);
        await RunAsync("input gain memory validates percentages and ignores bad values", TestInputGainMemoryValidation);
        await RunAsync("input gain memory clears saved levels when disabled", TestInputGainMemoryClearOnDisable);
        await RunAsync("timed operation returns the result when it finishes in time", TestTimedOperationResult);
        await RunAsync("timed operation times out when the task never finishes", TestTimedOperationTimeout);
        await RunAsync("timed operation stops waiting when cancelled", TestTimedOperationCancellation);
        await RunAsync("timed operation does not start for an already cancelled token", TestTimedOperationAlreadyCancelled);
        await RunAsync("timed operation passes through an exception from the task", TestTimedOperationFault);
        await RunAsync("timed operation returns a null result when the task finishes in time", TestTimedOperationNullResult);

        Console.WriteLine();
        Console.WriteLine($"Results: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static async Task RunAsync(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"  [PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"  [FAIL] {name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void AssertEq<T>(T expected, T actual, string label = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{label} expected '{expected}', got '{actual}'");
    }

    private static string NewTestPipe() =>
        "Audriva.Eclipse.Ipc.Test." + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Binds a fake server pipe, runs the client call, checks the request JSON,
    /// and writes the given reply JSON line.
    /// </summary>
    private static async Task RunFakeEclipseAsync(string replyJson, Action<JsonElement> checkRequest, Action call)
    {
        using var server = new NamedPipeServerStream(
            TuneBridgeClient.PipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var cts = new CancellationTokenSource(5000);

        var serve = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync(cts.Token).ConfigureAwait(false);
            var request = await ReadLineAsync(server).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(request);
            checkRequest(doc.RootElement);

            var tx = Encoding.UTF8.GetBytes(replyJson + "\n");
            await server.WriteAsync(tx).ConfigureAwait(false);
            await server.FlushAsync().ConfigureAwait(false);
        });

        call();
        await serve;
    }

    private static async Task<string> ReadLineAsync(Stream stream)
    {
        var buf = new byte[1024];
        using var ms = new MemoryStream();
        while (ms.Length < 4096)
        {
            int n = await stream.ReadAsync(buf).ConfigureAwait(false);
            if (n <= 0) break;
            int nl = Array.IndexOf(buf, (byte)'\n', 0, n);
            if (nl >= 0) { ms.Write(buf, 0, nl); break; }
            ms.Write(buf, 0, n);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static async Task TestStatusAsync()
    {
        TuneBridgeClient.PipeName = NewTestPipe();
        string? cmd = null;
        TuneBridgeClient.HeadsetStatus? status = null;

        await RunFakeEclipseAsync(
            "{\"ok\":true,\"connected\":true,\"deviceName\":\"realme Buds Wireless 5 ANC\",\"batteryPercent\":85,\"charging\":false,\"ancMode\":\"NoiseCancellation\",\"ancLevel\":\"Deep\",\"eqPresetId\":2,\"error\":null}",
            req => cmd = req.GetProperty("cmd").GetString(),
            () => status = TuneBridgeClient.TryGetStatus());

        AssertEq("status", cmd, "request cmd");
        Assert(status is not null, "status reply should parse");
        AssertEq(true, status!.Ok, "ok");
        AssertEq(true, status.Connected, "connected");
        AssertEq("realme Buds Wireless 5 ANC", status.DeviceName, "deviceName");
        AssertEq(85, status.BatteryPercent ?? -1, "batteryPercent");
        AssertEq(false, status.Charging, "charging");
        AssertEq("NoiseCancellation", status.AncMode, "ancMode");
        AssertEq("Deep", status.AncLevel, "ancLevel");
        AssertEq(2, status.EqPresetId ?? -1, "eqPresetId");
        AssertEq<string?>(null, status.Error, "error");
    }

    private static async Task TestSetAncAsync()
    {
        TuneBridgeClient.PipeName = NewTestPipe();
        string? cmd = null, mode = null, level = null;
        TuneBridgeClient.HeadsetStatus? status = null;

        await RunFakeEclipseAsync(
            "{\"ok\":true,\"connected\":true,\"deviceName\":\"realme Buds Wireless 5 ANC\",\"batteryPercent\":85,\"charging\":false,\"ancMode\":\"Transparency\",\"ancLevel\":\"Light\",\"eqPresetId\":2,\"error\":null}",
            req =>
            {
                cmd = req.GetProperty("cmd").GetString();
                mode = req.GetProperty("mode").GetString();
                level = req.GetProperty("level").GetString();
            },
            () => status = TuneBridgeClient.TrySetAnc("Transparency", "Light"));

        AssertEq("set_anc", cmd, "request cmd");
        AssertEq("Transparency", mode, "request mode");
        AssertEq("Light", level, "request level");
        Assert(status is not null, "set_anc reply should parse");
        AssertEq(true, status!.Ok, "ok");
        AssertEq("Transparency", status.AncMode, "reply ancMode");
        AssertEq("Light", status.AncLevel, "reply ancLevel");
    }

    private static async Task TestShowAsync()
    {
        bool shown = false;
        string? cmd = null;

        TuneBridgeClient.PipeName = NewTestPipe();
        await RunFakeEclipseAsync(
            "{\"ok\":true,\"connected\":false,\"deviceName\":\"\",\"batteryPercent\":null,\"charging\":false,\"ancMode\":\"Unknown\",\"ancLevel\":\"None\",\"eqPresetId\":null,\"error\":null}",
            req => cmd = req.GetProperty("cmd").GetString(),
            () => shown = TuneBridgeClient.TryShowWindow());
        AssertEq("show", cmd, "request cmd");
        AssertEq(true, shown, "ok=true reply");

        TuneBridgeClient.PipeName = NewTestPipe();
        await RunFakeEclipseAsync(
            "{\"ok\":false,\"connected\":false,\"deviceName\":\"\",\"batteryPercent\":null,\"charging\":false,\"ancMode\":\"Unknown\",\"ancLevel\":\"None\",\"eqPresetId\":null,\"error\":\"Unknown command: show\"}",
            _ => { },
            () => shown = TuneBridgeClient.TryShowWindow());
        AssertEq(false, shown, "ok=false reply");
    }

    private static Task TestNoServerAsync()
    {
        TuneBridgeClient.PipeName = NewTestPipe();
        var status = TuneBridgeClient.TryGetStatus();
        Assert(status is null, "no server should return null");
        return Task.CompletedTask;
    }

    private static async Task TestSilentServerAsync()
    {
        TuneBridgeClient.PipeName = NewTestPipe();
        using var server = new NamedPipeServerStream(
            TuneBridgeClient.PipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var cts = new CancellationTokenSource(5000);
        string? request = null;

        var serve = Task.Run(async () =>
        {
            try
            {
                await server.WaitForConnectionAsync(cts.Token).ConfigureAwait(false);
                request = await ReadLineAsync(server).ConfigureAwait(false);
                await Task.Delay(Timeout.Infinite, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Cancelled below once the client gave up, or after 5 seconds: closing the pipe
                // then releases a client that would wait forever.
            }
            finally
            {
                server.Dispose();
            }
        });

        var started = DateTime.UtcNow;
        var status = TuneBridgeClient.TryGetStatus(timeoutMs: 50);
        var elapsed = DateTime.UtcNow - started;
        cts.Cancel();
        await serve;

        Assert(status is null, "a silent Eclipse should give no status");
        Assert(elapsed < TimeSpan.FromSeconds(2), "the deadline should end the wait for a reply");
        AssertEq("{\"cmd\":\"status\"}", request, "request line");
    }

    private static Task TestMusicSessionMatches()
    {
        Assert(AudioSessionVolumeController.IsPhoneMusicSession(
            "Microphone (Nothing Phone (4a) Pro A2DP SNK)", "Nothing Phone (4a) Pro"),
            "exact phone in A2DP sink session should match");
        Assert(AudioSessionVolumeController.IsPhoneMusicSession(
            "Mikrofon (nothing phone (4A) pro a2dp sink)", "Nothing Phone (4a) Pro"),
            "match should ignore case");
        Assert(AudioSessionVolumeController.IsPhoneMusicSession(
            "Mikrofon （Nothing Phone (4a) Pro A2DP SNK）", "Nothing Phone (4a) Pro"),
            "full-width parentheses around the phone name should match");
        Assert(AudioSessionVolumeController.IsPhoneMusicSession(
            "Pixel 8 A2DP SNK", "Pixel 8"),
            "session name beginning with the phone name should match");
        return Task.CompletedTask;
    }

    private static Task TestMusicSessionRejectsSimilarNames()
    {
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession(
            "Microphone (Pixel 8 A2DP SNK)", "Pixel"),
            "shorter name must not claim a longer phone's session");
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession(
            "Microphone (Alice's Pixel A2DP SNK)", "Pixel"),
            "name inside another word must not match");
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession(
            "Microphone (Pixel 8 Pro A2DP SNK)", "Pixel 8"),
            "phone name must fill the space before the A2DP marker");
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession(
            "Microphone (Pixel 8 A2DP SNK)", "Pixel 8 Pro"),
            "longer name must not match a shorter phone");
        return Task.CompletedTask;
    }

    private static Task TestMusicSessionRejectsOtherStreams()
    {
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession(
            "Microphone (Pixel 8 Hands-Free HF Audio)", "Pixel 8"),
            "hands-free call stream is not the music stream");
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession(
            "Microphone (Pixel 8)", "Pixel 8"),
            "session without the A2DP marker is not the music stream");
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession(
            "Speakers (Realtek(R) Audio)", "Realtek"),
            "ordinary output sessions are ignored");
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession(
            "Microphone (Pixel 8 A2DP SNK)", "Realtek"),
            "unrelated phone name is ignored");
        return Task.CompletedTask;
    }

    private static Task TestMusicSessionInputHandling()
    {
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession(null, "Pixel 8"), "null session name");
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession("", "Pixel 8"), "empty session name");
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession("Microphone (Pixel 8 A2DP SNK)", null), "null phone name");
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession("Microphone (Pixel 8 A2DP SNK)", "   "), "blank phone name");
        Assert(!AudioSessionVolumeController.IsPhoneMusicSession("Microphone ( A2DP SNK)", "   "), "blank phone name inside match");
        Assert(AudioSessionVolumeController.IsPhoneMusicSession(
            "Microphone (Pixel 8 A2DP SNK)", "  Pixel 8  "), "surrounding whitespace in phone name");
        return Task.CompletedTask;
    }

    private static void WithTestInputGainMemory(Action<InputGainMemory, string> test)
    {
        var settingsPath = @"Software\Audriva.Tests." + Guid.NewGuid().ToString("N");
        try
        {
            test(new InputGainMemory(settingsPath), settingsPath);
        }
        finally
        {
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(settingsPath, throwOnMissingSubKey: false); }
            catch (Exception) { }
        }
    }

    private static Task TestInputGainMemoryRoundTrip()
    {
        WithTestInputGainMemory((memory, settingsPath) =>
        {
            Assert(!memory.Enabled, "remembering input gain must be opt-in by default");
            AssertEq<int?>(null, memory.GetSavedPercent("phone-A"), "unset phone");
            Assert(!memory.SavePercent("phone-A", 73), "saving must be refused while the option is off");
            AssertEq<int?>(null, memory.GetSavedPercent("phone-A"), "disabled save must not persist");

            memory.SetEnabled(true);
            Assert(memory.Enabled, "preference should persist after enabling");
            AssertEq(1, Convert.ToInt32(Microsoft.Win32.Registry.GetValue(
                $@"HKEY_CURRENT_USER\{settingsPath}", InputGainMemory.RememberValueName, null)), "remember value");

            Assert(memory.SavePercent("phone-A", 73), "save phone A");
            Assert(memory.SavePercent("phone-B", 0), "save phone B at the bottom of the range");
            Assert(memory.SavePercent("phone-C", 100), "save phone C at the top of the range");
            AssertEq<int?>(73, memory.GetSavedPercent("phone-A"), "phone A value");
            AssertEq<int?>(73, memory.GetSavedPercent("  phone-a  "), "device ids should ignore case and outer whitespace");
            AssertEq<int?>(0, memory.GetSavedPercent("phone-B"), "phone B value");
            AssertEq<int?>(100, memory.GetSavedPercent("phone-C"), "phone C value");
            AssertEq<int?>(null, memory.GetSavedPercent("phone-D"), "an unrelated phone has no saved value");

            var valueName = InputGainMemory.DeviceValueName("phone-A");
            Assert(valueName is not null && valueName.Length == 64, "device value name should be a SHA-256 hex string");
            Assert(valueName == valueName!.ToUpperInvariant(), "device value name should be stable upper-case hex");
            Assert(!valueName.Contains("PHONE", StringComparison.Ordinal), "raw device id must not appear in the value name");
        });
        return Task.CompletedTask;
    }

    private static Task TestInputGainMemoryValidation()
    {
        WithTestInputGainMemory((memory, settingsPath) =>
        {
            memory.SetEnabled(true);
            Assert(!memory.SavePercent("phone-A", -1), "negative percentage rejected");
            Assert(!memory.SavePercent("phone-A", 101), "percentage above 100 rejected");
            Assert(!memory.SavePercent(null, 50), "null device id rejected");
            Assert(!memory.SavePercent("   ", 50), "blank device id rejected");
            AssertEq<int?>(null, memory.GetSavedPercent("phone-A"), "rejected saves leave no value");
            AssertEq<int?>(null, memory.GetSavedPercent(null), "null device id has no saved value");

            // Corrupt or hand-edited registry data must read as "no saved level".
            var levelsPath = $@"{settingsPath}\{InputGainMemory.LevelsSubKeyName}";
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(levelsPath, writable: true))
            {
                key!.SetValue(InputGainMemory.DeviceValueName("phone-A")!, 150, Microsoft.Win32.RegistryValueKind.DWord);
                key.SetValue(InputGainMemory.DeviceValueName("phone-B")!, "loud", Microsoft.Win32.RegistryValueKind.String);
            }
            AssertEq<int?>(null, memory.GetSavedPercent("phone-A"), "out-of-range stored value ignored");
            AssertEq<int?>(null, memory.GetSavedPercent("phone-B"), "non-numeric stored value ignored");
        });
        return Task.CompletedTask;
    }

    private static Task TestCaptureLevelToGain()
    {
        AssertMapping(AudioSessionVolumeController.CaptureLevelToGain, "level",
            (0f, 0f), (0.45f, 0.5f), (0.9f, 1f), (0.95f, 1f), (1f, 1f), (-0.1f, 0f), (1.5f, 1f));
        return Task.CompletedTask;
    }

    private static Task TestGainToCaptureLevel()
    {
        AssertMapping(AudioSessionVolumeController.GainToCaptureLevel, "gain",
            (0f, 0f), (0.5f, 0.45f), (1f, 0.9f), (-0.1f, 0f), (1.5f, 0.9f));
        return Task.CompletedTask;
    }

    private static void AssertMapping(Func<float, float> map, string label, params (float From, float To)[] cases)
    {
        foreach (var (from, to) in cases)
        {
            var actual = map(from);
            Assert(Math.Abs(actual - to) < 0.0001f, $"{label} {from}: expected '{to}', got '{actual}'");
        }
    }

    private static Task TestInputGainMemoryClearOnDisable()
    {
        WithTestInputGainMemory((memory, settingsPath) =>
        {
            memory.SetEnabled(true);
            Assert(memory.SavePercent("phone-A", 45), "save A");
            Assert(memory.SavePercent("phone-B", 80), "save B");
            var levelsPath = $@"{settingsPath}\{InputGainMemory.LevelsSubKeyName}";
            Assert(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(levelsPath, writable: false) is not null, "levels key exists");

            memory.SetEnabled(false);
            Assert(!memory.Enabled, "preference should persist after disabling");
            Assert(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(levelsPath, writable: false) is null, "levels key removed");
            AssertEq<int?>(null, memory.GetSavedPercent("phone-A"), "phone A cleared");
            AssertEq<int?>(null, memory.GetSavedPercent("phone-B"), "phone B cleared");
            Assert(!memory.SavePercent("phone-A", 60), "saving is refused after disabling");

            memory.SetEnabled(true);
            AssertEq<int?>(null, memory.GetSavedPercent("phone-A"), "re-enabling starts from a clean slate");
        });
        return Task.CompletedTask;
    }

    private static async Task TestTimedOperationResult()
    {
        var result = await TimedOperation.RunAsync(
            _ => Task.FromResult("opened"),
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        AssertEq("opened", result, "timed result");
    }

    private static async Task TestTimedOperationTimeout()
    {
        var never = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = DateTime.UtcNow;
        var timedOut = false;

        try
        {
            await TimedOperation.RunAsync(_ => never.Task, TimeSpan.FromMilliseconds(40), CancellationToken.None);
        }
        catch (TimeoutException)
        {
            timedOut = true;
        }

        Assert(timedOut, "a task that never finishes should raise TimeoutException");
        Assert(DateTime.UtcNow - started < TimeSpan.FromSeconds(2), "timeout should not wait for the stuck task");

        // Let the abandoned task fault after the timeout to confirm it is observed and does not crash.
        never.SetException(new InvalidOperationException("late failure"));
        await Task.Delay(20);
    }

    private static async Task TestTimedOperationCancellation()
    {
        var never = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(40));
        var cancelled = false;

        try
        {
            await TimedOperation.RunAsync(_ => never.Task, TimeSpan.FromSeconds(5), cts.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        Assert(cancelled, "caller cancellation should stop the wait");
    }

    private static async Task TestTimedOperationAlreadyCancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var started = false;
        var cancelled = false;

        try
        {
            await TimedOperation.RunAsync(
                _ =>
                {
                    started = true;
                    return Task.FromResult(1);
                },
                TimeSpan.FromSeconds(1),
                cts.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        Assert(cancelled, "pre-cancelled token should throw before running the operation");
        Assert(!started, "operation should not start for a pre-cancelled token");
    }

    private static async Task TestTimedOperationFault()
    {
        var started = DateTime.UtcNow;
        InvalidOperationException? caught = null;

        try
        {
            await TimedOperation.RunAsync<string>(
                _ => Task.FromException<string>(new InvalidOperationException("operation failed")),
                TimeSpan.FromSeconds(5),
                CancellationToken.None);
        }
        catch (InvalidOperationException ex)
        {
            caught = ex;
        }

        Assert(caught is not null, "an exception from the task should pass through");
        AssertEq("operation failed", caught!.Message, "exception message");
        Assert(DateTime.UtcNow - started < TimeSpan.FromSeconds(2), "a faulted task should stop the wait at once");
    }

    private static async Task TestTimedOperationNullResult()
    {
        var result = await TimedOperation.RunAsync<string?>(
            _ => Task.FromResult<string?>(null),
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        AssertEq<string?>(null, result, "null result");

        var empty = await TimedOperation.RunAsync(
            _ => Task.FromResult(""),
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        AssertEq("", empty, "empty result");
    }
}
