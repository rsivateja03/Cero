using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.App.State;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Platform;

namespace Cero.App.Controllers;

/// <summary>Owns play/pause state sync, dynamic seek step, prev/next button state, and playback wake lock.</summary>
public sealed class TransportController : IDisposable
{
    private readonly IMediaEngine _engine;
    private readonly PlayerSession _session;
    private readonly PreferencesStore _preferencesStore;
    private readonly DisplayServices _displayServices;
    private readonly DispatcherQueue _dispatcher;
    private readonly ContentControl _playPauseIconHost;
    private readonly Button _previousButton;
    private readonly Button _nextButton;
    private readonly ToastController _toast;
    private readonly OsdController _osd;
    private readonly CursorController _cursor;

    private IconStyleMode _iconStyle = IconStyleMode.Outlined;
    private bool _disposed;

    public TransportController(
        IMediaEngine engine,
        PlayerSession session,
        PreferencesStore preferencesStore,
        DisplayServices displayServices,
        DispatcherQueue dispatcher,
        ContentControl playPauseIconHost,
        Button previousButton,
        Button nextButton,
        ToastController toast,
        OsdController osd,
        CursorController cursor)
    {
        _engine = engine;
        _session = session;
        _preferencesStore = preferencesStore;
        _displayServices = displayServices;
        _dispatcher = dispatcher;
        _playPauseIconHost = playPauseIconHost;
        _previousButton = previousButton;
        _nextButton = nextButton;
        _toast = toast;
        _osd = osd;
        _cursor = cursor;

        _engine.PauseChanged += OnEnginePauseChanged;
        _session.StateChanged += UpdateNavigationButtons;

        UpdatePlayPauseUi();
        UpdateNavigationButtons();
    }

    public void SetIconStyle(IconStyleMode style)
    {
        _iconStyle = style;
        UpdatePlayPauseUi();
    }

    public void TogglePlayPause()
    {
        if (_disposed || !_session.HasMedia)
            return;

        SetPaused(!_session.IsPaused);
    }

    public void SetPaused(bool paused)
    {
        if (_disposed || !_session.HasMedia)
            return;

        bool wasScrubPaused = _session.IsScrubPaused;
        _session.IsScrubPaused = false;
        _engine.SetPaused(paused);

        // libmpv may already be paused from scrubbing and suppress a duplicate PauseChanged(true).
        if (wasScrubPaused)
            ApplyPauseState(paused);
    }

    public void SeekRelative(int direction) => SeekSteps(direction < 0 ? -1 : 1);

    public void SeekSteps(int steps)
    {
        if (_disposed || !_session.HasMedia || steps == 0)
            return;

        int delta = steps * _preferencesStore.Current.SeekStepSeconds;
        _engine.Seek(delta, "relative");

        if (_preferencesStore.Current.SeekFeedback == SeekFeedbackMode.Controls)
        {
            _osd.Reveal();
        }
        else
        {
            double duration = _session.DurationSeconds;
            double target = duration > 0
                ? Math.Clamp(_session.PositionSeconds + delta, 0, duration)
                : Math.Max(0, _session.PositionSeconds + delta);
            string message = duration > 0
                ? $"{TimeFormatter.Format(target)} / {TimeFormatter.Format(duration)}"
                : TimeFormatter.Format(target);
            _toast.Show(message, icon: delta > 0 ? AppIconId.SeekForward : AppIconId.SeekBack);
        }
    }

    public void ReleaseAwakeLock()
    {
        if (!_disposed)
            _displayServices.SetAwakeLock(false);
    }

    public void UpdateNavigationButtons()
    {
        _previousButton.IsEnabled = _session.CanPrevious;
        _nextButton.IsEnabled = _session.CanNext;
    }

    private void OnEnginePauseChanged(bool isPaused)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            if (_session.IsScrubPaused)
            {
                if (!isPaused && !_session.IsScrubbing)
                    _session.IsScrubPaused = false;
                return;
            }

            ApplyPauseState(isPaused);
        });
    }

    private void ApplyPauseState(bool isPaused)
    {
        _session.IsPaused = isPaused;
        UpdatePlayPauseUi();
        _displayServices.SetAwakeLock(_session.HasMedia && !isPaused);
        _session.NotifyChanged();

        if (_session.HasMedia)
        {
            if (isPaused && _preferencesStore.Current.KeepOsdOnPause)
                _osd.Reveal();
            else
                _osd.Refresh();

            _cursor.Refresh();
        }
    }

    private void UpdatePlayPauseUi()
    {
        AppIcons.Apply(_playPauseIconHost, _session.IsPaused ? AppIconId.Play : AppIconId.Pause, _iconStyle);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _engine.PauseChanged -= OnEnginePauseChanged;
        _session.StateChanged -= UpdateNavigationButtons;
        _displayServices.SetAwakeLock(false);
    }
}

