using Microsoft.UI.Dispatching;
using Cero.App.State;
using Cero.Platform;

namespace Cero.App.Controllers;

/// <summary>Bridges PlayerSession and PlaylistController to Platform.SystemMediaControls (SMTC).</summary>
public sealed class SystemMediaCoordinator : IDisposable
{
    private readonly SystemMediaControls _controls;
    private readonly PlayerSession _session;
    private readonly TransportController _transport;
    private readonly PlaylistController _playlist;
    private readonly DispatcherQueue _dispatcher;

    private string? _lastMetadataPath;
    private bool _disposed;

    public SystemMediaCoordinator(
        SystemMediaControls controls,
        PlayerSession session,
        TransportController transport,
        PlaylistController playlist,
        DispatcherQueue dispatcher)
    {
        _controls = controls;
        _session = session;
        _transport = transport;
        _playlist = playlist;
        _dispatcher = dispatcher;

        _controls.PlayRequested += OnPlayRequested;
        _controls.PauseRequested += OnPauseRequested;
        _controls.PreviousRequested += OnPreviousRequested;
        _controls.NextRequested += OnNextRequested;

        _session.StateChanged += SyncState;
    }

    public void SyncState()
    {
        if (_disposed)
            return;

        _controls.UpdatePlaybackState(_session.HasMedia, _session.IsPaused);
        _controls.UpdateNavigation(_session.CanPrevious, _session.CanNext);

        if (!_session.HasMedia || string.IsNullOrWhiteSpace(_session.CurrentPath))
        {
            if (_lastMetadataPath is not null)
            {
                _lastMetadataPath = null;
                _controls.ClearMetadata();
            }

            return;
        }

        if (!string.Equals(_lastMetadataPath, _session.CurrentPath, StringComparison.OrdinalIgnoreCase))
        {
            _lastMetadataPath = _session.CurrentPath;
            string title = Path.GetFileNameWithoutExtension(_session.CurrentPath);
            _controls.UpdateMetadata(title, _session.CurrentPath);
        }
    }

    private void OnPlayRequested() => _dispatcher.TryEnqueue(() => { if (!_disposed) _transport.SetPaused(false); });
    private void OnPauseRequested() => _dispatcher.TryEnqueue(() => { if (!_disposed) _transport.SetPaused(true); });
    private void OnPreviousRequested() => _dispatcher.TryEnqueue(() => { if (!_disposed) _playlist.PlayPrevious(); });
    private void OnNextRequested() => _dispatcher.TryEnqueue(() => { if (!_disposed) _playlist.PlayNext(); });

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _controls.PlayRequested -= OnPlayRequested;
        _controls.PauseRequested -= OnPauseRequested;
        _controls.PreviousRequested -= OnPreviousRequested;
        _controls.NextRequested -= OnNextRequested;
        _session.StateChanged -= SyncState;
    }
}

