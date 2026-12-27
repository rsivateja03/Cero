using System.Globalization;
using System.IO.Pipes;
using System.Text;
using Cero.Core.Diagnostics;
using Cero.Native.Win32;

namespace Cero.Platform;

/// <summary>Single-instance mutex + CurrentUserOnly named pipe with PID handshake for targeted foreground activation.</summary>
public static class SingleInstanceGate
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly TimeSpan IoTimeout = TimeSpan.FromSeconds(2);
    private static readonly Lock Gate = new();
    private static readonly Queue<string?> Pending = new();

    private static Mutex? _mutex;
    private static CancellationTokenSource? _cts;
    private static Task? _serverTask;
    private static Action<string?>? _handler;

    /// <summary>Returns true when an existing instance owns the mutex and received the launch path.</summary>
    public static bool TryRedirectIfRunning(string? filePath)
    {
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: true, AppIdentity.SingleInstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                mutex.Dispose();
                return SendToRunningInstance(filePath);
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            // Mutex likely belongs to an elevated or separate-session instance; allow launching normally.
            AppLog.Warn(LogLayer.Platform, nameof(SingleInstanceGate), "Single-instance mutex access denied; launching normally", ex);
            return false;
        }

        CancellationToken ct;
        lock (Gate)
        {
            _mutex = mutex;
            _cts = new CancellationTokenSource();
            ct = _cts.Token;
            _serverTask = Task.Run(() => RunServerAsync(ct), ct);
        }
        return false;
    }

    /// <summary>Registers the launch receiver and replays any queued early activations in FIFO order.</summary>
    public static void Register(Action<string?> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        List<string?> early;
        lock (Gate)
        {
            _handler = handler;
            early = Pending.ToList();
            Pending.Clear();
        }

        foreach (string? path in early)
            handler(path);
    }

    /// <summary>Stops the pipe server and releases the mutex. Safe to call multiple times from Program.Main finally.</summary>
    public static void Shutdown()
    {
        CancellationTokenSource? cts;
        Task? serverTask;
        Mutex? mutex;

        lock (Gate)
        {
            _handler = null;
            cts = _cts;
            _cts = null;
            serverTask = _serverTask;
            _serverTask = null;
            mutex = _mutex;
            _mutex = null;
        }

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed during concurrent shutdown.
            }

            bool completed = true;
            if (serverTask is not null)
            {
                try
                {
                    completed = serverTask.Wait(TimeSpan.FromMilliseconds(500));
                }
                catch (AggregateException ex)
                {
                    AppLog.Warn(LogLayer.Platform, nameof(SingleInstanceGate), "IPC pipe server exited with error", ex);
                }
            }

            if (completed)
                cts.Dispose();
        }

        if (mutex is not null)
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Expected when Shutdown runs on a different thread than mutex acquisition or already released.
            }

            mutex.Dispose();
        }
    }

    private static async Task RunServerAsync(CancellationToken ct)
    {
        string serverPidText = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    AppIdentity.SingleInstancePipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(IoTimeout);

                // Handshake step 1: send our PID so the client grants foreground rights ONLY to this process.
                using (var writer = new StreamWriter(server, Utf8NoBom, leaveOpen: true) { AutoFlush = false })
                {
                    await writer.WriteLineAsync(serverPidText.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
                    await writer.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
                }

                // Handshake step 2: read the launched file path (or empty line for focus-only activation).
                using var reader = new StreamReader(server, Utf8NoBom, leaveOpen: true);
                string? line = await reader.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false);
                if (line is not null)
                    Dispatch(string.IsNullOrWhiteSpace(line) ? null : line.Trim().Trim('"'));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested)
                    break;

                AppLog.Warn(LogLayer.Platform, nameof(SingleInstanceGate), "IPC pipe cycle failed", ex);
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

    private static void Dispatch(string? path)
    {
        Action<string?>? handler;
        lock (Gate)
        {
            handler = _handler;
            if (handler is null)
            {
                Pending.Enqueue(path);
                return;
            }
        }

        handler(path);
    }

    private static bool SendToRunningInstance(string? filePath)
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                AppIdentity.SingleInstancePipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

            client.Connect(1500);

            using var timeoutCts = new CancellationTokenSource(IoTimeout);

            using (var reader = new StreamReader(client, Utf8NoBom, leaveOpen: true))
            {
                string? pidLine = reader.ReadLineAsync(timeoutCts.Token).AsTask().GetAwaiter().GetResult();
                if (uint.TryParse(pidLine, NumberStyles.None, CultureInfo.InvariantCulture, out uint serverPid) &&
                    serverPid > 0)
                {
                    _ = WindowNativeMethods.AllowSetForegroundWindow(serverPid);
                }
            }

            using (var writer = new StreamWriter(client, Utf8NoBom, leaveOpen: true) { AutoFlush = false })
            {
                writer.WriteLineAsync((filePath ?? string.Empty).AsMemory(), timeoutCts.Token).GetAwaiter().GetResult();
                writer.FlushAsync(timeoutCts.Token).GetAwaiter().GetResult();
            }

            return true;
        }
        catch (Exception ex)
        {
            // Running instance may be exiting or unresponsive; allow starting a fresh instance.
            AppLog.Warn(LogLayer.Platform, nameof(SingleInstanceGate), "IPC handoff failed; launching normally", ex);
            return false;
        }
    }
}

