using Microsoft.UI.Xaml;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.App.State;
using Cero.Core.Diagnostics;
using Cero.Core.Playback;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Cero.App.Controllers;

/// <summary>Handles drag-over and drop for video files, folders (top-level playlist), external subtitles, and external audio tracks.</summary>
public sealed class DropController
{
    private readonly IMediaEngine _engine;
    private readonly PlayerSession _session;
    private readonly PlaylistController _playlist;
    private readonly ToastController _toast;
    private readonly Func<bool>? _isDisposed;

    public DropController(
        IMediaEngine engine,
        PlayerSession session,
        PlaylistController playlist,
        ToastController toast,
        Func<bool>? isDisposed = null)
    {
        _engine = engine;
        _session = session;
        _playlist = playlist;
        _toast = toast;
        _isDisposed = isDisposed;
    }

    public void HandleDragOver(DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            return;

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Open in Cero";
        e.DragUIOverride.IsGlyphVisible = false;
    }

    public async Task HandleDropAsync(DragEventArgs e)
    {
        DragOperationDeferral? deferral = null;
        try
        {
            deferral = e.GetDeferral();
            if (!e.DataView.Contains(StandardDataFormats.StorageItems))
                return;

            IReadOnlyList<IStorageItem> items = await e.DataView.GetStorageItemsAsync();
            if ((_isDisposed?.Invoke() ?? false) || items.Count == 0)
                return;

            if (items[0] is StorageFolder folder)
            {
                _playlist.LoadFolder(folder.Path);
                return;
            }

            if (items[0] is not StorageFile file || string.IsNullOrWhiteSpace(file.Path))
                return;

            if (MediaFileClassifier.IsSubtitle(file.Path))
            {
                if (!_session.HasMedia)
                {
                    _toast.Show("Open a video before adding subtitles");
                    return;
                }

                _engine.AddSubtitle(file.Path);
                _toast.Show($"Subtitle: {Path.GetFileName(file.Path)}", icon: AppIconId.Subtitles);
            }
            else if (MediaFileClassifier.IsAudio(file.Path))
            {
                if (!_session.HasMedia)
                {
                    _toast.Show("Open a video before adding audio");
                    return;
                }

                _engine.AddAudio(file.Path);
                _toast.Show($"Audio: {Path.GetFileName(file.Path)}", icon: AppIconId.Audio);
            }
            else if (MediaFileClassifier.IsVideo(file.Path))
            {
                _playlist.LoadVideo(file.Path);
            }
            else
            {
                _toast.Show("Unsupported file type");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(DropController), "Drop handling failed", ex);
            _toast.Show("Could not open dropped file");
        }
        finally
        {
            deferral?.Complete();
        }
    }
}

