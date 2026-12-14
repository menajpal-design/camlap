using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

internal static class Program
{
    private const string Worker = "--metadata-worker";
    private const string HostedFlag = "CAMLAB_HOSTED_METADATA_QA";
    private const string RunnerFlag = "CAMLAB_DEDICATED_METADATA_RUNNER";

    private enum Signal
    {
        NoDevices = 20, DevicesAdvertised = 21, AccessDenied = 22, ApiUnavailable = 23,
        NativeFailure = 24, SafetyGate = 25, PrerecordedFixtureDecoded = 26
    }

    private enum Kind { WorkerExited, TimedOutStopped, CancelledStopped, CleanupUnconfirmed, StartFailed }
    private sealed record Outcome(Kind Result, Signal? Signal, long ElapsedMs);

    static async Task<int> Main(string[] args)
    {
        if (args.Length == 2 && args[0] == Worker) return (int)await RunWorker(args[1]);
        if (args.Length == 1 && args[0] == "--self-test") return await SelfTest();
        if (args.Length == 1 && args[0] == "--hosted-metadata-proof")
        {
            if (!HostedRunnerEnabled() || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            {
                Write("hosted-metadata-not-started", new Outcome(Kind.WorkerExited, Signal.SafetyGate, 0));
                return 2;
            }
            // These are real Windows child-process timeout/kill tests, on synthetic workers only.
            if (await SelfTest() != 0) return 1;
            var native = await Supervise("enumerate-hosted", TimeSpan.FromSeconds(5));
            Write("native-winrt-metadata-only", native);
            if (native.Result != Kind.WorkerExited ||
                native.Signal is not (Signal.NoDevices or Signal.DevicesAdvertised))
                return 3;
            var fixture = await Supervise("prerecorded-fixture-hosted", TimeSpan.FromSeconds(5));
            Write("native-winrt-prerecorded-bgra-no-camera", fixture);
            return fixture.Result == Kind.WorkerExited && fixture.Signal == Signal.PrerecordedFixtureDecoded ? 0 : 4;
        }
        if (args.Length == 1 && args[0] == "--enumerate-metadata-only")
        {
            if (!DedicatedRunnerEnabled())
            {
                Write("metadata-not-started", new Outcome(Kind.WorkerExited, Signal.SafetyGate, 0));
                return 2;
            }
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            {
                Write("metadata-not-started", new Outcome(Kind.WorkerExited, Signal.ApiUnavailable, 0));
                return 3;
            }
            using var cancellation = new CancellationTokenSource();
            ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; cancellation.Cancel(); };
            Console.CancelKeyPress += onCancel;
            try
            {
                var r = await Supervise("enumerate", TimeSpan.FromSeconds(5), cancellation.Token);
                Write("native-enumeration-metadata-only", r);
                // A listing proves neither camera availability nor permission to initialize.
                return r.Signal is Signal.NoDevices or Signal.DevicesAdvertised ? 0 : 3;
            }
            finally { Console.CancelKeyPress -= onCancel; }
        }
        Console.Error.WriteLine("Use --self-test. Native metadata commands are for an explicitly authorized dedicated diagnostic runner, never automatic.");
        return 2;
    }

    private static bool HostedRunnerEnabled() =>
        Environment.GetEnvironmentVariable(HostedFlag) == "1" &&
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
        Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted" &&
        Environment.GetEnvironmentVariable("RUNNER_OS") == "Windows" &&
        Environment.GetEnvironmentVariable("GITHUB_REF") == "refs/heads/camlab/qa-windows-camera-metadata";

    private static bool DedicatedRunnerEnabled() => Environment.GetEnvironmentVariable(RunnerFlag) == "1";

    private static void Write(string evidence, Outcome outcome)
    {
        // Do not output names, counts, IDs, paths, frames, or error strings.
        Console.WriteLine(JsonSerializer.Serialize(new { evidence, state = outcome.Result.ToString(),
            availability = outcome.Signal?.ToString(), elapsedMs = outcome.ElapsedMs }));
    }

