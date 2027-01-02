using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Cero.App.Controllers;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.App.State;
using Cero.App.Windows;
using Cero.Core.Persistence;
using Cero.Core.Preferences;
using Cero.Platform;

namespace Cero.App.Composition;

/// <summary>Composes the player object graph and disposes every resource in strict reverse order.</summary>
public sealed class PlayerComposer : IDisposable
{
    private readonly List<IDisposable> _disposables = [];
    private readonly DispatcherQueue _dispatcher;
    private bool _disposed;

    public IMediaEngine Engine { get; }
    public PlayerSession Session { get; }
    public WindowChromeController Chrome { get; }
    public DisplayServices DisplayServices { get; }
    public SystemMediaControls SystemMedia { get; }
    public ToastController Toast { get; }
    public OsdController Osd { get; }
    public TopBarController TopBar { get; }
    public CursorController Cursor { get; }
    public TransportController Transport { get; }
    public TimelineController Timeline { get; }
    public VolumeController Volume { get; }
    public TrackController Tracks { get; }
    public PlaylistController Playlist { get; }
    public ShaderController Shaders { get; }
    public DropController Drop { get; }
    public TouchpadGestureController TouchpadGestures { get; }
    public KeyboardController Keyboard { get; }
    public SystemMediaCoordinator MediaCoordinator { get; }
    public TaskbarThumbnailController TaskbarThumbnails { get; }
    public AudioDisconnectWatcher AudioDisconnect { get; }
    public SettingsCoordinator Settings { get; }

    public PlayerComposer(
        MainWindow window,
        DispatcherQueue dispatcher,
        PreferencesStore preferencesStore,
        ResumeStore resumeStore,
        Border toastPill,
        ContentControl toastIconHost,
        TextBlock toastTextBlock,
        FrameworkElement rootContainer,
        CursorHostGrid videoCursorHost,
        Grid topBarRegion,
        Border topBarEdgeScrim,
        Border topBarSurface,
        Grid topBarDragArea,
        Border topBarCaptionPill,
        Button minimizeButton,
        Button maximizeRestoreButton,
        Button closeButton,
        Border osdBar,
        Border osdEdgeScrim,
        UIElement osdTitleRow,
        UIElement osdTimelineRow,
        UIElement osdBottomControlsRow,
        UIElement osdLeftGroup,
        UIElement osdCenterGroup,
        UIElement osdRightOptionalGroup,
        Grid osdTitleContainer,
        TextBlock osdTitleText,
        TranslateTransform osdTitleTransform,
        TextBlock osdChapterText,
        Slider timelineSlider,
        TextBlock elapsedText,
        TextBlock durationText,
        Border seekPreviewCard,
        TranslateTransform seekPreviewTransform,
        Border seekPreviewThumbHost,
        SwapChainPanel seekPreviewSwapChainPanel,
        TextBlock seekPreviewChapterText,
        TextBlock seekPreviewTimeText,
        Button audioTrackButton,
        Button subtitleTrackButton,
        Button chapterButton,
        Button previousTrackButton,
        Button nextTrackButton,
        ContentControl playPauseIconHost,
        Slider volumeSlider,
        ContentControl volumeIconHost,
        StatsOverlay statsOverlay,
        Action<string> onFileOpened,
        Action onFileSwitching,
        Action onResetToEmptyState,
        Action<Preferences> applyOsdButtonVisibility,
        Action<IconStyleMode> applyIconStyle,
        Action togglePlaylist,
        Action toggleLoopFile,
        Action takeScreenshot,
        Action onShadersChanged,
        Action toggleAlwaysOnTop,
        Action toggleCompactOverlay,
        ShortcutsOverlay shortcutsOverlay,
        Action openFile,
        Action openSettings,
        Action restoreFocus)
    {
        // Ordered from longest-lived to shortest-lived; Dispose() tears down in reverse order.
        _dispatcher = dispatcher;
        DisplayServices = Track(new DisplayServices());
        Engine = Track(new MpvEngine());
        Session = new PlayerSession();
        Chrome = Track(new WindowChromeController(window));
        SystemMedia = Track(new SystemMediaControls(Chrome.Hwnd));

        Track(statsOverlay);
        statsOverlay.Configure(
            Engine.GetStatsSnapshot,
            () => Session.IsPaused,
            () => preferencesStore.Current.HwDecode);
        statsOverlay.AttachBounds(rootContainer, osdBar);

        Toast = Track(new ToastController(toastPill, toastIconHost, toastTextBlock));
        Osd = Track(new OsdController(
            osdBar,
            osdEdgeScrim,
            rootContainer,
            osdTitleRow,
            osdTimelineRow,
            osdBottomControlsRow,
            osdLeftGroup,
            osdCenterGroup,
            osdRightOptionalGroup,
            osdTitleContainer,
            osdTitleText,
            osdTitleTransform,
            osdChapterText,
            Session,
            Engine,
            preferencesStore));
        TopBar = Track(new TopBarController(
            topBarRegion,
            topBarEdgeScrim,
            topBarSurface,
            rootContainer,
            topBarDragArea,
            topBarCaptionPill,
            minimizeButton,
            maximizeRestoreButton,
            closeButton,
            Session));
        Cursor = Track(new CursorController(
            videoCursorHost,
            Session,
            () => Osd.IsHeldOpen || Osd.IsContextMenuOpen || TopBar.IsPointerNearTop || shortcutsOverlay.IsOpen));
        shortcutsOverlay.Configure(() => preferencesStore.Current, onOpened: Cursor.ForceVisible, onClosed: restoreFocus);

        Transport = Track(new TransportController(
            Engine,
            Session,
            preferencesStore,
            DisplayServices,
            dispatcher,
            playPauseIconHost,
            previousTrackButton,
            nextTrackButton,
            Toast,
            Osd,
            Cursor));

        Timeline = Track(new TimelineController(
            Engine,
            Session,
            dispatcher,
            rootContainer,
            timelineSlider,
            elapsedText,
            durationText,
            seekPreviewCard,
            seekPreviewTransform,
            seekPreviewThumbHost,
            seekPreviewSwapChainPanel,
            seekPreviewChapterText,
            seekPreviewTimeText,
            Osd,
            restoreFocus));

        Volume = Track(new VolumeController(
            Engine,
            Session,
            preferencesStore,
            dispatcher,
            volumeSlider,
            volumeIconHost,
            Toast));

        Tracks = Track(new TrackController(
            Engine,
            Session,
            preferencesStore,
            dispatcher,
            audioTrackButton,
            subtitleTrackButton,
            chapterButton,
            Toast,
            () => statsOverlay.Refresh()));

        Playlist = Track(new PlaylistController(
            Engine,
            Session,
            resumeStore,
            preferencesStore,
            dispatcher,
            Toast,
            onCloseWindowRequested: window.Close,
            onFileOpened: onFileOpened,
            onResetToEmptyState: onResetToEmptyState,
            onFileSwitching: onFileSwitching));

        Drop = new DropController(Engine, Session, Playlist, Toast, isDisposed: () => _disposed);

        Shaders = new ShaderController(Engine, Session, preferencesStore, Toast, onShadersChanged);

        TouchpadGestures = Track(new TouchpadGestureController(
            Chrome,
            preferencesStore,
            Transport,
            Volume));

        Keyboard = Track(new KeyboardController(
            Engine,
            Session,
            Chrome,
            Transport,
            Volume,
            Tracks,
            Playlist,
            statsOverlay,
            Toast,
            togglePlaylist,
            toggleLoopFile,
            takeScreenshot,
            Shaders.Cycle,
            toggleAlwaysOnTop,
            toggleCompactOverlay,
            shortcutsOverlay,
            openFile,
            openSettings,
            closeWindow: window.Close));

        MediaCoordinator = Track(new SystemMediaCoordinator(
            SystemMedia,
            Session,
            Transport,
            Playlist,
            dispatcher));

        TaskbarThumbnails = Track(new TaskbarThumbnailController(
            Chrome,
            Engine,
            Session,
            Transport,
            Playlist,
            dispatcher));

        AudioDisconnect = Track(new AudioDisconnectWatcher(() =>
            dispatcher.TryEnqueue(() =>
            {
                if (!_disposed && Session.HasMedia && !Session.IsPaused)
                    Transport.SetPaused(true);
            })));
        Engine.FileLoaded += OnAudioOutputPossiblyChanged;
        Engine.PauseChanged += OnEnginePauseChangedForAudio;
        Engine.SpeedChanged += OnEngineSpeedChanged;
        Engine.SubDelayChanged += OnEngineSubDelayChanged;
        Engine.AudioDelayChanged += OnEngineAudioDelayChanged;

        Settings = Track(new SettingsCoordinator(
            preferencesStore,
            Engine,
            Chrome,
            Osd,
            TopBar,
            Cursor,
            statsOverlay,
            Toast,
            Transport,
            Timeline,
            Volume,
            Tracks,
            Playlist,
            Keyboard,
            AudioDisconnect,
            applyOsdButtonVisibility,
            applyIconStyle,
            dispatcher));
    }

