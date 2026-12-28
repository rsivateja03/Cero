using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Cero.App.Controls;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Native.Win32;
using Cero.Platform;
using Microsoft.Windows.Storage.Pickers;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;
using WinRT.Interop;

namespace Cero.App.Windows;

/// <summary>Mica settings window with 8 pages, per-setting reset tracking, custom close button, and shortcut capture.</summary>
public sealed partial class SettingsWindow : Window
{
    private const double BaseWidthDip = 780.0;
    private const double BaseHeightDip = 560.0;
    private const double MinWidthDip = 620.0;
    private const double MinHeightDip = 440.0;

    private static readonly Preferences Defaults = new();

    private readonly record struct BoolChipBinding(
        ToggleButton Chip,
        Func<Preferences, bool> Getter,
        Func<Preferences, bool, Preferences> Setter);

    private sealed record ResettableSetting(
        Button ResetButton,
        Func<Preferences, bool> IsDefault,
        Func<Preferences, Preferences> ResetTransform);

    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(200);
    private readonly PreferencesStore _store;
    private readonly ResumeStore _resumeStore;
    private readonly Func<IReadOnlyList<AudioDeviceItem>> _getAudioDevices;
    private readonly Func<IReadOnlyList<PlayerStatus>> _getPlayerStatuses;
    private readonly Action<IReadOnlyList<int>?> _requestReloadPids;
    private readonly List<Action> _sliderLabels = [];
    private readonly List<ResettableSetting> _resettables = [];
    private BoolChipBinding[] _osdButtonChips = [];
    private BoolChipBinding[] _ctxMenuChips = [];
    private readonly Dictionary<UIElement, int> _fadeVersions = [];
    private readonly Dictionary<string, string> _importedFontPaths = new(StringComparer.OrdinalIgnoreCase);

    private DispatcherTimer? _statusRefreshTimer;
    private IReadOnlyList<PlayerStatus> _cachedPlayerStatuses = [];
    private IReadOnlyList<AudioDeviceItem> _cachedAudioDevices = (AudioDeviceItem[])[new("auto", "System default")];
    private int _audioRefreshVersion;
    private int _statusRefreshVersion;
    private bool _loading;
    private bool _isClosed;
    private bool _hasRefreshedOnce;
    private bool _confirmingSingleInstance;
    private bool _confirmingReload;
    private long _lastFontChangeUtcTicks;
    private bool _shortcutDialogOpen;
    private string _activePageTag = "General";
    private Preferences? _lastLocalSnapshot;

    public string ActivePageTag => _activePageTag;

    public SettingsWindow(
        PreferencesStore store,
        ResumeStore resumeStore,
        double ownerScale,
        IntPtr ownerHwnd,
        Func<IReadOnlyList<AudioDeviceItem>> getAudioDevices,
        Func<IReadOnlyList<PlayerStatus>> getPlayerStatuses,
        Action<IReadOnlyList<int>?> requestReloadPids,
        string? initialPage = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(resumeStore);
        ArgumentNullException.ThrowIfNull(getAudioDevices);
        ArgumentNullException.ThrowIfNull(getPlayerStatuses);
        ArgumentNullException.ThrowIfNull(requestReloadPids);
        _store = store;
        _resumeStore = resumeStore;
        _getAudioDevices = getAudioDevices;
        _getPlayerStatuses = getPlayerStatuses;
        _requestReloadPids = requestReloadPids;

        InitializeComponent();

        // Owned by its player window so both share a single taskbar button and close together;
        // Minimize and Maximize are disabled to avoid the Win32 owned-window minimize stub.
        IntPtr selfHwnd = WindowNative.GetWindowHandle(this);
        if (ownerHwnd != IntPtr.Zero)
            WindowNativeMethods.SetOwner(selfHwnd, ownerHwnd);

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Cero.ico");
        if (File.Exists(iconPath))
            AppWindow.SetIcon(iconPath);

        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed;
        SetTitleBar(SettingsDragArea);

        uint selfDpi = WindowNativeMethods.GetDpiForWindow(selfHwnd);
        double safeScale = selfDpi > 0
            ? selfDpi / 96.0
            : (double.IsFinite(ownerScale) && ownerScale > 0 ? ownerScale : 1.0);
        AppWindow.Resize(new SizeInt32(
            (int)Math.Round(BaseWidthDip * safeScale),
            (int)Math.Round(BaseHeightDip * safeScale)));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.IsResizable = true;
            presenter.PreferredMinimumWidth = (int)Math.Round(MinWidthDip * safeScale);
            presenter.PreferredMinimumHeight = (int)Math.Round(MinHeightDip * safeScale);
        }

        NavReloadLabel.Visibility = Visibility.Collapsed;
        NavReloadAccentLabel.Visibility = Visibility.Collapsed;
        string appVersion = GetAppDisplayVersion();
        AboutVersionCard.Description = $"Version {appVersion}";

        WireControls();
        Refresh();
        BuildShortcutRows();

        if (!string.IsNullOrWhiteSpace(initialPage))
            SelectPage(initialPage);

        RefreshAudioDevicesAsync(_store.Current.AudioDevice);
        RefreshRestartIndicatorsAsync(_store.Current);