    private static async Task<Signal> RunWorker(string mode)
    {
        switch (mode)
        {
            case "mock-empty": return Signal.NoDevices;
            case "mock-advertised": return Signal.DevicesAdvertised;
            case "mock-denied": return FromHResult(unchecked((int)0x80070005));
            case "mock-unavailable": return FromHResult(unchecked((int)0x80040154));
            case "mock-stuck":
                await Task.Delay(Timeout.InfiniteTimeSpan);
                return Signal.NativeFailure;
            case "prerecorded-fixture-hosted":
                if (!HostedRunnerEnabled()) return Signal.SafetyGate;
#if CAMERA_METADATA_WINRT
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
                {
                    try { return await WinRtVideoMetadata.CheckPrerecordedBgraAsync() ? Signal.PrerecordedFixtureDecoded : Signal.NativeFailure; }
                    catch (Exception ex) { return FromHResult(ex.HResult); }
                }
#endif
                return Signal.ApiUnavailable;
            case "enumerate":
            case "enumerate-hosted":
                // Check in child too. No camera may ever be opened by this project.
                if (mode == "enumerate-hosted" ? !HostedRunnerEnabled() : !DedicatedRunnerEnabled()) return Signal.SafetyGate;
#if CAMERA_METADATA_WINRT
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
                {
                    try
                    {
                        return await WinRtVideoMetadata.AnyAdvertisedAsync() ? Signal.DevicesAdvertised : Signal.NoDevices;
                    }
                    catch (Exception ex)
                    {
                        if (ex is PlatformNotSupportedException or TypeLoadException or DllNotFoundException)
                            return Signal.ApiUnavailable;
                        return FromHResult(ex.HResult);
                    }
                }
#endif
                return Signal.ApiUnavailable;
            default: return Signal.SafetyGate;
        }
    }

    private static Signal FromHResult(int hr) => unchecked((uint)hr) switch
    {
        0x80070005 or 0x800704EC => Signal.AccessDenied,
        0x80040154 or 0x80004002 or 0x8000000F => Signal.ApiUnavailable,
        _ => Signal.NativeFailure
    };

    private static async Task<Outcome> Supervise(string mode, TimeSpan budget, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        if (cancel.IsCancellationRequested) return new(Kind.CancelledStopped, null, 0);
        string? executable = Environment.ProcessPath;
        if (executable == null) return new(Kind.StartFailed, null, clock.ElapsedMilliseconds);
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string? assembly = Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrEmpty(assembly)) return new(Kind.StartFailed, null, clock.ElapsedMilliseconds);
            start.ArgumentList.Add(assembly);
        }
        start.ArgumentList.Add(Worker);
        start.ArgumentList.Add(mode);
        // Mocks cannot accidentally inherit native-enumeration authorization.
        if (mode != "enumerate") start.Environment.Remove(RunnerFlag);
        if (mode is not ("enumerate-hosted" or "prerecorded-fixture-hosted")) start.Environment.Remove(HostedFlag);

        Process? child;
        try { child = Process.Start(start); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        { return new(Kind.StartFailed, null, clock.ElapsedMilliseconds); }
        if (child == null) return new(Kind.StartFailed, null, clock.ElapsedMilliseconds);
        using (child)
        {
            try
            {
                TimeSpan remaining = budget - clock.Elapsed;
                if (remaining <= TimeSpan.Zero) throw new TimeoutException();
                await child.WaitForExitAsync().WaitAsync(remaining, cancel);
                int code = child.ExitCode;
                var signal = Enum.IsDefined(typeof(Signal), code) ? (Signal)code : Signal.NativeFailure;
                return new(Kind.WorkerExited, signal, clock.ElapsedMilliseconds);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                bool stopped = await StopAsync(child);
                return new(!stopped ? Kind.CleanupUnconfirmed :
                    ex is OperationCanceledException ? Kind.CancelledStopped : Kind.TimedOutStopped, null, clock.ElapsedMilliseconds);
            }
        }
    }

    private static async Task<bool> StopAsync(Process child)
    {
        try
        {
            await Task.Run(() =>
            {
                try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { /* Raced with normal process termination. */ }
            }).WaitAsync(TimeSpan.FromSeconds(1));
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1));
            return child.HasExited;
        }
        catch (Exception ex) when (ex is TimeoutException or Win32Exception or InvalidOperationException or NotSupportedException)
        { return false; }
    }

    private static async Task<int> SelfTest()
    {
        foreach (var (mode, expected) in new[]
        {
            ("mock-empty", Signal.NoDevices), ("mock-advertised", Signal.DevicesAdvertised),
            ("mock-denied", Signal.AccessDenied), ("mock-unavailable", Signal.ApiUnavailable)
        })
        {
            var r = await Supervise(mode, TimeSpan.FromSeconds(5));
            Write("synthetic-" + mode, r);
            if (r.Result != Kind.WorkerExited || r.Signal != expected) return 1;
        }
        var hung = await Supervise("mock-stuck", TimeSpan.FromMilliseconds(500));
        Write("synthetic-never-completing-worker", hung);
        if (hung.Result != Kind.TimedOutStopped || hung.ElapsedMs >= 3000) return 1;
        using var token = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        var cancelled = await Supervise("mock-stuck", TimeSpan.FromSeconds(5), token.Token);
        Write("synthetic-cancelled-worker", cancelled);
        if (cancelled.Result != Kind.CancelledStopped || cancelled.ElapsedMs >= 3000) return 1;
        Console.WriteLine("Diagnostics policy passed. No native camera or metadata was used in this mock run.");
        return 0;
    }
}
