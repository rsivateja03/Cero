using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Preferences;

namespace Cero.Platform;

public sealed record PlayerStatus(
    int Pid,
    VideoOutputMode VideoOutput,
    VideoProfileMode VideoProfile,
    long StartedUtcTicks);

/// <summary>Per-PID CurrentUserOnly player control pipe serving reload and status queries.</summary>
public static class ReloadGate
{
    private const string PipePrefix = "Cero_Reload_";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly TimeSpan IoTimeout = TimeSpan.FromSeconds(1.5);
    private static readonly Lock LifecycleGate = new();
    private static readonly Lock Gate = new();

    private static CancellationTokenSource? _cts;
    private static Task? _serverTask;
    private static Action? _onReloadRequested;
    private static Func<string>? _getStatusLine;

    public static string PipeNameForPid(int pid) => $"{PipePrefix}{pid}";

    public static void Register(
        Action onReloadRequested,
        Func<string>? getStatusLine = null)
    {
        ArgumentNullException.ThrowIfNull(onReloadRequested);

        lock (LifecycleGate)
        {
            StopCurrentServer();

            CancellationTokenSource newCts = new();
            lock (Gate)
            {
                _onReloadRequested = onReloadRequested;
                _getStatusLine = getStatusLine;
                _cts = newCts;
                CancellationToken ct = newCts.Token;
                _serverTask = Task.Run(() => RunServerAsync(PipeNameForPid(Environment.ProcessId), ct), ct);
            }
        }
    }

    public static void Shutdown()
    {
        lock (LifecycleGate)
        {
            StopCurrentServer();
        }
    }

    private static void StopCurrentServer()
    {
        CancellationTokenSource? oldCts;
        Task? oldTask;
        lock (Gate)
        {
            _onReloadRequested = null;
            _getStatusLine = null;
            oldCts = _cts;
            oldTask = _serverTask;
            _cts = null;
            _serverTask = null;
        }

        StopServer(oldCts, oldTask);
    }

    public static int CountRunningInstances()
    {
        try
        {
            string name = Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "Cero";
            Process[] processes = Process.GetProcessesByName(name);
            try
            {
                return processes.Length;
            }
            finally
            {
                foreach (Process process in processes)
                    process.Dispose();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(ReloadGate), "Could not enumerate running Cero instances", ex);
            return 1;
        }
    }

    public static IReadOnlyList<PlayerStatus> QueryAllPlayerStatuses()
    {
        var results = new List<PlayerStatus>();
        int selfPid = Environment.ProcessId;

        foreach (int pid in EnumerateOtherCandidatePids(selfPid))
        {
            string? reply = TrySendQuery(pid, "status", connectTimeoutMs: 200);
            if (TryParseStatus(pid, reply, out PlayerStatus? status) && status is not null)
                results.Add(status);
        }

        return results;
    }

    public static int BroadcastReloadToOthers()
    {
        int notified = 0;
        foreach (int pid in EnumerateOtherCandidatePids(Environment.ProcessId))
        {
            if (TrySendReload(pid))
                notified++;
        }

        return notified;
    }

    public static bool SendReloadToPid(int targetPid) => TrySendReload(targetPid);

    public static string FormatStatusLine(VideoOutputMode output, VideoProfileMode profile, long startedUtcTicks) =>
        $"{output}|{profile}|{startedUtcTicks.ToString(CultureInfo.InvariantCulture)}";

