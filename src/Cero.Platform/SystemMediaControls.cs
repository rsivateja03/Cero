using System.Runtime.InteropServices;
using Cero.Core.Diagnostics;
using Cero.Native.Win32;
using Windows.Media;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using WinRT;

namespace Cero.Platform;

/// <summary>WinRT System Media Transport Controls wrapper with async sidecar/shell thumbnail loading.</summary>
public sealed class SystemMediaControls : IDisposable
{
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
            string? coverPath = await Task.Run(() => FindSidecarCover(videoPath)).ConfigureAwait(false);
            if (!IsVersionCurrent(version))
                return;

            RandomAccessStreamReference? reference = null;

            if (coverPath is not null)
            {
                StorageFile coverFile = await StorageFile.GetFileFromPathAsync(coverPath);
                if (!IsVersionCurrent(version))
                    return;

                reference = RandomAccessStreamReference.CreateFromFile(coverFile);
            }
            else
            {
                StorageFile videoFile = await StorageFile.GetFileFromPathAsync(videoPath);
                StorageItemThumbnail thumb = await videoFile.GetThumbnailAsync(
                    ThumbnailMode.SingleItem,
                    512,
                    ThumbnailOptions.ResizeThumbnail);

                if (!IsVersionCurrent(version))
                {
                    thumb.Dispose();
                    return;
                }

                if (thumb is { Type: ThumbnailType.Image, Size: > 0 })
                {
                    thumb.Seek(0);
                    newStream = thumb;
                    reference = RandomAccessStreamReference.CreateFromStream(thumb);
                }
                else
                {
                    thumb.Dispose();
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
