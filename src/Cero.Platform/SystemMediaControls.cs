using System.Runtime.InteropServices;
using Cero.Core.Diagnostics;
using Cero.Native.Win32;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Storage.Streams;
using WinRT;

namespace Cero.Platform;

/// <summary>WinRT System Media Transport Controls wrapper with debounced sidecar/Shell thumbnail loading.</summary>
public sealed class SystemMediaControls : IDisposable
{
    private const int ThumbnailDebounceMs = 350;
    private const int ThumbnailMaxSizePx = 512;
    private const long MaxCoverFileBytes = 16L * 1024 * 1024;

    private static readonly string[] CoverNames =
    [
        "cover.jpg", "cover.jpeg", "cover.png",
        "poster.jpg", "poster.jpeg", "poster.png",
        "folder.jpg", "folder.jpeg", "folder.png"
    ];

    private readonly SystemMediaTransportControls? _smtc;
    private readonly Lock _stateGate = new();
    private IRandomAccessStream? _activeThumbnail;
    private int _version;
    private bool _disposed;

    public event Action? PlayRequested;
    public event Action? PauseRequested;
    public event Action? PreviousRequested;
    public event Action? NextRequested;

    public SystemMediaControls(IntPtr ownerHwnd)
    {
        IntPtr abiPtr = IntPtr.Zero;
        try
        {
            if (!SmtcNative.TryGetForWindow(ownerHwnd, out abiPtr, out string? failureReason))
            {
                AppLog.Warn(LogLayer.Platform, nameof(SystemMediaControls), $"System media controls unavailable: {failureReason}");
                return;
            }

            _smtc = MarshalInspectable<SystemMediaTransportControls>.FromAbi(abiPtr);
            _smtc.IsEnabled = false;
            _smtc.IsPlayEnabled = false;
            _smtc.IsPauseEnabled = false;
            _smtc.IsStopEnabled = false;
            _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            _smtc.ButtonPressed += OnButtonPressed;
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(SystemMediaControls), "System media controls unavailable on this system", ex);
        }
        finally
        {
            if (abiPtr != IntPtr.Zero)
                Marshal.Release(abiPtr);
        }
    }

    public void UpdatePlaybackState(bool hasMedia, bool isPaused)
    {
        lock (_stateGate)
        {
            if (_smtc is null || _disposed)
                return;

            _smtc.IsEnabled = hasMedia;
            _smtc.IsPlayEnabled = hasMedia;
            _smtc.IsPauseEnabled = hasMedia;
            _smtc.IsStopEnabled = hasMedia;
            _smtc.PlaybackStatus = !hasMedia
                ? MediaPlaybackStatus.Closed
                : isPaused ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Playing;
        }
    }

    public void UpdateNavigation(bool canPrevious, bool canNext)
    {
        lock (_stateGate)
        {
            if (_smtc is null || _disposed)
                return;

            _smtc.IsPreviousEnabled = canPrevious;
            _smtc.IsNextEnabled = canNext;
        }
    }

    public void ClearMetadata()
    {
        IRandomAccessStream? previous;
        lock (_stateGate)
        {
            if (_smtc is null || _disposed)
                return;

            _version++;
            SystemMediaTransportControlsDisplayUpdater updater = _smtc.DisplayUpdater;
            updater.ClearAll();
            updater.Type = MediaPlaybackType.Video;
            updater.Update();

            _smtc.IsEnabled = false;
            _smtc.IsPlayEnabled = false;
            _smtc.IsPauseEnabled = false;
            _smtc.IsStopEnabled = false;
            _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            previous = _activeThumbnail;
            _activeThumbnail = null;
        }

        previous?.Dispose();
    }

    public void UpdateMetadata(string title, string videoPath)
    {
        int version;
        IRandomAccessStream? previous;
        lock (_stateGate)
        {
            if (_smtc is null || _disposed)
                return;

            version = ++_version;
            SystemMediaTransportControlsDisplayUpdater updater = _smtc.DisplayUpdater;
            updater.Type = MediaPlaybackType.Video;
            updater.VideoProperties.Title = title;
            updater.Thumbnail = null;
            updater.Update();

            previous = _activeThumbnail;
            _activeThumbnail = null;
        }

        previous?.Dispose();
        _ = ApplyThumbnailAsync(videoPath, version);
    }

    private async Task ApplyThumbnailAsync(string videoPath, int version)
    {
        IRandomAccessStream? newStream = null;
        bool transferredOwnership = false;

        try
        {
            await Task.Delay(ThumbnailDebounceMs).ConfigureAwait(false);
            if (!IsVersionCurrent(version))
                return;

            string? coverPath = await Task.Run(() => FindSidecarCover(videoPath)).ConfigureAwait(false);
            if (!IsVersionCurrent(version))
                return;

            RandomAccessStreamReference? reference = null;

            if (coverPath is not null)
            {
                byte[]? coverBytes = await ReadFileBoundedAsync(coverPath, MaxCoverFileBytes).ConfigureAwait(false);
                if (coverBytes is null || !IsVersionCurrent(version))
                    return;

                var memStream = new InMemoryRandomAccessStream();
                try
                {
                    using (var writer = new DataWriter(memStream))
                    {
                        writer.WriteBytes(coverBytes);
                        await writer.StoreAsync();
                        await writer.FlushAsync();
                        _ = writer.DetachStream();
                    }

                    if (!IsVersionCurrent(version))
                    {
                        memStream.Dispose();
                        return;
                    }

                    memStream.Seek(0);
                    newStream = memStream;
                    reference = RandomAccessStreamReference.CreateFromStream(memStream);
                }
                catch
                {
                    memStream.Dispose();
                    throw;
                }
            }
            else
            {
                var extracted = await Task.Run(() => ExtractShellThumbnailPixels(videoPath)).ConfigureAwait(false);
                if (!IsVersionCurrent(version) || extracted is not var (pixels, width, height))
                    return;

                var memStream = new InMemoryRandomAccessStream();
                try
                {
                    BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, memStream);
                    encoder.SetPixelData(
                        BitmapPixelFormat.Bgra8,
                        BitmapAlphaMode.Ignore,
                        (uint)width,
                        (uint)height,
                        96,
                        96,
                        pixels);
                    await encoder.FlushAsync();

                    if (!IsVersionCurrent(version))
                    {
                        memStream.Dispose();
                        return;
                    }

                    memStream.Seek(0);
                    newStream = memStream;
                    reference = RandomAccessStreamReference.CreateFromStream(memStream);
                }
                catch
                {
                    memStream.Dispose();
                    throw;
                }
            }

            if (reference is null)
                return;

            // Update SMTC under _stateGate before disposing the previous stream so the shell never reads a closed reference.
            IRandomAccessStream? previous = null;
            lock (_stateGate)
            {
                if (_smtc is null || _disposed || version != _version)
                    return;

                SystemMediaTransportControlsDisplayUpdater updater = _smtc.DisplayUpdater;
                updater.Thumbnail = reference;
                updater.Update();

                previous = _activeThumbnail;
                _activeThumbnail = newStream;
                transferredOwnership = true;
            }

            previous?.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(SystemMediaControls), $"System media thumbnail failed: {ex.Message}", ex);
        }
        finally
        {
            if (!transferredOwnership)
                newStream?.Dispose();
        }
    }

    private static (byte[] Pixels, int Width, int Height)? ExtractShellThumbnailPixels(string videoPath)
    {
        if (!ShellNative.TryGetThumbnailBitmap(videoPath, ThumbnailMaxSizePx, out IntPtr hBitmap))
            return null;

        try
        {
            return GdiNative.TryExtractBgraPixels(hBitmap, out byte[] pixels, out int width, out int height)
                ? (pixels, width, height)
                : null;
        }
        finally
        {
            _ = GdiNative.DeleteObject(hBitmap);
        }
    }

    private static async Task<byte[]?> ReadFileBoundedAsync(string path, long maxBytes)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            using var ms = new MemoryStream();
            byte[] buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await fs.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > maxBytes)
                    return null;

                ms.Write(buffer, 0, read);
            }

            return ms.ToArray();
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private bool IsVersionCurrent(int version)
    {
        lock (_stateGate)
        {
            return !_disposed && _smtc is not null && version == _version;
        }
    }

    private static string? FindSidecarCover(string videoPath)
    {
        try
        {
            string? directory = Path.GetDirectoryName(videoPath);
            if (string.IsNullOrEmpty(directory))
                return null;

            string baseName = Path.GetFileNameWithoutExtension(videoPath);
            string[] preferred =
            [
                $"{baseName}.jpg",
                $"{baseName}.jpeg",
                $"{baseName}.png"
            ];

            foreach (string name in preferred.Concat(CoverNames))
            {
                string fullPath = Path.Combine(directory, name);
                if (File.Exists(fullPath))
                    return fullPath;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Warn(LogLayer.Platform, nameof(SystemMediaControls), "Sidecar cover lookup failed", ex);
        }

        return null;
    }

    private void OnButtonPressed(
        SystemMediaTransportControls sender,
        SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        lock (_stateGate)
        {
            if (_disposed)
                return;
        }

        switch (args.Button)
        {
            case SystemMediaTransportControlsButton.Play:
                PlayRequested?.Invoke();
                break;
            case SystemMediaTransportControlsButton.Pause:
            case SystemMediaTransportControlsButton.Stop:
                PauseRequested?.Invoke();
                break;
            case SystemMediaTransportControlsButton.Previous:
                PreviousRequested?.Invoke();
                break;
            case SystemMediaTransportControlsButton.Next:
                NextRequested?.Invoke();
                break;
        }
    }

    public void Dispose()
    {
        IRandomAccessStream? previous;
        SystemMediaTransportControls? smtc;

        lock (_stateGate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _version++;
            smtc = _smtc;
            previous = _activeThumbnail;
            _activeThumbnail = null;
        }

        if (smtc is not null)
        {
            smtc.ButtonPressed -= OnButtonPressed;
            smtc.IsEnabled = false;
        }

        previous?.Dispose();
    }
}