    public static bool SpawnReloadProcess(
        string? filePath,
        double? positionSeconds,
        bool isPaused,
        string? openSettingsPage,
        int? windowX = null,
        int? windowY = null,
        int? windowWidth = null,
        int? windowHeight = null,
        bool isAlwaysOnTop = false)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            AppLog.Error(LogLayer.Platform, nameof(ReloadGate), "Cannot reload player: Environment.ProcessPath is empty.");
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false
            };

            foreach (string arg in LaunchOptions.BuildReloadArgs(
                         Environment.ProcessId,
                         filePath,
                         positionSeconds,
                         isPaused,
                         openSettingsPage,
                         windowX,
                         windowY,
                         windowWidth,
                         windowHeight,
                         isAlwaysOnTop))
            {
                startInfo.ArgumentList.Add(arg);
            }

            Process? started = Process.Start(startInfo);
            started?.Dispose();
            return started is not null;
        }
        catch (Exception ex)
        {
            AppLog.Error(LogLayer.Platform, nameof(ReloadGate), "Failed to spawn reloaded Cero process", ex);
            return false;
        }
    }

    public static void WaitForProcessExit(int pid, int timeoutMs = 4000)
    {
        if (pid <= 0 || pid == Environment.ProcessId)
            return;

        try
        {
            using Process process = Process.GetProcessById(pid);
            if (!process.HasExited)
                process.WaitForExit(timeoutMs);
        }
        catch (ArgumentException)
        {
            // Process already exited.
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(ReloadGate), $"Waiting for previous process {pid} failed", ex);
        }
    }

    private static List<int> EnumerateOtherCandidatePids(int selfPid)
    {
        var pids = new List<int>();
        try
        {
            string name = Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "Cero";
            Process[] processes = Process.GetProcessesByName(name);
            try
            {
                foreach (Process process in processes)
                {
                    if (process.Id != selfPid)
                        pids.Add(process.Id);
                }
            }
            finally
            {
                foreach (Process process in processes)
                    process.Dispose();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(ReloadGate), "Could not enumerate candidate Cero processes", ex);
        }

        return pids;
    }

    private static bool TryParseStatus(int pid, string? reply, out PlayerStatus? status)
    {
        status = null;
        if (string.IsNullOrWhiteSpace(reply))
            return false;

        string[] parts = reply.Trim().Split('|');
        if (parts.Length < 3)
            return false;

        if (!Enum.TryParse(parts[0], ignoreCase: true, out VideoOutputMode output))
            return false;

        if (!Enum.TryParse(parts[1], ignoreCase: true, out VideoProfileMode profile))
            return false;

        if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long startedTicks))
            return false;

        status = new PlayerStatus(pid, output, profile, startedTicks);
        return true;
    }

    private static string? TrySendQuery(int targetPid, string command, int connectTimeoutMs)
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                PipeNameForPid(targetPid),
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

            client.Connect(connectTimeoutMs);
            using var timeoutCts = new CancellationTokenSource(IoTimeout);
            using (var writer = new StreamWriter(client, Utf8NoBom, leaveOpen: true) { AutoFlush = false })
            {
                writer.WriteLineAsync(command.AsMemory(), timeoutCts.Token).GetAwaiter().GetResult();
                writer.FlushAsync(timeoutCts.Token).GetAwaiter().GetResult();
            }

            using var reader = new StreamReader(client, Utf8NoBom, leaveOpen: true);
            return reader.ReadLineAsync(timeoutCts.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            // Non-player process (e.g. --settings-host) or exiting player.
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(ReloadGate), $"Query '{command}' to Cero PID {targetPid} failed", ex);
            return null;
        }
    }

    private static bool TrySendReload(int targetPid)
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                PipeNameForPid(targetPid),
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

            client.Connect(750);
            using var timeoutCts = new CancellationTokenSource(IoTimeout);
            using var writer = new StreamWriter(client, Utf8NoBom, leaveOpen: true) { AutoFlush = false };
            writer.WriteLineAsync("reload".AsMemory(), timeoutCts.Token).GetAwaiter().GetResult();
            writer.FlushAsync(timeoutCts.Token).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(ReloadGate), $"Could not signal reload to Cero PID {targetPid}", ex);
            return false;
        }
    }

    private static async Task RunServerAsync(string pipeName, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(IoTimeout);
                using var reader = new StreamReader(server, Utf8NoBom, leaveOpen: true);
                string? command = (await reader.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false))?.Trim();

                if (ct.IsCancellationRequested)
                    break;

                if (string.Equals(command, "reload", StringComparison.OrdinalIgnoreCase))
                {
                    Action? callback;
                    lock (Gate)
                    {
                        if (ct.IsCancellationRequested)
                            break;
                        callback = _onReloadRequested;
                    }
                    callback?.Invoke();
                }
                else if (string.Equals(command, "status", StringComparison.OrdinalIgnoreCase))
                {
                    Func<string>? getter;
                    lock (Gate)
                    {
                        if (ct.IsCancellationRequested)
                            break;
                        getter = _getStatusLine;
                    }
                    string reply = getter?.Invoke() ?? string.Empty;
                    using var writer = new StreamWriter(server, Utf8NoBom, leaveOpen: true) { AutoFlush = false };
                    await writer.WriteLineAsync(reply.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
                    await writer.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested)
                    break;

                AppLog.Warn(LogLayer.Platform, nameof(ReloadGate), "Reload IPC pipe cycle failed", ex);
                try
                {
                    await Task.Delay(50, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private static void StopServer(CancellationTokenSource? cts, Task? serverTask)
    {
        if (cts is null)
            return;

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed.
        }

        bool completed = true;
        if (serverTask is not null)
        {
            try
            {
                completed = serverTask.Wait(TimeSpan.FromMilliseconds(400));
            }
            catch (AggregateException ex)
            {
                AppLog.Warn(LogLayer.Platform, nameof(ReloadGate), "Reload pipe server exited with error", ex);
            }
        }

        if (completed)
            cts.Dispose();
    }
}