    private void OnAudioOutputPossiblyChanged() =>
        AudioDisconnect.RefreshActiveEndpoint();

    private void OnEnginePauseChangedForAudio(bool isPaused)
    {
        if (!isPaused)
            AudioDisconnect.RefreshActiveEndpoint();
    }

    private void OnEngineSpeedChanged(double speed)
    {
        if (!double.IsFinite(speed) || speed <= 0)
            return;

        _dispatcher.TryEnqueue(() =>
        {
            if (!_disposed && Session.HasMedia && Math.Abs(Session.Speed - speed) >= 0.001)
            {
                Session.Speed = speed;
                Session.NotifyChanged();
            }
        });
    }

    private void OnEngineSubDelayChanged(double seconds)
    {
        if (!double.IsFinite(seconds))
            return;

        _dispatcher.TryEnqueue(() =>
        {
            if (!_disposed && Session.HasMedia)
                Session.SubDelaySeconds = seconds;
        });
    }

    private void OnEngineAudioDelayChanged(double seconds)
    {
        if (!double.IsFinite(seconds))
            return;

        _dispatcher.TryEnqueue(() =>
        {
            if (!_disposed && Session.HasMedia)
                Session.AudioDelaySeconds = seconds;
        });
    }

    private T Track<T>(T disposable) where T : IDisposable
    {
        _disposables.Add(disposable);
        return disposable;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Engine.FileLoaded -= OnAudioOutputPossiblyChanged;
        Engine.PauseChanged -= OnEnginePauseChangedForAudio;
        Engine.SpeedChanged -= OnEngineSpeedChanged;
        Engine.SubDelayChanged -= OnEngineSubDelayChanged;
        Engine.AudioDelayChanged -= OnEngineAudioDelayChanged;

        // Flush resume position before disposing engine/stores.
        Playlist.SaveCurrentResumePosition();

        // Dispose in reverse order: coordinators/controllers -> Chrome -> Engine -> SystemMedia -> DisplayServices.
        for (int i = _disposables.Count - 1; i >= 0; i--)
            _disposables[i].Dispose();

        _disposables.Clear();
    }
}

