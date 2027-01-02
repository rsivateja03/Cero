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

/// <summary>Owns timeline slider, timestamps, SeekCoalescer-driven mpv-aligned seeking with drag-pause, and hover/drag preview pill.</summary>
public sealed class TimelineController : IDisposable
{
    private const double DragThresholdDip = 4.0;
    private const double SliderThumbInsetDip = 9.0;
    private const double PreviewHorizontalMarginDip = 8.0;
    private const double PreviewGapDip = 8.0;
    private const double PreviewMaxWidthDip = 200.0;
    private const double PreviewMaxHeightDip = 112.0;
    private const int PreviewHoverIntentMs = 150;

    private readonly IMediaEngine _engine;
    private readonly PlayerSession _session;
    private readonly DispatcherQueue _dispatcher;
    private readonly FrameworkElement _rootContainer;
    private readonly Slider _slider;
    private readonly TextBlock _elapsedText;
    private readonly TextBlock _durationText;
    private readonly Border _previewCard;
    private readonly TranslateTransform _previewTransform;
    private readonly Border _previewThumbHost;
    private readonly SwapChainPanel _previewSwapChainPanel;
    private readonly TextBlock _previewChapterText;
    private readonly TextBlock _previewTimeText;
    private readonly OsdController _osd;
    private readonly Action _restoreFocus;

    private readonly SeekCoalescer _coalescer = new();
    private readonly PointerEventHandler _pressedHandler;
    private readonly PointerEventHandler _releasedHandler;
    private readonly PointerEventHandler _captureLostHandler;
    private readonly PointerEventHandler _movedHandler;
    private readonly PointerEventHandler _exitedHandler;

