using System.Security.Cryptography;
using System.Text;
using Cero.Core.Diagnostics;

namespace Cero.Core.Persistence;

/// <summary>Named cross-process mutex and brief IOException retry helper for shared persistence files.</summary>
internal static class CrossProcessFileLock
{
    private const int MaxIoAttempts = 4;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(35);
    private static readonly TimeSpan MutexTimeout = TimeSpan.FromSeconds(2);

    public static T Run<T>(string filePath, Func<T> action)
    {
        string fullPath = Path.GetFullPath(filePath).ToUpperInvariant();
        string mutexName = $"Local\\Cero.File.{ComputeHash(fullPath)}";

        Mutex? mutex = null;
        bool acquired = false;
        try
        {
            try
            {
                mutex = new Mutex(initiallyOwned: false, mutexName);
                try
                {
                    acquired = mutex.WaitOne(MutexTimeout);
                }
                catch (AbandonedMutexException ex)
                {
                    acquired = true;
                    AppLog.Warn(LogLayer.Core, nameof(CrossProcessFileLock), $"Recovered abandoned file mutex for '{filePath}'", ex);
                }

                if (!acquired)
                    AppLog.Warn(LogLayer.Core, nameof(CrossProcessFileLock), $"Timed out waiting for file mutex on '{filePath}'; continuing without lock.");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
            {
                AppLog.Warn(LogLayer.Core, nameof(CrossProcessFileLock), $"Could not open file mutex for '{filePath}'; continuing without lock", ex);
            }

            return action();
        }
        finally
        {
            if (acquired && mutex is not null)
            {
                try
                {
                    mutex.ReleaseMutex();
                }
                catch (ApplicationException ex)
                {
                    AppLog.Warn(LogLayer.Core, nameof(CrossProcessFileLock), $"ReleaseMutex failed for '{filePath}'", ex);
                }
            }

            mutex?.Dispose();
        }
    }

    public static string? ReadAllTextWithRetry(string path)
    {
        for (int attempt = 1; attempt <= MaxIoAttempts; attempt++)
        {
            if (!File.Exists(path))
                return null;

            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException) when (attempt < MaxIoAttempts)
            {
                Thread.Sleep(RetryDelay);
            }
        }

        return null;
    }

    public static void WriteAllTextWithRetry(string path, string contents)
    {
        for (int attempt = 1; attempt <= MaxIoAttempts; attempt++)
        {
            try
            {
                AtomicFile.WriteAllText(path, contents);
                return;
            }
            catch (IOException) when (attempt < MaxIoAttempts)
            {
                Thread.Sleep(RetryDelay);
            }
        }
    }

    private static string ComputeHash(string value)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(hash.AsSpan(0, 8));
    }
}

