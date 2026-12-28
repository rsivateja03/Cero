using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Cero.App.Engine;
using Cero.App.State;
using Cero.Core.Playback;
using Windows.Foundation;

namespace Cero.App.Controllers;

/// <summary>Owns timeline slider, timestamps, mpv-aligned seeking with coalesced keyframe drag-pause, and hover/drag preview pill.</summary>
public sealed class TimelineController : IDisposable
{
    private const string SeekAbsolute = "absolute";
    private const string SeekAbsoluteKeyframes = "absolute+keyframes";
    private static readonly TimeSpan SeekInFlightTimeout = TimeSpan.FromMilliseconds(500);
    private const double DragThresholdDip = 4.0;
    private const double SameSeekEpsilonSeconds = 0.001;
    private const double SliderThumbInsetDip = 9.0;
    private const double PreviewHorizontalMarginDip = 8.0;
    private const double PreviewGapDip = 8.0;

    private readonly IMediaEngine _engine;
    private readonly PlayerSession _session;
    private readonly DispatcherQueue _dispatcher;
    private readonly FrameworkElement _rootContainer;
    private readonly Slider _slider;
    private readonly TextBlock _elapsedText;
    private readonly TextBlock _durationText;
    private readonly Border _previewCard;
    private readonly TranslateTransform _previewTransform;
    private readonly TextBlock _previewChapterText;
    private readonly TextBlock _previewTimeText;
    private readonly OsdController _osd;
    private readonly Action _restoreFocus;

    private readonly PointerEventHandler _pressedHandler;
    private readonly PointerEventHandler _releasedHandler;
    private readonly PointerEventHandler _captureLostHandler;
    private readonly PointerEventHandler _movedHandler;
    private readonly PointerEventHandler _exitedHandler;

    private IReadOnlyList<ChapterItem> _chapters = [];
    private int _lastElapsedWholeSeconds = -1;
    private int _lastMeasureTextLen = -1;
    private string _lastMeasureChapterTitle = string.Empty;
    private double _cachedCardWidth;
    private double _cachedCardHeight;
    private bool _isUpdatingFromEngine;
    private bool _isScrubbing;
    private bool _hasDragged;
    private bool _scrubPausedEngine;
    private double _pressPointerX;
    private bool _seekInFlight;
    private DateTimeOffset _lastSeekSentUtc = DateTimeOffset.MinValue;
    private double? _pendingSeekTarget;
    private double? _lastDispatchedSeekTarget;
    private string? _lastDispatchedSeekMode;
    private bool _disposed;

    public TimelineController(
        IMediaEngine engine,
        PlayerSession session,
        DispatcherQueue dispatcher,
        FrameworkElement rootContainer,
        Slider slider,
        TextBlock elapsedText,
        TextBlock durationText,
        Border previewCard,
        TranslateTransform previewTransform,
        TextBlock previewChapterText,
        TextBlock previewTimeText,
        OsdController osd,
        Action restoreFocus)
    {
        _engine = engine;
        _session = session;
        _dispatcher = dispatcher;
        _rootContainer = rootContainer;
        _slider = slider;
        _elapsedText = elapsedText;
        _durationText = durationText;
        _previewCard = previewCard;
        _previewTransform = previewTransform;
        _previewChapterText = previewChapterText;
        _previewTimeText = previewTimeText;
        _osd = osd;
        _restoreFocus = restoreFocus;

        _pressedHandler = OnSliderPointerPressed;
        _releasedHandler = OnSliderPointerReleased;
        _captureLostHandler = OnSliderPointerReleased;
        _movedHandler = OnSliderPointerMoved;
        _exitedHandler = OnSliderPointerExited;

        _slider.AddHandler(UIElement.PointerPressedEvent, _pressedHandler, handledEventsToo: true);
        _slider.AddHandler(UIElement.PointerReleasedEvent, _releasedHandler, handledEventsToo: true);
        _slider.AddHandler(UIElement.PointerCaptureLostEvent, _captureLostHandler, handledEventsToo: true);
        _slider.AddHandler(UIElement.PointerMovedEvent, _movedHandler, handledEventsToo: true);
        _slider.AddHandler(UIElement.PointerExitedEvent, _exitedHandler, handledEventsToo: true);
        _slider.ValueChanged += OnSliderValueChanged;

        _engine.TimePosChanged += OnEngineTimePosChanged;
        _engine.DurationChanged += OnEngineDurationChanged;
        _engine.ChaptersChanged += OnEngineChaptersChanged;
        _engine.PlaybackRestarted += OnEnginePlaybackRestarted;
        _engine.FileLoaded += OnEngineFileLoaded;
        _engine.FileEnded += OnEngineFileEnded;
        _osd.VisibilityChanged += OnOsdVisibilityChanged;
    }