    private SeekThumbnailEngine? _thumbnailEngine;
    private DispatcherQueueTimer? _previewIntentTimer;
    private bool _previewIntentPending;
    private bool _previewCardRevealed;
    private double _lastPreviewFraction;
    private double _lastPreviewSeconds;
    private IReadOnlyList<ChapterItem> _chapters = [];
    private int _videoWidth;
    private int _videoHeight;
    private int _lastElapsedWholeSeconds = -1;
    private int _lastMeasureTextLen = -1;
    private string _lastMeasureChapterTitle = string.Empty;
    private bool _lastMeasureThumbVisible;
    private double _lastMeasureThumbW;
    private double _lastMeasureThumbH;
    private double _cachedCardWidth;
    private double _cachedCardHeight;
    private Point _cachedSliderOrigin;
    private double _lastSliderOriginRootW;
    private double _lastSliderOriginRootH;
    private double _lastSliderOriginSliderW;
    private bool _hasCachedSliderOrigin;
    private string? _lastThumbPath;
    private int _lastThumbPhysW;
    private int _lastThumbPhysH;
    private bool _thumbnailsEnabled;
    private bool _isCompactOverlay;
    private bool _isUpdatingFromEngine;
    private bool _scrubPausedEngine;
    private double _pressPointerX;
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
        Border previewThumbHost,
        SwapChainPanel previewSwapChainPanel,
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
        _previewThumbHost = previewThumbHost;
        _previewSwapChainPanel = previewSwapChainPanel;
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
        _engine.VideoSizeChanged += OnEngineVideoSizeChanged;
        _engine.PlaybackRestarted += OnEnginePlaybackRestarted;
        _engine.FileLoaded += OnEngineFileLoaded;
        _engine.FileEnded += OnEngineFileEnded;
        _osd.VisibilityChanged += OnOsdVisibilityChanged;
    }

    public void SetThumbnailsEnabled(bool enabled)
    {
        if (_thumbnailsEnabled == enabled)
            return;

        _thumbnailsEnabled = enabled;
        if (!enabled)
        {
            StopPreviewIntent();
            _previewThumbHost.Visibility = Visibility.Collapsed;
            _thumbnailEngine?.Dispose();
            _thumbnailEngine = null;
            _cachedCardWidth = 0;
            _lastMeasureThumbVisible = false;
            _lastThumbPath = null;
            _lastThumbPhysW = 0;
            _lastThumbPhysH = 0;
            _hasCachedSliderOrigin = false;
        }
    }

    public void SetCompactMode(bool isCompact)
    {
        if (_isCompactOverlay == isCompact)
            return;

        _isCompactOverlay = isCompact;
        if (isCompact)
        {
            _previewThumbHost.Visibility = Visibility.Collapsed;
            _cachedCardWidth = 0;
            _lastMeasureThumbVisible = false;
            HidePreview();
        }
    }

    public void HidePreview()
    {
        StopPreviewIntent();
        _previewCardRevealed = false;
        _hasCachedSliderOrigin = false;
        if (_previewCard.Visibility != Visibility.Collapsed)
            _previewCard.Visibility = Visibility.Collapsed;
    }

    public void Reset()
    {
        ClearSeekAndScrubState();
        _chapters = [];
        _videoWidth = 0;
        _videoHeight = 0;
        _lastElapsedWholeSeconds = -1;
        _lastThumbPath = null;
        _lastThumbPhysW = 0;
        _lastThumbPhysH = 0;
        _thumbnailEngine?.ClearMedia();
        _previewThumbHost.Visibility = Visibility.Collapsed;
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
            _lastThumbPath = null;
            _lastThumbPhysW = 0;
            _lastThumbPhysH = 0;
            _thumbnailEngine?.ClearMedia();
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
            _videoWidth = 0;
            _videoHeight = 0;
            _lastThumbPath = null;
            _lastThumbPhysW = 0;
            _lastThumbPhysH = 0;
            _thumbnailEngine?.ClearMedia();
            _osd.SetScrubbing(false);
            HidePreview();
        });
    }

    private void OnEngineVideoSizeChanged(int width, int height)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed || width <= 0 || height <= 0)
                return;

            _videoWidth = width;
            _videoHeight = height;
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
        _coalescer.Reset();
        _scrubPausedEngine = false;
        _session.IsScrubbing = false;
        _session.IsScrubPaused = false;
    }

    private void DispatchSeek(SeekCommand command) =>
        _engine.Seek(command.TargetSeconds, command.Mode);

    private void OnEnginePlaybackRestarted()
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            if (_coalescer.OnPlaybackRestarted(_session.HasMedia, DateTimeOffset.UtcNow) is { } next)
                DispatchSeek(next);
        });
    }

    private void OnOsdVisibilityChanged(bool isVisible)
    {
        if (isVisible && !_coalescer.IsScrubbing && !_coalescer.IsInFlightActive(DateTimeOffset.UtcNow) && !_disposed)
            ApplyDisplayedPosition(_session.PositionSeconds, forceFormat: true);
        _hasCachedSliderOrigin = false;
    }

    private void OnEngineTimePosChanged(double positionSeconds)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed || !_session.HasMedia)
                return;

            _session.PositionSeconds = positionSeconds;
            if (_coalescer.IsScrubbing || _coalescer.IsInFlightActive(DateTimeOffset.UtcNow) || !_osd.IsVisible)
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
            if (_disposed || !_session.HasMedia || !double.IsFinite(durationSeconds) || durationSeconds <= 0)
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

        _coalescer.BeginPress();
        _scrubPausedEngine = false;
        _pressPointerX = e.GetCurrentPoint(_slider).Position.X;
        _session.IsScrubbing = true;
        _osd.SetScrubbing(true);
        ShowDragTimePreview(_slider.Value);
    }

    private void OnSliderPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_coalescer.IsScrubbing)
            return;

        _session.IsScrubbing = false;
        _osd.SetScrubbing(false);
        HidePreview();

        // Plain "absolute" delegates exact vs keyframe directly to libmpv's hr-seek option (no / absolute / yes).
        if (_coalescer.EndPress(_slider.Value, _session.HasMedia, DateTimeOffset.UtcNow) is { } finalCommand)
            DispatchSeek(finalCommand);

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
        if (_coalescer.IsScrubbing)
        {
            if (!_coalescer.HasDragged && Math.Abs(pointerX - _pressPointerX) >= DragThresholdDip)
            {
                _coalescer.BeginDrag();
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
        if (!_coalescer.IsScrubbing)
            HidePreview();
    }

    private void OnSliderValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isUpdatingFromEngine || !_session.HasMedia)
            return;

        _elapsedText.Text = TimeFormatter.Format(e.NewValue);
        _lastElapsedWholeSeconds = double.IsFinite(e.NewValue) && e.NewValue > 0 ? (int)e.NewValue : 0;

        if (_coalescer.IsScrubbing)
            ShowDragTimePreview(e.NewValue);

        if (_coalescer.OnValueChanged(e.NewValue, DateTimeOffset.UtcNow) is { } command)
            DispatchSeek(command);
    }

    private void ShowDragTimePreview(double seconds)
    {
        double max = _slider.Maximum > 0 ? _slider.Maximum : 1.0;
        ShowTimePreview(Math.Clamp(seconds / max, 0.0, 1.0), seconds);
    }

    private void ShowTimePreview(double fraction, double seconds) =>
        ShowTimePreview(fraction, seconds, bypassIntentDelay: false);

    private void ShowTimePreview(double fraction, double seconds, bool bypassIntentDelay)
    {
        if (!bypassIntentDelay && !_coalescer.IsScrubbing && !_previewCardRevealed)
        {
            _lastPreviewFraction = fraction;
            _lastPreviewSeconds = seconds;
            StartPreviewIntentIfIdle();
            return;
        }

        StopPreviewIntent();
        _previewCardRevealed = true;

        string text = TimeFormatter.Format(seconds);
        string chapterTitle = ChapterListParser.FindTitleAt(_chapters, seconds) ?? string.Empty;

        _previewTimeText.Text = text;
        if (!string.Equals(_lastMeasureChapterTitle, chapterTitle, StringComparison.Ordinal))
        {
            if (chapterTitle.Length > 0)
            {
                _previewChapterText.Text = chapterTitle;
                if (_previewChapterText.Visibility != Visibility.Visible)
                    _previewChapterText.Visibility = Visibility.Visible;
            }
            else
            {
                _previewChapterText.Text = string.Empty;
                if (_previewChapterText.Visibility != Visibility.Collapsed)
                    _previewChapterText.Visibility = Visibility.Collapsed;
            }
        }

        string? currentPath = _session.CurrentPath;
        bool showThumb = !_isCompactOverlay && _thumbnailsEnabled && !string.IsNullOrWhiteSpace(currentPath);

        double thumbW = 0;
        double thumbH = 0;
        if (showThumb)
        {
            (thumbW, thumbH) = ComputeThumbnailDipSize();
            if (Math.Abs(_lastMeasureThumbW - thumbW) > 0.5)
                _previewThumbHost.Width = thumbW;
            if (Math.Abs(_lastMeasureThumbH - thumbH) > 0.5)
                _previewThumbHost.Height = thumbH;
            if (_previewThumbHost.Visibility != Visibility.Visible)
                _previewThumbHost.Visibility = Visibility.Visible;
        }
        else if (_previewThumbHost.Visibility != Visibility.Collapsed)
        {
            _previewThumbHost.Visibility = Visibility.Collapsed;
        }

        if (_previewCard.Visibility != Visibility.Visible)
            _previewCard.Visibility = Visibility.Visible;

        if (_lastMeasureTextLen != text.Length ||
            !string.Equals(_lastMeasureChapterTitle, chapterTitle, StringComparison.Ordinal) ||
            _lastMeasureThumbVisible != showThumb ||
            Math.Abs(_lastMeasureThumbW - thumbW) > 0.5 ||
            Math.Abs(_lastMeasureThumbH - thumbH) > 0.5 ||
            _cachedCardWidth <= 0)
        {
            _previewCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _cachedCardWidth = _previewCard.DesiredSize.Width;
            _cachedCardHeight = _previewCard.DesiredSize.Height;
            _lastMeasureTextLen = text.Length;
            _lastMeasureChapterTitle = chapterTitle;
            _lastMeasureThumbVisible = showThumb;
            _lastMeasureThumbW = thumbW;
            _lastMeasureThumbH = thumbH;
        }

        if (showThumb && currentPath is not null)
        {
            double scale = _previewSwapChainPanel.XamlRoot?.RasterizationScale
                ?? _rootContainer.XamlRoot?.RasterizationScale
                ?? 1.0;
            int physW = Math.Max(36, (int)Math.Ceiling(thumbW * scale));
            int physH = Math.Max(36, (int)Math.Ceiling(thumbH * scale));
            if (_thumbnailEngine is null ||
                !string.Equals(_lastThumbPath, currentPath, StringComparison.OrdinalIgnoreCase) ||
                _lastThumbPhysW != physW ||
                _lastThumbPhysH != physH)
            {
                _thumbnailEngine ??= new SeekThumbnailEngine(_dispatcher, _previewSwapChainPanel);
                _lastThumbPath = currentPath;
                _lastThumbPhysW = physW;
                _lastThumbPhysH = physH;
                _thumbnailEngine.EnsureLoaded(currentPath, seconds, physW, physH);
            }

            _thumbnailEngine.RequestSeek(seconds);
        }

        if (_slider.ActualWidth <= 0 || _rootContainer.ActualWidth <= 0)
            return;

        if (!_hasCachedSliderOrigin ||
            Math.Abs(_rootContainer.ActualWidth - _lastSliderOriginRootW) > 0.5 ||
            Math.Abs(_rootContainer.ActualHeight - _lastSliderOriginRootH) > 0.5 ||
            Math.Abs(_slider.ActualWidth - _lastSliderOriginSliderW) > 0.5)
        {
            _cachedSliderOrigin = _slider.TransformToVisual(_rootContainer).TransformPoint(new Point(0, 0));
            _lastSliderOriginRootW = _rootContainer.ActualWidth;
            _lastSliderOriginRootH = _rootContainer.ActualHeight;
            _lastSliderOriginSliderW = _slider.ActualWidth;
            _hasCachedSliderOrigin = true;
        }

        double usableWidth = Math.Max(1.0, _slider.ActualWidth - (SliderThumbInsetDip * 2.0));
        double anchorX = _cachedSliderOrigin.X + SliderThumbInsetDip + (Math.Clamp(fraction, 0.0, 1.0) * usableWidth);

        double maxX = Math.Max(PreviewHorizontalMarginDip, _rootContainer.ActualWidth - _cachedCardWidth - PreviewHorizontalMarginDip);
        _previewTransform.X = Math.Clamp(anchorX - (_cachedCardWidth / 2.0), PreviewHorizontalMarginDip, maxX);
        _previewTransform.Y = Math.Max(PreviewHorizontalMarginDip, _cachedSliderOrigin.Y - _cachedCardHeight - PreviewGapDip);
    }

    private (double WidthDip, double HeightDip) ComputeThumbnailDipSize()
    {
        double ratio = (_videoWidth > 0 && _videoHeight > 0)
            ? (double)_videoWidth / _videoHeight
            : (16.0 / 9.0);
        double w = PreviewMaxWidthDip;
        double h = w / ratio;
        if (h > PreviewMaxHeightDip)
        {
            h = PreviewMaxHeightDip;
            w = h * ratio;
        }

        // Preserve native aspect ratio on portrait/ultrawide videos (only guard against degenerate tiny values).
        return (
            Math.Clamp(Math.Round(w), 36.0, PreviewMaxWidthDip),
            Math.Clamp(Math.Round(h), 36.0, PreviewMaxHeightDip));
    }

    private void StartPreviewIntentIfIdle()
    {
        if (_previewIntentPending)
            return;

        _previewIntentPending = true;
        if (_previewIntentTimer is null)
        {
            _previewIntentTimer = _dispatcher.CreateTimer();
            _previewIntentTimer.Interval = TimeSpan.FromMilliseconds(PreviewHoverIntentMs);
            _previewIntentTimer.IsRepeating = false;
            _previewIntentTimer.Tick += OnPreviewIntentTick;
        }

        _previewIntentTimer.Stop();
        _previewIntentTimer.Start();
    }

    private void StopPreviewIntent()
    {
        _previewIntentPending = false;
        _previewIntentTimer?.Stop();
    }

    private void OnPreviewIntentTick(DispatcherQueueTimer sender, object e)
    {
        sender.Stop();
        if (!_previewIntentPending)
            return;

        _previewIntentPending = false;
        if (_disposed || !_session.HasMedia || string.IsNullOrWhiteSpace(_session.CurrentPath))
            return;

        _previewCardRevealed = true;
        ShowTimePreview(_lastPreviewFraction, _lastPreviewSeconds, bypassIntentDelay: true);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        StopPreviewIntent();
        if (_previewIntentTimer is not null)
        {
            _previewIntentTimer.Tick -= OnPreviewIntentTick;
            _previewIntentTimer = null;
        }
        ClearSeekAndScrubState();
        _thumbnailEngine?.Dispose();
        _thumbnailEngine = null;
        _engine.TimePosChanged -= OnEngineTimePosChanged;
        _engine.DurationChanged -= OnEngineDurationChanged;
        _engine.ChaptersChanged -= OnEngineChaptersChanged;
        _engine.VideoSizeChanged -= OnEngineVideoSizeChanged;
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