        _store.Changed += OnStoreChanged;
        Closed += SettingsWindow_Closed;
    }

    public void SelectPage(string tag)
    {
        NavigationViewItem? item = SettingsNav.MenuItems.OfType<NavigationViewItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
            SettingsNav.SelectedItem = item;
    }

    public void BringToForeground()
    {
        if (_isClosed)
            return;

        RefreshAudioDevicesAsync(_store.Current.AudioDevice);
        RefreshRestartIndicatorsAsync(_store.Current);

        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        if (hwnd != IntPtr.Zero)
            _ = WindowNativeMethods.SetForegroundWindow(hwnd);

        Activate();
    }

    private void OnStoreChanged(Preferences snapshot)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed || ReferenceEquals(snapshot, _lastLocalSnapshot))
                return;

            Refresh(snapshot);
            if (!_shortcutDialogOpen)
                BuildShortcutRows();
        });
    }

    private void SettingsNav_PaneOpening(NavigationView sender, object args)
    {
        NavReloadLabel.Visibility = Visibility.Visible;
        NavReloadAccentLabel.Visibility = Visibility.Visible;
    }

    private void SettingsNav_PaneClosing(NavigationView sender, NavigationViewPaneClosingEventArgs args)
    {
        NavReloadLabel.Visibility = Visibility.Collapsed;
        NavReloadAccentLabel.Visibility = Visibility.Collapsed;
    }

    private void SettingsCloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        string? tag = (args.SelectedItem as NavigationViewItem)?.Tag as string;
        _activePageTag = string.IsNullOrWhiteSpace(tag) ? "General" : tag;

        GeneralPage.Visibility = tag == "General" ? Visibility.Visible : Visibility.Collapsed;
        PlaybackPage.Visibility = tag == "Playback" ? Visibility.Visible : Visibility.Collapsed;
        VideoPage.Visibility = tag == "Video" ? Visibility.Visible : Visibility.Collapsed;
        AudioPage.Visibility = tag == "Audio" ? Visibility.Visible : Visibility.Collapsed;
        SubtitlesPage.Visibility = tag == "Subtitles" ? Visibility.Visible : Visibility.Collapsed;
        UiPage.Visibility = tag == "UI" ? Visibility.Visible : Visibility.Collapsed;
        InputPage.Visibility = tag == "Input" ? Visibility.Visible : Visibility.Collapsed;
        ShortcutsPage.Visibility = tag == "Shortcuts" ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = tag == "About" ? Visibility.Visible : Visibility.Collapsed;

        if (tag == "Playback")
            UpdateClearResumeButton();
        else if (tag == "Audio")
            RefreshAudioDevicesAsync(_store.Current.AudioDevice);

        foreach (Action updateLabel in _sliderLabels)
            updateLabel();
    }

    private void WireControls()
    {
        // General
        InstanceModeRadios.SelectionChanged += async (_, _) =>
        {
            if (_loading || _isClosed || _confirmingSingleInstance)
                return;

            bool wantsSingle = InstanceModeRadios.SelectedIndex == 1;
            if (!wantsSingle)
            {
                Preferences updated = UpdatePref(p => p with { SingleInstance = false });
                UpdateConditionalCards(updated);
                return;
            }

            if (_store.Current.SingleInstance || CountRunningInstances() <= 1)
            {
                Preferences updated = UpdatePref(p => p with { SingleInstance = true });
                UpdateConditionalCards(updated);
                return;
            }

            _confirmingSingleInstance = true;
            try
            {
                var dialog = new ContentDialog
                {
                    Title = "Multiple Cero windows are open",
                    Content = "Existing windows will stay open. The next video you open will become the single-instance host, and any launches after that will open inside it.\n\nClose the extra windows whenever you're ready for full single-instance behavior.",
                    PrimaryButtonText = "Switch to single",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = Content.XamlRoot
                };

                ContentDialogResult result = await dialog.ShowAsync();
                if (_isClosed)
                    return;

                if (result == ContentDialogResult.Primary)
                {
                    Preferences updated = UpdatePref(p => p with { SingleInstance = true });
                    UpdateConditionalCards(updated);
                }
                else
                {
                    _loading = true;
                    try
                    {
                        InstanceModeRadios.SelectedIndex = 0;
                    }
                    finally
                    {
                        _loading = false;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error(nameof(SettingsWindow), "Single-instance confirmation dialog failed", ex);
                if (!_isClosed)
                {
                    _loading = true;
                    try
                    {
                        InstanceModeRadios.SelectedIndex = 0;
                    }
                    finally
                    {
                        _loading = false;
                    }
                }
            }
            finally
            {
                _confirmingSingleInstance = false;
            }
        };
        KeepOsdOnPauseToggle.Toggled += (_, _) =>
            UpdatePref(p => p with { KeepOsdOnPause = KeepOsdOnPauseToggle.IsOn });
        FitWindowToVideoToggle.Toggled += (_, _) =>
        {
            Preferences updated = UpdatePref(p => p with { FitWindowToVideo = FitWindowToVideoToggle.IsOn });
            UpdateConditionalCards(updated);
        };
        RememberWindowPosToggle.Toggled += (_, _) =>
            UpdatePref(p => p with { RememberWindowPosition = RememberWindowPosToggle.IsOn });

        // Playback
        SeekStepCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetInt(SeekStepCombo, out int seconds))
                UpdatePref(p => p with { SeekStepSeconds = seconds });
        };
        SeekFeedbackCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(SeekFeedbackCombo, out SeekFeedbackMode mode))
                UpdatePref(p => p with { SeekFeedback = mode });
        };
        EndOfPlaylistCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(EndOfPlaylistCombo, out EndOfPlaylistMode mode))
                UpdatePref(p => p with { EndOfPlaylist = mode });
        };
        ResumeToggle.Toggled += (_, _) =>
            UpdatePref(p => p with { ResumeLastPosition = ResumeToggle.IsOn });
        HrSeekCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(HrSeekCombo, out HrSeekMode mode))
                UpdatePref(p => p with { HrSeek = mode });
        };
        MouseWheelCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(MouseWheelCombo, out WheelGestureAction action))
                UpdatePref(p => p with { MouseWheelAction = action });
        };
        ShiftWheelCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(ShiftWheelCombo, out WheelGestureAction action))
                UpdatePref(p => p with { ShiftWheelAction = action });
        };
        HorizontalWheelCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(HorizontalWheelCombo, out WheelGestureAction action))
                UpdatePref(p => p with { HorizontalWheelAction = action });
        };
        WireSlider(GestureSensitivitySlider, GestureSensitivityValue, v => $"{(int)v}%",
            (p, v) => p with { GestureSensitivityPercent = (int)v });
        RightClickCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(RightClickCombo, out ClickGestureAction action))
            {
                Preferences updated = UpdatePref(p => p with { RightClickAction = action });
                UpdateConditionalCards(updated);
            }
        };
        MiddleClickCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(MiddleClickCombo, out ClickGestureAction action))
                UpdatePref(p => p with { MiddleClickAction = action });
        };
        DoubleClickCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(DoubleClickCombo, out ClickGestureAction action))
                UpdatePref(p => p with { DoubleClickAction = action });
        };

        // Video & HDR
        VideoOutputCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(VideoOutputCombo, out VideoOutputMode mode))
            {
                Preferences updated = UpdatePref(p => p with { VideoOutput = mode });
                UpdateConditionalCards(updated);
            }
        };
        VideoProfileCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(VideoProfileCombo, out VideoProfileMode mode))
                UpdatePref(p => p with { VideoProfile = mode });
        };
        HwDecCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(HwDecCombo, out HwDecodeMode mode))
                UpdatePref(p => p with { HwDecode = mode });
        };
        DeinterlaceCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(DeinterlaceCombo, out DeinterlaceMode mode))
                UpdatePref(p => p with { Deinterlace = mode });
        };
        HdrToggle.Toggled += (_, _) =>
            UpdatePref(p => p with { HdrPassthrough = HdrToggle.IsOn });
        HdrComputePeakToggle.Toggled += (_, _) =>
            UpdatePref(p => p with { HdrComputePeak = HdrComputePeakToggle.IsOn });
        ToneMappingCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(ToneMappingCombo, out ToneMapping tone))
                UpdatePref(p => p with { ToneMapping = tone });
        };
        BlurVideoEdgesToggle.Toggled += (_, _) =>
        {
            Preferences updated = UpdatePref(p => p with { BlurVideoEdges = BlurVideoEdgesToggle.IsOn });
            UpdateConditionalCards(updated);
        };
        WireSlider(EdgeBlurRadiusSlider, EdgeBlurRadiusValue, v => $"{(int)Math.Round(v)}",
            (p, v) => p with { EdgeBlurRadius = (int)Math.Round(v) });
        DisplayResampleToggle.Toggled += (_, _) =>
        {
            Preferences updated = UpdatePref(p => p with { DisplayResample = DisplayResampleToggle.IsOn });
            UpdateConditionalCards(updated);
        };
        InterpolationToggle.Toggled += (_, _) =>
        {
            Preferences updated = UpdatePref(p => p with { Interpolation = InterpolationToggle.IsOn });
            UpdateConditionalCards(updated);
        };
        InterpolationFilterCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(InterpolationFilterCombo, out InterpolationFilter filter))
                UpdatePref(p => p with { InterpolationFilter = filter });
        };

        // Audio (Sliders)
        WireSlider(DefaultVolumeSlider, DefaultVolumeValue, v => $"{(int)Math.Round(v)}%",
            (p, v) => p with { DefaultVolume = (int)Math.Round(v) });
        _sliderLabels.Add(() => MaxVolumeValue.Text = $"{(int)Math.Round(MaxVolumeSlider.Value)}%");
        MaxVolumeSlider.ValueChanged += (_, _) =>
        {
            MaxVolumeValue.Text = $"{(int)Math.Round(MaxVolumeSlider.Value)}%";
            if (_loading)
                return;

            Preferences updated = UpdatePref(p => p with { MaxVolume = (int)Math.Round(MaxVolumeSlider.Value) });
            _loading = true;
            try
            {
                DefaultVolumeSlider.Maximum = updated.MaxVolume;
                DefaultVolumeSlider.Value = updated.DefaultVolume;
                DefaultVolumeValue.Text = $"{updated.DefaultVolume}%";
            }
            finally
            {
                _loading = false;
            }
        };
        VolumeStepCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetInt(VolumeStepCombo, out int step))
                UpdatePref(p => p with { VolumeStepPercent = step });
        };
        AudioDelayStepCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetInt(AudioDelayStepCombo, out int ms))
                UpdatePref(p => p with { AudioDelayStepMs = ms });
        };
        AudioDeviceCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetString(AudioDeviceCombo, out string device))
                UpdatePref(p => p with { AudioDevice = device });
        };
        WireLanguageTextBox(
            AudioLangBox,
            AudioLangApplyButton,
            AudioLangStatusGlyph,
            p => p.PreferredAudioLanguages,
            (p, normalized) => p with { PreferredAudioLanguages = normalized });
        NormalizeVolumeToggle.Toggled += (_, _) =>
            UpdatePref(p => p with { NormalizeVolume = NormalizeVolumeToggle.IsOn });
        AudioPitchToggle.Toggled += (_, _) =>
            UpdatePref(p => p with { AudioPitchCorrection = AudioPitchToggle.IsOn });

        // Subtitles
        SubsOnToggle.Toggled += (_, _) =>
        {
            Preferences updated = UpdatePref(p => p with { SubsOnByDefault = SubsOnToggle.IsOn });
            UpdateSubLangExceptionsHint(updated.SubsOnByDefault);
        };
        WireLanguageTextBox(
            SubLangExceptionsBox,
            SubLangApplyButton,
            SubLangStatusGlyph,
            p => p.SubLangExceptions,
            (p, normalized) => p with { SubLangExceptions = normalized },
            UpdateConditionalCards);
        UpdateSubsOnAudioChangeToggle.Toggled += (_, _) =>
            UpdatePref(p => p with { UpdateSubsOnAudioChange = UpdateSubsOnAudioChangeToggle.IsOn });
        SubDelayStepCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetInt(SubDelayStepCombo, out int ms))
                UpdatePref(p => p with { SubDelayStepMs = ms });
        };
        SubFontCombo.SelectionChanged += (_, _) =>
        {
            if (SubFontCombo.SelectedItem is ComboBoxItem { Content: string name } && !string.IsNullOrWhiteSpace(name))
            {
                string trimmed = name.Trim();
                UpdateRemoveSubFontButton(trimmed);
                UpdatePref(p => p with { SubFont = trimmed });
            }
        };
        SubFontCombo.Loaded += (_, _) => SyncSubFontCombo(_store.Current.SubFont);

        WireSlider(SubSizeSlider, SubSizeValue, v => ((int)v).ToString(CultureInfo.InvariantCulture),
            (p, v) => p with { SubFontSize = (int)v });
        WireSlider(SubBorderSlider, SubBorderValue, v => v.ToString("0.0", CultureInfo.InvariantCulture),
            (p, v) => p with { SubBorderSize = v });
        WireSlider(SubBlurSlider, SubBlurValue, v => v.ToString("0.0", CultureInfo.InvariantCulture),
            (p, v) => p with { SubBlur = v });
        WireSlider(SubShadowSlider, SubShadowValue, v => v.ToString("0.0", CultureInfo.InvariantCulture),
            (p, v) => p with { SubShadowOffset = v });
        // Slider UI runs 0 (Bottom) -> 100 (Top); stored Preferences.SubPos stays canonical mpv (0 = top, 100 = bottom).
        SubPosSlider.ValueChanged += (_, _) =>
            UpdatePref(p => p with { SubPos = 100 - (int)Math.Round(SubPosSlider.Value) });

        // UI
        OsdLayoutCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(OsdLayoutCombo, out OsdLayoutMode layout))
            {
                Preferences updated = UpdatePref(p => p with { OsdLayout = layout });
                UpdateConditionalCards(updated);
            }
        };
        WireSlider(EdgeGradientOpacitySlider, EdgeGradientOpacityValue, v => $"{(int)Math.Round(v)}%",
            (p, v) => p with { EdgeGradientOpacityPercent = (int)Math.Round(v) });
        WireSlider(PanelSurfaceOpacitySlider, PanelSurfaceOpacityValue, v => $"{(int)Math.Round(v)}%",
            (p, v) => p with { PanelSurfaceOpacityPercent = (int)Math.Round(v) });
        WireSlider(FloatingPillLengthSlider, FloatingPillLengthValue, v => $"{(int)Math.Round(v)}%",
            (p, v) => p with { FloatingPillLengthPercent = (int)Math.Round(v) });
        IconStyleCombo.SelectionChanged += (_, _) =>
        {
            if (TryGetEnum(IconStyleCombo, out IconStyleMode iconStyle))
                UpdatePref(p => p with { IconStyle = iconStyle });
        };
        ShowChapterToggle.Toggled += (_, _) =>
            UpdatePref(p => p with { ShowChapterInTitleBar = ShowChapterToggle.IsOn });
        _osdButtonChips =
        [
            new(ChipSeek, p => p.ShowSeekButtons, (p, v) => p with { ShowSeekButtons = v }),
            new(ChipAudio, p => p.ShowAudioButton, (p, v) => p with { ShowAudioButton = v }),
            new(ChipAudioDevice, p => p.ShowAudioDeviceButton, (p, v) => p with { ShowAudioDeviceButton = v }),
            new(ChipSub, p => p.ShowSubtitleButton, (p, v) => p with { ShowSubtitleButton = v }),
            new(ChipChapter, p => p.ShowChapterButton, (p, v) => p with { ShowChapterButton = v }),
            new(ChipStats, p => p.ShowStatsButton, (p, v) => p with { ShowStatsButton = v }),
            new(ChipVolume, p => p.ShowVolumeControls, (p, v) => p with { ShowVolumeControls = v }),
            new(ChipSpeed, p => p.ShowSpeedButton, (p, v) => p with { ShowSpeedButton = v }),
            new(ChipScreenshot, p => p.ShowScreenshotButton, (p, v) => p with { ShowScreenshotButton = v }),
            new(ChipShaders, p => p.ShowShadersButton, (p, v) => p with { ShowShadersButton = v }),
            new(ChipPlaylist, p => p.ShowPlaylistButton, (p, v) => p with { ShowPlaylistButton = v }),
            new(ChipAlwaysOnTop, p => p.ShowAlwaysOnTopButton, (p, v) => p with { ShowAlwaysOnTopButton = v }),
            new(ChipFullscreen, p => p.ShowFullscreenButton, (p, v) => p with { ShowFullscreenButton = v })
        ];
        WireChips(_osdButtonChips);

        _ctxMenuChips =
        [
            new(ChipCtxPlayPause, p => p.ShowCtxPlayPause, (p, v) => p with { ShowCtxPlayPause = v }),
            new(ChipCtxSeek, p => p.ShowCtxSeek, (p, v) => p with { ShowCtxSeek = v }),
            new(ChipCtxPlaylist, p => p.ShowCtxPlaylist, (p, v) => p with { ShowCtxPlaylist = v }),
            new(ChipCtxAudio, p => p.ShowCtxAudio, (p, v) => p with { ShowCtxAudio = v }),
            new(ChipCtxAudioDevice, p => p.ShowCtxAudioDevice, (p, v) => p with { ShowCtxAudioDevice = v }),
            new(ChipCtxSubtitles, p => p.ShowCtxSubtitles, (p, v) => p with { ShowCtxSubtitles = v }),
            new(ChipCtxChapters, p => p.ShowCtxChapters, (p, v) => p with { ShowCtxChapters = v }),
            new(ChipCtxShaders, p => p.ShowCtxShaders, (p, v) => p with { ShowCtxShaders = v }),
            new(ChipCtxSpeed, p => p.ShowCtxSpeed, (p, v) => p with { ShowCtxSpeed = v }),
            new(ChipCtxScreenshot, p => p.ShowCtxScreenshot, (p, v) => p with { ShowCtxScreenshot = v }),
            new(ChipCtxInfo, p => p.ShowCtxInfo, (p, v) => p with { ShowCtxInfo = v }),
            new(ChipCtxAlwaysOnTop, p => p.ShowCtxAlwaysOnTop, (p, v) => p with { ShowCtxAlwaysOnTop = v }),
            new(ChipCtxFullscreen, p => p.ShowCtxFullscreen, (p, v) => p with { ShowCtxFullscreen = v }),
            new(ChipCtxShortcuts, p => p.ShowCtxShortcuts, (p, v) => p with { ShowCtxShortcuts = v }),
            new(ChipCtxOpenFile, p => p.ShowCtxOpenFile, (p, v) => p with { ShowCtxOpenFile = v }),
            new(ChipCtxClose, p => p.ShowCtxClose, (p, v) => p with { ShowCtxClose = v })
        ];
        WireChips(_ctxMenuChips);
        WireSlider(OsdDelaySlider, OsdDelayValue, v => $"{v:0.0}s",
            (p, v) => p with { OsdHideDelaySeconds = v });
        WireSlider(CursorDelaySlider, CursorDelayValue, v => $"{v:0.0}s",
            (p, v) => p with { CursorHideDelaySeconds = v });
        WireSlider(ToastDelaySlider, ToastDelayValue, v => $"{v:0.0}s",
            (p, v) => p with { ToastHideDelaySeconds = v });
        StatsModeRadios.SelectionChanged += (_, _) =>
        {
            StatsDisplayMode mode = StatsModeRadios.SelectedIndex == 1
                ? StatsDisplayMode.AutoHide
                : StatsDisplayMode.Toggle;
            Preferences updated = UpdatePref(p => p with { StatsDisplayMode = mode });
            UpdateConditionalCards(updated);
        };
        WireSlider(StatsDelaySlider, StatsDelayValue, v => $"{(int)v}s",
            (p, v) => p with { StatsHideDelaySeconds = v });

        // Reset button registrations
        TrackReset(InstanceModeReset, p => p.SingleInstance == Defaults.SingleInstance,
            p => p with { SingleInstance = Defaults.SingleInstance });
        TrackReset(KeepOsdOnPauseReset, p => p.KeepOsdOnPause == Defaults.KeepOsdOnPause,
            p => p with { KeepOsdOnPause = Defaults.KeepOsdOnPause });
        TrackReset(FitWindowToVideoReset, p => p.FitWindowToVideo == Defaults.FitWindowToVideo,
            p => p with { FitWindowToVideo = Defaults.FitWindowToVideo });
        TrackReset(RememberWindowPosReset, p => p.RememberWindowPosition == Defaults.RememberWindowPosition,
            p => p with { RememberWindowPosition = Defaults.RememberWindowPosition });

        TrackReset(SeekStepReset, p => p.SeekStepSeconds == Defaults.SeekStepSeconds,
            p => p with { SeekStepSeconds = Defaults.SeekStepSeconds });
        TrackReset(SeekFeedbackReset, p => p.SeekFeedback == Defaults.SeekFeedback,
            p => p with { SeekFeedback = Defaults.SeekFeedback });
        TrackReset(EndOfPlaylistReset, p => p.EndOfPlaylist == Defaults.EndOfPlaylist,
            p => p with { EndOfPlaylist = Defaults.EndOfPlaylist });
        TrackReset(ResumeReset, p => p.ResumeLastPosition == Defaults.ResumeLastPosition,
            p => p with { ResumeLastPosition = Defaults.ResumeLastPosition });
        TrackReset(HrSeekReset, p => p.HrSeek == Defaults.HrSeek,
            p => p with { HrSeek = Defaults.HrSeek });
        TrackReset(MouseWheelReset, p => p.MouseWheelAction == Defaults.MouseWheelAction,
            p => p with { MouseWheelAction = Defaults.MouseWheelAction });
        TrackReset(ShiftWheelReset, p => p.ShiftWheelAction == Defaults.ShiftWheelAction,
            p => p with { ShiftWheelAction = Defaults.ShiftWheelAction });
        TrackReset(HorizontalWheelReset, p => p.HorizontalWheelAction == Defaults.HorizontalWheelAction,
            p => p with { HorizontalWheelAction = Defaults.HorizontalWheelAction });
        TrackReset(GestureSensitivityReset, p => p.GestureSensitivityPercent == Defaults.GestureSensitivityPercent,
            p => p with { GestureSensitivityPercent = Defaults.GestureSensitivityPercent });
        TrackReset(RightClickReset, p => p.RightClickAction == Defaults.RightClickAction,
            p => p with { RightClickAction = Defaults.RightClickAction });
        TrackReset(MiddleClickReset, p => p.MiddleClickAction == Defaults.MiddleClickAction,
            p => p with { MiddleClickAction = Defaults.MiddleClickAction });
        TrackReset(DoubleClickReset, p => p.DoubleClickAction == Defaults.DoubleClickAction,
            p => p with { DoubleClickAction = Defaults.DoubleClickAction });

        TrackReset(VideoOutputReset, p => p.VideoOutput == Defaults.VideoOutput,
            p => p with { VideoOutput = Defaults.VideoOutput });
        TrackReset(VideoProfileReset, p => p.VideoProfile == Defaults.VideoProfile,
            p => p with { VideoProfile = Defaults.VideoProfile });
        TrackReset(HwDecReset, p => p.HwDecode == Defaults.HwDecode,
            p => p with { HwDecode = Defaults.HwDecode });
        TrackReset(DeinterlaceReset, p => p.Deinterlace == Defaults.Deinterlace,
            p => p with { Deinterlace = Defaults.Deinterlace });
        TrackReset(HdrReset, p => p.HdrPassthrough == Defaults.HdrPassthrough,
            p => p with { HdrPassthrough = Defaults.HdrPassthrough });
        TrackReset(HdrComputePeakReset, p => p.HdrComputePeak == Defaults.HdrComputePeak,
            p => p with { HdrComputePeak = Defaults.HdrComputePeak });
        TrackReset(ToneMappingReset, p => p.ToneMapping.ResolveFor(p.VideoOutput) == Defaults.ToneMapping,
            p => p with { ToneMapping = Defaults.ToneMapping });
        TrackReset(BlurVideoEdgesReset, p => p.BlurVideoEdges == Defaults.BlurVideoEdges,
            p => p with { BlurVideoEdges = Defaults.BlurVideoEdges });
        TrackReset(EdgeBlurRadiusReset, p => p.EdgeBlurRadius == Defaults.EdgeBlurRadius,
            p => p with { EdgeBlurRadius = Defaults.EdgeBlurRadius });
        TrackReset(DisplayResampleReset, p => p.DisplayResample == Defaults.DisplayResample,
            p => p with { DisplayResample = Defaults.DisplayResample });
        TrackReset(InterpolationReset, p => p.Interpolation == Defaults.Interpolation,
            p => p with { Interpolation = Defaults.Interpolation });
        TrackReset(InterpolationFilterReset, p => p.InterpolationFilter == Defaults.InterpolationFilter,
            p => p with { InterpolationFilter = Defaults.InterpolationFilter });

        TrackReset(DefaultVolumeReset, p => p.DefaultVolume == Defaults.DefaultVolume,
            p => p with { DefaultVolume = Defaults.DefaultVolume });
        TrackReset(MaxVolumeReset, p => p.MaxVolume == Defaults.MaxVolume,
            p => p with { MaxVolume = Defaults.MaxVolume });
        TrackReset(VolumeStepReset, p => p.VolumeStepPercent == Defaults.VolumeStepPercent,
            p => p with { VolumeStepPercent = Defaults.VolumeStepPercent });
        TrackReset(AudioDelayStepReset, p => p.AudioDelayStepMs == Defaults.AudioDelayStepMs,
            p => p with { AudioDelayStepMs = Defaults.AudioDelayStepMs });
        TrackReset(AudioDeviceReset, p => string.Equals(p.AudioDevice, Defaults.AudioDevice, StringComparison.OrdinalIgnoreCase),
            p => p with { AudioDevice = Defaults.AudioDevice });
        TrackReset(AudioLangReset, p => string.Equals(p.PreferredAudioLanguages, Defaults.PreferredAudioLanguages, StringComparison.OrdinalIgnoreCase),
            p => p with { PreferredAudioLanguages = Defaults.PreferredAudioLanguages });
        TrackReset(NormalizeVolumeReset, p => p.NormalizeVolume == Defaults.NormalizeVolume,
            p => p with { NormalizeVolume = Defaults.NormalizeVolume });
        TrackReset(AudioPitchReset, p => p.AudioPitchCorrection == Defaults.AudioPitchCorrection,
            p => p with { AudioPitchCorrection = Defaults.AudioPitchCorrection });

        TrackReset(SubsOnReset, p => p.SubsOnByDefault == Defaults.SubsOnByDefault,
            p => p with { SubsOnByDefault = Defaults.SubsOnByDefault });
        TrackReset(SubLangExceptionsReset, p => string.Equals(p.SubLangExceptions, Defaults.SubLangExceptions, StringComparison.OrdinalIgnoreCase),
            p => p with { SubLangExceptions = Defaults.SubLangExceptions });
        TrackReset(UpdateSubsOnAudioChangeReset, p => p.UpdateSubsOnAudioChange == Defaults.UpdateSubsOnAudioChange,
            p => p with { UpdateSubsOnAudioChange = Defaults.UpdateSubsOnAudioChange });
        TrackReset(SubDelayStepReset, p => p.SubDelayStepMs == Defaults.SubDelayStepMs,
            p => p with { SubDelayStepMs = Defaults.SubDelayStepMs });
        TrackReset(SubFontReset, p => string.Equals(p.SubFont, Defaults.SubFont, StringComparison.OrdinalIgnoreCase),
            p => p with { SubFont = Defaults.SubFont });
        TrackReset(SubColorReset, p => string.Equals(p.SubColor, Defaults.SubColor, StringComparison.OrdinalIgnoreCase),
            p => p with { SubColor = Defaults.SubColor });
        TrackReset(SubSizeReset, p => p.SubFontSize == Defaults.SubFontSize,
            p => p with { SubFontSize = Defaults.SubFontSize });
        TrackReset(SubBorderReset, p => Math.Abs(p.SubBorderSize - Defaults.SubBorderSize) < 0.001,
            p => p with { SubBorderSize = Defaults.SubBorderSize });
        TrackReset(SubBlurReset, p => Math.Abs(p.SubBlur - Defaults.SubBlur) < 0.001,
            p => p with { SubBlur = Defaults.SubBlur });
        TrackReset(SubShadowReset, p => Math.Abs(p.SubShadowOffset - Defaults.SubShadowOffset) < 0.001,
            p => p with { SubShadowOffset = Defaults.SubShadowOffset });
        TrackReset(SubPosReset, p => p.SubPos == Defaults.SubPos,
            p => p with { SubPos = Defaults.SubPos });

        TrackReset(OsdLayoutReset, p => p.OsdLayout == Defaults.OsdLayout,
            p => p with { OsdLayout = Defaults.OsdLayout });
        TrackReset(EdgeGradientOpacityReset, p => p.EdgeGradientOpacityPercent == Defaults.EdgeGradientOpacityPercent,
            p => p with { EdgeGradientOpacityPercent = Defaults.EdgeGradientOpacityPercent });
        TrackReset(PanelSurfaceOpacityReset, p => p.PanelSurfaceOpacityPercent == Defaults.PanelSurfaceOpacityPercent,
            p => p with { PanelSurfaceOpacityPercent = Defaults.PanelSurfaceOpacityPercent });
        TrackReset(FloatingPillLengthReset, p => p.FloatingPillLengthPercent == Defaults.FloatingPillLengthPercent,
            p => p with { FloatingPillLengthPercent = Defaults.FloatingPillLengthPercent });
        TrackReset(IconStyleReset, p => p.IconStyle == Defaults.IconStyle,
            p => p with { IconStyle = Defaults.IconStyle });
        TrackReset(ShowChapterReset, p => p.ShowChapterInTitleBar == Defaults.ShowChapterInTitleBar,
            p => p with { ShowChapterInTitleBar = Defaults.ShowChapterInTitleBar });
        TrackReset(OsdDelayReset, p => Math.Abs(p.OsdHideDelaySeconds - Defaults.OsdHideDelaySeconds) < 0.001,
            p => p with { OsdHideDelaySeconds = Defaults.OsdHideDelaySeconds });
        TrackReset(CursorDelayReset, p => Math.Abs(p.CursorHideDelaySeconds - Defaults.CursorHideDelaySeconds) < 0.001,
            p => p with { CursorHideDelaySeconds = Defaults.CursorHideDelaySeconds });
        TrackReset(ToastDelayReset, p => Math.Abs(p.ToastHideDelaySeconds - Defaults.ToastHideDelaySeconds) < 0.001,
            p => p with { ToastHideDelaySeconds = Defaults.ToastHideDelaySeconds });
        TrackReset(StatsModeReset, p => p.StatsDisplayMode == Defaults.StatsDisplayMode,
            p => p with { StatsDisplayMode = Defaults.StatsDisplayMode });
        TrackReset(StatsDelayReset, p => Math.Abs(p.StatsHideDelaySeconds - Defaults.StatsHideDelaySeconds) < 0.001,
            p => p with { StatsHideDelaySeconds = Defaults.StatsHideDelaySeconds });

        TrackResetChips(OsdButtonsReset, _osdButtonChips);
        TrackResetChips(CtxMenuReset, _ctxMenuChips);
    }

    private void ClearResumeButton_Click(object sender, RoutedEventArgs e)
    {
        _resumeStore.Clear();
        _resumeStore.Flush();
        UpdateClearResumeButton();
    }

    private void UpdateClearResumeButton()
    {
        int count = _resumeStore.Count;
        ClearResumeButton.Content = count > 0 ? $"Clear ({count} saved)" : "Clear (empty)";
        ClearResumeButton.IsEnabled = count > 0;
    }

    private void WireChip(Microsoft.UI.Xaml.Controls.Primitives.ToggleButton chip, Func<Preferences, bool, Preferences> transform)
    {
        chip.Click += (_, _) => UpdatePref(p => transform(p, chip.IsChecked == true));
    }

    private void UpdateSubLangExceptionsHint(bool subsOnByDefault)
    {
        SubLangExceptionsCard.Description = subsOnByDefault
            ? "Disable subtitles automatically when audio matches these ISO codes (e.g. eng, fr)."
            : "Enable subtitles automatically when audio matches these ISO codes (e.g. jpn, kor).";
    }

    private void WireSlider(
        Slider slider,
        TextBlock label,
        Func<double, string> format,
        Func<Preferences, double, Preferences> transform)
    {
        _sliderLabels.Add(() => label.Text = format(slider.Value));
        slider.ValueChanged += (_, _) =>
        {
            label.Text = format(slider.Value);
            UpdatePref(p => transform(p, slider.Value));
        };
    }

    private void TrackReset(
        Button resetButton,
        Func<Preferences, bool> isDefault,
        Func<Preferences, Preferences> resetTransform)
    {
        _resettables.Add(new ResettableSetting(resetButton, isDefault, resetTransform));
    }

    private Preferences UpdatePref(Func<Preferences, Preferences> transform)
    {
        if (_loading)
            return _store.Current;

        Preferences prev = _store.Current;
        Preferences next = _store.Update(transform);
        _lastLocalSnapshot = next;
        UpdateResetButtons(next);
        UpdateRestartIndicators(next);
        if (next.VideoOutput != prev.VideoOutput || next.VideoProfile != prev.VideoProfile)
            RefreshRestartIndicatorsAsync(next);
        return next;
    }

    private void Refresh(Preferences? snapshot = null)
    {
        _loading = true;
        try
        {
            Preferences p = snapshot ?? _store.Current;

            InstanceModeRadios.SelectedIndex = p.SingleInstance ? 1 : 0;
            KeepOsdOnPauseToggle.IsOn = p.KeepOsdOnPause;
            FitWindowToVideoToggle.IsOn = p.FitWindowToVideo;
            RememberWindowPosToggle.IsOn = p.RememberWindowPosition;

            SelectTag(SeekStepCombo, p.SeekStepSeconds.ToString(CultureInfo.InvariantCulture));
            SelectTag(SeekFeedbackCombo, p.SeekFeedback.ToString());
            SelectTag(EndOfPlaylistCombo, p.EndOfPlaylist.ToString());
            ResumeToggle.IsOn = p.ResumeLastPosition;
            SelectTag(HrSeekCombo, p.HrSeek.ToString());
            SelectTag(MouseWheelCombo, p.MouseWheelAction.ToString());
            SelectTag(ShiftWheelCombo, p.ShiftWheelAction.ToString());
            SelectTag(HorizontalWheelCombo, p.HorizontalWheelAction.ToString());
            GestureSensitivitySlider.Value = p.GestureSensitivityPercent;
            SelectTag(RightClickCombo, p.RightClickAction.ToString());
            SelectTag(MiddleClickCombo, p.MiddleClickAction.ToString());
            SelectTag(DoubleClickCombo, p.DoubleClickAction.ToString());
            UpdateClearResumeButton();

            SelectTag(VideoOutputCombo, p.VideoOutput.ToString());
            SelectTag(VideoProfileCombo, p.VideoProfile.ToString());
            SelectTag(HwDecCombo, p.HwDecode.ToString());
            SelectTag(DeinterlaceCombo, p.Deinterlace.ToString());
            HdrToggle.IsOn = p.HdrPassthrough;
            HdrComputePeakToggle.IsOn = p.HdrComputePeak;
            SelectTag(ToneMappingCombo, p.ToneMapping.ResolveFor(p.VideoOutput).ToString());
            BlurVideoEdgesToggle.IsOn = p.BlurVideoEdges;
            EdgeBlurRadiusSlider.Value = p.EdgeBlurRadius;
            DisplayResampleToggle.IsOn = p.DisplayResample;
            InterpolationToggle.IsOn = p.Interpolation;
            SelectTag(InterpolationFilterCombo, p.InterpolationFilter.ToString());
            BuildShaderList(p);

            MaxVolumeSlider.Value = p.MaxVolume;
            DefaultVolumeSlider.Maximum = p.MaxVolume;
            DefaultVolumeSlider.Value = p.DefaultVolume;
            SelectTag(VolumeStepCombo, p.VolumeStepPercent.ToString(CultureInfo.InvariantCulture));
            SelectTag(AudioDelayStepCombo, p.AudioDelayStepMs.ToString(CultureInfo.InvariantCulture));
            SyncAudioDeviceCombo(p.AudioDevice);
            AudioLangBox.Text = p.PreferredAudioLanguages;
            AudioLangApplyButton.IsEnabled = false;
            AudioLangStatusGlyph.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(AudioLangStatusGlyph, null);
            NormalizeVolumeToggle.IsOn = p.NormalizeVolume;
            AudioPitchToggle.IsOn = p.AudioPitchCorrection;

            SubsOnToggle.IsOn = p.SubsOnByDefault;
            SubLangExceptionsBox.Text = p.SubLangExceptions;
            SubLangApplyButton.IsEnabled = false;
            SubLangStatusGlyph.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(SubLangStatusGlyph, null);
            UpdateSubsOnAudioChangeToggle.IsOn = p.UpdateSubsOnAudioChange;
            SelectTag(SubDelayStepCombo, p.SubDelayStepMs.ToString(CultureInfo.InvariantCulture));
            UpdateSubLangExceptionsHint(p.SubsOnByDefault);
            SyncSubFontCombo(p.SubFont);
            SyncSubColorUi(p.SubColor);
            SubSizeSlider.Value = p.SubFontSize;
            SubBorderSlider.Value = p.SubBorderSize;
            SubBlurSlider.Value = p.SubBlur;
            SubShadowSlider.Value = p.SubShadowOffset;
            SubPosSlider.Value = 100 - p.SubPos;

            SelectTag(OsdLayoutCombo, p.OsdLayout.ToString());
            EdgeGradientOpacitySlider.Value = p.EdgeGradientOpacityPercent;
            PanelSurfaceOpacitySlider.Value = p.PanelSurfaceOpacityPercent;
            FloatingPillLengthSlider.Value = p.FloatingPillLengthPercent;
            SelectTag(IconStyleCombo, p.IconStyle.ToString());
            ShowChapterToggle.IsOn = p.ShowChapterInTitleBar;
            foreach (BoolChipBinding binding in _osdButtonChips)
                binding.Chip.IsChecked = binding.Getter(p);
            foreach (BoolChipBinding binding in _ctxMenuChips)
                binding.Chip.IsChecked = binding.Getter(p);
            OsdDelaySlider.Value = p.OsdHideDelaySeconds;
            CursorDelaySlider.Value = p.CursorHideDelaySeconds;
            ToastDelaySlider.Value = p.ToastHideDelaySeconds;
            StatsModeRadios.SelectedIndex = p.StatsDisplayMode == StatsDisplayMode.AutoHide ? 1 : 0;
            StatsDelaySlider.Value = p.StatsHideDelaySeconds;

            foreach (Action updateLabel in _sliderLabels)
                updateLabel();

            UpdateConditionalCards(p);
            UpdateResetButtons(p);
            UpdateRestartIndicators(p);
            _hasRefreshedOnce = true;
        }
        finally
        {
            _loading = false;
        }
    }

    private void UpdateRestartIndicators(Preferences p)
    {
        bool animate = _hasRefreshedOnce;
        IReadOnlyList<PlayerStatus> players = _cachedPlayerStatuses;
        bool outputDirty = players.Any(pl => pl.VideoOutput != p.VideoOutput);
        bool profileDirty = players.Any(pl => pl.VideoProfile != p.VideoProfile);
        bool fontDirty = _lastFontChangeUtcTicks > 0 && players.Any(pl => pl.StartedUtcTicks < _lastFontChangeUtcTicks);

        SetFadeVisible(VideoOutputRestartBadge, outputDirty, animate);
        SetFadeVisible(VideoProfileRestartBadge, profileDirty, animate);
        SetFadeVisible(SubFontRestartBadge, fontDirty, animate);

        var reasons = new List<string>(3);
        if (outputDirty) reasons.Add("Video renderer");
        if (profileDirty) reasons.Add("Quality profile");
        if (fontDirty) reasons.Add("Imported font");

        if (reasons.Count > 0)
        {
            int outdatedCount = GetOutdatedPids(players, p).Length;
            ToolTipService.SetToolTip(
                NavReloadAccentButton,
                outdatedCount > 1
                    ? $"Restart {outdatedCount} windows to apply: {string.Join(", ", reasons)}"
                    : $"Restart to apply: {string.Join(", ", reasons)}");
            NavReloadButton.Visibility = Visibility.Collapsed;
            NavReloadAccentButton.Visibility = Visibility.Visible;
        }
        else
        {
            NavReloadAccentButton.Visibility = Visibility.Collapsed;
            NavReloadButton.Visibility = Visibility.Visible;
        }
    }

    private void RefreshRestartIndicatorsAsync(Preferences p)
    {
        int version = Interlocked.Increment(ref _statusRefreshVersion);
        _ = Task.Run(() =>
        {
            IReadOnlyList<PlayerStatus> players = _getPlayerStatuses();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_isClosed || version != Volatile.Read(ref _statusRefreshVersion))
                    return;

                _cachedPlayerStatuses = players;
                UpdateRestartIndicators(_store.Current);
            });
        });
    }

    private void OpenNewWindow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return;

            // Ensure the newly spawned process reads SingleInstance=false even right after toggling.
            _store.Flush();

            using Process? started = Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false
            });
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Failed to open new Cero window", ex);
        }
    }

    private void SetAsDefault_Click(object sender, RoutedEventArgs e)
    {
        bool isRegistered = false;
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"Software\RegisteredApplications");
            isRegistered = key?.GetValue("Cero") is not null;
        }
        catch (Exception ex)
        {
            AppLog.Warn(nameof(SettingsWindow), "Could not query RegisteredApplications for Cero", ex);
        }

        string uri = isRegistered
            ? "ms-settings:defaultapps?registeredAppMachine=Cero"
            : "ms-settings:defaultapps";

        try
        {
            using Process? _ = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), $"Failed to open Windows Default apps ({uri})", ex);
        }
    }

    private void UpdateConditionalCards(Preferences p)
    {
        bool animate = _hasRefreshedOnce;
        SetFadeVisible(NewWindowCard, !p.SingleInstance, animate);

        SetFadeVisible(FitWindowToVideoNotice, p.FitWindowToVideo, animate);

        bool supportsEdgeBlur = p.VideoOutput == VideoOutputMode.GpuNext;
        BlurVideoEdgesCard.IsEnabled = supportsEdgeBlur;
        BlurVideoEdgesCard.Opacity = supportsEdgeBlur ? 1.0 : 0.55;
        BlurVideoEdgesCard.Description = supportsEdgeBlur
            ? "Fills black letterbox and pillarbox bars with a blurred copy of the video."
            : "Requires Video renderer set to gpu-next (reload player after switching).";
        SetFadeVisible(EdgeBlurRadiusCard, supportsEdgeBlur && p.BlurVideoEdges, animate);

        bool wasLoadingTone = _loading;
        _loading = true;
        try
        {
            foreach (object? rawItem in ToneMappingCombo.Items)
            {
                if (rawItem is ComboBoxItem item &&
                    item.Tag is string tag &&
                    Enum.TryParse(tag, out ToneMapping tone))
                {
                    item.Visibility = tone.IsSupportedBy(p.VideoOutput) ? Visibility.Visible : Visibility.Collapsed;
                }
            }

            SelectTag(ToneMappingCombo, p.ToneMapping.ResolveFor(p.VideoOutput).ToString());
        }
        finally
        {
            _loading = wasLoadingTone;
        }

        ToneMappingCard.Description = p.VideoOutput == VideoOutputMode.GpuNext
            ? "Algorithm used when converting HDR video for SDR displays. Auto selects spline on gpu-next."
            : "Auto selects bt.2390 on gpu. spline and bt.2446a require gpu-next.";

        bool canInterpolate = p.DisplayResample;
        InterpolationCard.IsEnabled = canInterpolate;
        InterpolationCard.Opacity = canInterpolate ? 1.0 : 0.55;
        InterpolationCard.Description = canInterpolate
            ? "Blends frames for smoother motion on mismatched refresh rates."
            : "Requires Sync to display refresh rate enabled.";

        bool filterActive = canInterpolate && p.Interpolation;
        InterpolationFilterCard.IsEnabled = filterActive;
        InterpolationFilterCard.Opacity = filterActive ? 1.0 : 0.55;
        InterpolationFilterCard.Description = filterActive
            ? "Temporal filter (tscale) used when blending frames. Oversample reduces judder without heavy smoothing."
            : "Requires Motion interpolation enabled.";

        SetFadeVisible(EdgeGradientOpacityCard, p.OsdLayout == OsdLayoutMode.EdgeGradient, animate);
        SetFadeVisible(PanelSurfaceOpacityCard, p.OsdLayout != OsdLayoutMode.EdgeGradient, animate);
        SetFadeVisible(FloatingPillLengthCard, p.OsdLayout == OsdLayoutMode.FloatingPill, animate);

        ChipShaders.IsEnabled = true;
        ChipShaders.Opacity = 1.0;
        ToolTipService.SetToolTip(ChipShaders, "Show or hide the Shaders button in the OSD");

        bool statsAutoHide = p.StatsDisplayMode == StatsDisplayMode.AutoHide;
        StatsDelayCard.IsEnabled = statsAutoHide;
        StatsDelayCard.Opacity = statsAutoHide ? 1.0 : 0.55;
        StatsDelayCard.Description = statsAutoHide
            ? "Seconds before the stats overlay auto-hides."
            : "Requires Display mode set to Auto-hide.";

        bool showSubAudioToggle = !string.IsNullOrWhiteSpace(p.SubLangExceptions);
        SetFadeVisible(UpdateSubsOnAudioChangeCard, showSubAudioToggle, animate);

        bool showContextMenuChips = p.RightClickAction == ClickGestureAction.ContextMenu;
        SetFadeVisible(RightClickMenuCard, showContextMenuChips, animate);
    }

    private void SetFadeVisible(UIElement element, bool visible, bool animate)
    {
        element.OpacityTransition ??= new ScalarTransition { Duration = FadeDuration };

        int version = _fadeVersions.TryGetValue(element, out int current) ? current + 1 : 1;
        _fadeVersions[element] = version;

        if (!animate)
        {
            element.Opacity = visible ? 1 : 0;
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        if (visible)
        {
            if (element.Visibility == Visibility.Visible && element.Opacity >= 0.99)
                return;

            if (element.Visibility != Visibility.Visible)
            {
                element.Opacity = 0;
                element.Visibility = Visibility.Visible;
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_isClosed && _fadeVersions.TryGetValue(element, out int latest) && latest == version)
                    element.Opacity = 1;
            });
            return;
        }

        if (element.Visibility != Visibility.Visible)
            return;

        element.Opacity = 0;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = FadeDuration;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_isClosed && _fadeVersions.TryGetValue(element, out int latest) && latest == version)
                element.Visibility = Visibility.Collapsed;
        };
        timer.Start();
    }

    private void UpdateResetButtons(Preferences p)
    {
        foreach (ResettableSetting setting in _resettables)
            setting.ResetButton.IsEnabled = !setting.IsDefault(p);
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        ResettableSetting? setting = _resettables.FirstOrDefault(s => ReferenceEquals(s.ResetButton, sender));
        if (setting is null)
            return;

        Preferences next = _store.Update(setting.ResetTransform);
        Refresh(next);
    }

    private void SettingsWindow_Closed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        if (_statusRefreshTimer is not null)
        {
            _statusRefreshTimer.Stop();
            _statusRefreshTimer.Tick -= OnStatusRefreshTick;
            _statusRefreshTimer = null;
        }

        _store.Changed -= OnStoreChanged;
        Closed -= SettingsWindow_Closed;
    }

    private void WireLanguageTextBox(
        TextBox box,
        Button applyButton,
        FontIcon errorGlyph,
        Func<Preferences, string> getSaved,
        Func<Preferences, string, Preferences> withValue,
        Action<Preferences>? onCommitted = null)
    {
        void Commit()
        {
            IsoLanguageValidationResult result = IsoLanguageValidator.ValidateList(box.Text);
            if (!result.IsValid)
            {
                ShowLangErrorGlyph(errorGlyph, result);
                applyButton.IsEnabled = true;
                box.Focus(FocusState.Programmatic);
                return;
            }

            errorGlyph.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(errorGlyph, null);
            Preferences updated = UpdatePref(p => withValue(p, result.NormalizedValue));
            onCommitted?.Invoke(updated);

            bool prevLoading = _loading;
            _loading = true;
            try
            {
                box.Text = result.NormalizedValue;
            }
            finally
            {
                _loading = prevLoading;
            }

            applyButton.IsEnabled = false;
            SettingsNav.Focus(FocusState.Programmatic);
        }

        box.TextChanged += (_, _) =>
        {
            if (_loading)
                return;

            string saved = getSaved(_store.Current);
            bool isDirty = !string.Equals(box.Text.Trim(), saved, StringComparison.Ordinal);
            applyButton.IsEnabled = isDirty;
            errorGlyph.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(errorGlyph, null);
        };

        applyButton.Click += (_, _) => Commit();

        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                Commit();
            }
            else if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                bool prevLoading = _loading;
                _loading = true;
                try
                {
                    box.Text = getSaved(_store.Current);
                }
                finally
                {
                    _loading = prevLoading;
                }

                errorGlyph.Visibility = Visibility.Collapsed;
                ToolTipService.SetToolTip(errorGlyph, null);
                applyButton.IsEnabled = false;
                SettingsNav.Focus(FocusState.Programmatic);
            }
        };
    }

    private static void ShowLangErrorGlyph(FontIcon glyph, IsoLanguageValidationResult result)
    {
        glyph.Glyph = "\uE7BA";
        glyph.Foreground = Application.Current?.Resources?["SystemFillColorCriticalBrush"] as Microsoft.UI.Xaml.Media.Brush
            ?? new Microsoft.UI.Xaml.Media.SolidColorBrush(global::Windows.UI.Color.FromArgb(0xFF, 0xC4, 0x2B, 0x1C));
        ToolTipService.SetToolTip(glyph, $"Invalid ISO code(s): {string.Join(", ", result.InvalidTokens)}");
        glyph.Visibility = Visibility.Visible;
    }

    private void WireChips(BoolChipBinding[] bindings)
    {
        foreach (BoolChipBinding binding in bindings)
            WireChip(binding.Chip, binding.Setter);
    }

    private void TrackResetChips(Button resetButton, BoolChipBinding[] bindings)
    {
        TrackReset(
            resetButton,
            p =>
            {
                foreach (BoolChipBinding binding in bindings)
                {
                    if (binding.Getter(p) != binding.Getter(Defaults))
                        return false;
                }
                return true;
            },
            p =>
            {
                Preferences updated = p;
                foreach (BoolChipBinding binding in bindings)
                    updated = binding.Setter(updated, binding.Getter(Defaults));
                return updated;
            });
    }

    private static string LabelFor(ShortcutAction action) => ShortcutCatalog.GetActionLabel(action);

    private static bool IsModifierKey(VirtualKey key) =>
        key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
            or VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
            or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
            or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private static void SelectTag(ComboBox combo, string tag) =>
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase));

    private static bool TryGetString(ComboBox combo, out string value)
    {
        value = string.Empty;
        if (combo.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            value = tag;
            return true;
        }

        return false;
    }

    private static bool TryGetInt(ComboBox combo, out int value)
    {
        value = 0;
        return TryGetString(combo, out string tag) &&
               int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryGetEnum<T>(ComboBox combo, out T value) where T : struct, Enum
    {
        value = default;
        return TryGetString(combo, out string tag) && Enum.TryParse(tag, out value);
    }
}