    public void HidePreview() => _previewCard.Visibility = Visibility.Collapsed;

    public void Reset()
    {
        ClearSeekAndScrubState();
        _chapters = [];
        _lastElapsedWholeSeconds = -1;
        _osd.SetScrubbing(false);
        HidePreview();

        _isUpdatingFromEngine = true;
        try
        {
            _slider.Maximum = 1;
            _slider.Value = 0;
            _elapsedText.Text = "00:00";
            _durationText.Text = "00:00";
        }
        finally
        {
            _isUpdatingFromEngine = false;
        }
    }

    private void OnEngineFileLoaded()
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            // Keep _chapters populated here because libmpv emits ChaptersChanged before FileLoaded.
            ClearSeekAndScrubState();
            _osd.SetScrubbing(false);
            HidePreview();
        });
    }

    private void OnEngineFileEnded()
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            ClearSeekAndScrubState();
            _chapters = [];
            _osd.SetScrubbing(false);
            HidePreview();
        });
    }

    private void OnEngineChaptersChanged(long _, IReadOnlyList<ChapterItem> chapters)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            _chapters = chapters;
        });
    }

    private void ClearSeekAndScrubState()
    {
        _isScrubbing = false;
        _hasDragged = false;
        _scrubPausedEngine = false;
        _session.IsScrubbing = false;
        _session.IsScrubPaused = false;
        _seekInFlight = false;
        _pendingSeekTarget = null;
        _lastDispatchedSeekTarget = null;
        _lastDispatchedSeekMode = null;
    }

    private bool IsSeekInFlightActive() =>
        _seekInFlight && DateTimeOffset.UtcNow - _lastSeekSentUtc < SeekInFlightTimeout;

    private bool IsSameSeek(double target, string mode) =>
        _lastDispatchedSeekTarget is double lastTarget &&
        string.Equals(_lastDispatchedSeekMode, mode, StringComparison.Ordinal) &&
        Math.Abs(lastTarget - target) <= SameSeekEpsilonSeconds;

    private void SendSeek(double target, string mode)
    {
        _seekInFlight = true;
        _lastSeekSentUtc = DateTimeOffset.UtcNow;
        _lastDispatchedSeekTarget = target;
        _lastDispatchedSeekMode = mode;
        _engine.Seek(target, mode);
    }

    private void OnEnginePlaybackRestarted()
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            _seekInFlight = false;
            if (_isScrubbing && _hasDragged && _session.HasMedia && _pendingSeekTarget is double pending)
            {
                _pendingSeekTarget = null;
                if (!IsSameSeek(pending, SeekAbsoluteKeyframes))
                    SendSeek(pending, SeekAbsoluteKeyframes);
            }
        });
    }

    private void OnOsdVisibilityChanged(bool isVisible)
    {
        if (isVisible && !_isScrubbing && !IsSeekInFlightActive() && !_disposed)
            ApplyDisplayedPosition(_session.PositionSeconds, forceFormat: true);
    }

    private void OnEngineTimePosChanged(double positionSeconds)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            _session.PositionSeconds = positionSeconds;
            if (_isScrubbing || IsSeekInFlightActive() || !_osd.IsVisible)
                return;

            ApplyDisplayedPosition(positionSeconds, forceFormat: false);
        });
    }

    private void ApplyDisplayedPosition(double positionSeconds, bool forceFormat)
    {
        _isUpdatingFromEngine = true;
        try
        {
            if (positionSeconds <= _slider.Maximum)
                _slider.Value = Math.Max(0, positionSeconds);

            int wholeSeconds = double.IsFinite(positionSeconds) && positionSeconds > 0 ? (int)positionSeconds : 0;
            if (forceFormat || wholeSeconds != _lastElapsedWholeSeconds)
            {
                _lastElapsedWholeSeconds = wholeSeconds;
                _elapsedText.Text = TimeFormatter.Format(positionSeconds);
            }
        }
        finally
        {
            _isUpdatingFromEngine = false;
        }
    }

    private void OnEngineDurationChanged(double durationSeconds)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed || !double.IsFinite(durationSeconds) || durationSeconds <= 0)
                return;

            _session.DurationSeconds = durationSeconds;

            _isUpdatingFromEngine = true;
            try
            {
                _slider.Maximum = durationSeconds;
                _durationText.Text = TimeFormatter.Format(durationSeconds);
            }
            finally
            {
                _isUpdatingFromEngine = false;
            }
        });
    }

    private void OnSliderPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_session.HasMedia)
            return;

        _isScrubbing = true;
        _hasDragged = false;
        _scrubPausedEngine = false;
        _pressPointerX = e.GetCurrentPoint(_slider).Position.X;
        _pendingSeekTarget = null;
        _session.IsScrubbing = true;
        _osd.SetScrubbing(true);
        ShowDragTimePreview(_slider.Value);
    }

    private void OnSliderPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubbing)
            return;

        _isScrubbing = false;
        _hasDragged = false;
        _session.IsScrubbing = false;
        _pendingSeekTarget = null;
        _osd.SetScrubbing(false);
        HidePreview();

        if (_session.HasMedia)
        {
            double target = _slider.Value;
            // Plain "absolute" delegates exact vs keyframe directly to libmpv's hr-seek option (no / absolute / yes).
            if (!IsSameSeek(target, SeekAbsolute))
                SendSeek(target, SeekAbsolute);
        }

        _lastDispatchedSeekTarget = null;
        _lastDispatchedSeekMode = null;

        if (_scrubPausedEngine)
        {
            _scrubPausedEngine = false;
            if (_session.IsScrubPaused)
                _engine.SetPaused(false);
        }

        _restoreFocus();
    }

    private void OnSliderPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_disposed || !_session.HasMedia)
            return;

        double pointerX = e.GetCurrentPoint(_slider).Position.X;
        if (_isScrubbing)
        {
            if (!_hasDragged && Math.Abs(pointerX - _pressPointerX) >= DragThresholdDip)
            {
                _hasDragged = true;
                if (!_session.IsPaused)
                {
                    _scrubPausedEngine = true;
                    _session.IsScrubPaused = true;
                    _engine.SetPaused(true);
                }
            }
            return;
        }

        double duration = _session.DurationSeconds;
        if (duration <= 0 || _slider.ActualWidth <= 0)
            return;

        double usableWidth = Math.Max(1.0, _slider.ActualWidth - (SliderThumbInsetDip * 2.0));
        double fraction = Math.Clamp((pointerX - SliderThumbInsetDip) / usableWidth, 0.0, 1.0);
        ShowTimePreview(fraction, fraction * duration);
    }

    private void OnSliderPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!_isScrubbing)
            HidePreview();
    }

    private void OnSliderValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isUpdatingFromEngine || !_session.HasMedia)
            return;

        _elapsedText.Text = TimeFormatter.Format(e.NewValue);
        _lastElapsedWholeSeconds = double.IsFinite(e.NewValue) && e.NewValue > 0 ? (int)e.NewValue : 0;

        if (_isScrubbing)
        {
            ShowDragTimePreview(e.NewValue);

            if (_hasDragged)
            {
                if (IsSameSeek(e.NewValue, SeekAbsoluteKeyframes))
                    return;

                if (IsSeekInFlightActive())
                    _pendingSeekTarget = e.NewValue;
                else
                    SendSeek(e.NewValue, SeekAbsoluteKeyframes);
            }

            // Defer seeking until either DragThresholdDip is crossed (live keyframe scrub) or PointerReleased (single click).
            return;
        }

        if (!IsSameSeek(e.NewValue, SeekAbsolute))
            SendSeek(e.NewValue, SeekAbsolute);
    }

    private void ShowDragTimePreview(double seconds)
    {
        double max = _slider.Maximum > 0 ? _slider.Maximum : 1.0;
        ShowTimePreview(Math.Clamp(seconds / max, 0.0, 1.0), seconds);
    }

    private void ShowTimePreview(double fraction, double seconds)
    {
        string text = TimeFormatter.Format(seconds);
        string chapterTitle = ChapterListParser.FindTitleAt(_chapters, seconds) ?? string.Empty;

        _previewTimeText.Text = text;
        if (chapterTitle.Length > 0)
        {
            _previewChapterText.Text = chapterTitle;
            _previewChapterText.Visibility = Visibility.Visible;
        }
        else
        {
            _previewChapterText.Text = string.Empty;
            _previewChapterText.Visibility = Visibility.Collapsed;
        }

        _previewCard.Visibility = Visibility.Visible;

        if (_lastMeasureTextLen != text.Length ||
            !string.Equals(_lastMeasureChapterTitle, chapterTitle, StringComparison.Ordinal) ||
            _cachedCardWidth <= 0)
        {
            _previewCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _cachedCardWidth = _previewCard.DesiredSize.Width;
            _cachedCardHeight = _previewCard.DesiredSize.Height;
            _lastMeasureTextLen = text.Length;
            _lastMeasureChapterTitle = chapterTitle;
        }

        if (_slider.ActualWidth <= 0 || _rootContainer.ActualWidth <= 0)
            return;

        Point sliderOrigin = _slider.TransformToVisual(_rootContainer).TransformPoint(new Point(0, 0));
        double usableWidth = Math.Max(1.0, _slider.ActualWidth - (SliderThumbInsetDip * 2.0));
        double anchorX = sliderOrigin.X + SliderThumbInsetDip + (Math.Clamp(fraction, 0.0, 1.0) * usableWidth);

        double maxX = Math.Max(PreviewHorizontalMarginDip, _rootContainer.ActualWidth - _cachedCardWidth - PreviewHorizontalMarginDip);
        _previewTransform.X = Math.Clamp(anchorX - (_cachedCardWidth / 2.0), PreviewHorizontalMarginDip, maxX);
        _previewTransform.Y = Math.Max(PreviewHorizontalMarginDip, sliderOrigin.Y - _cachedCardHeight - PreviewGapDip);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ClearSeekAndScrubState();
        _engine.TimePosChanged -= OnEngineTimePosChanged;
        _engine.DurationChanged -= OnEngineDurationChanged;
        _engine.ChaptersChanged -= OnEngineChaptersChanged;
        _engine.PlaybackRestarted -= OnEnginePlaybackRestarted;
        _engine.FileLoaded -= OnEngineFileLoaded;
        _engine.FileEnded -= OnEngineFileEnded;
        _osd.VisibilityChanged -= OnOsdVisibilityChanged;
        _slider.ValueChanged -= OnSliderValueChanged;
        _slider.RemoveHandler(UIElement.PointerPressedEvent, _pressedHandler);
        _slider.RemoveHandler(UIElement.PointerReleasedEvent, _releasedHandler);
        _slider.RemoveHandler(UIElement.PointerCaptureLostEvent, _captureLostHandler);
        _slider.RemoveHandler(UIElement.PointerMovedEvent, _movedHandler);
        _slider.RemoveHandler(UIElement.PointerExitedEvent, _exitedHandler);
    }
}
