using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cero.Core.Preferences;

namespace Cero.App.Windows.Settings.Pages;

public sealed partial class InterfaceSettingsPage : UserControl, ISettingsPage
{
    private readonly SettingsPageControls _controls = new();
    private SettingsPageContext? _ctx;
    private BoolChipBinding[] _osdButtonChips = [];

    public InterfaceSettingsPage()
    {
        InitializeComponent();
    }

    internal void Initialize(SettingsPageContext ctx)
    {
        _ctx = ctx;

        OsdLayoutCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(OsdLayoutCombo, out OsdLayoutMode layout))
            {
                Preferences updated = ctx.UpdatePref(p => p with { OsdLayout = layout });
                UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
            }
        };
        _controls.WireSlider(ctx, EdgeGradientOpacitySlider, EdgeGradientOpacityValue, v => $"{(int)Math.Round(v)}%",
            (p, v) => p with { EdgeGradientOpacityPercent = (int)Math.Round(v) });
        _controls.WireSlider(ctx, PanelSurfaceOpacitySlider, PanelSurfaceOpacityValue, v => $"{(int)Math.Round(v)}%",
            (p, v) => p with { PanelSurfaceOpacityPercent = (int)Math.Round(v) });
        _controls.WireSlider(ctx, FloatingPillLengthSlider, FloatingPillLengthValue, v => $"{(int)Math.Round(v)}%",
            (p, v) => p with { FloatingPillLengthPercent = (int)Math.Round(v) });
        IconStyleCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(IconStyleCombo, out IconStyleMode iconStyle))
                ctx.UpdatePref(p => p with { IconStyle = iconStyle });
        };
        ShowChapterToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { ShowChapterInTitleBar = ShowChapterToggle.IsOn });
        ShowSeekThumbnailsToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { ShowSeekThumbnails = ShowSeekThumbnailsToggle.IsOn });
        KeepOsdOnPauseToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { KeepOsdOnPause = KeepOsdOnPauseToggle.IsOn });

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
            new(ChipLoop, p => p.ShowLoopButton, (p, v) => p with { ShowLoopButton = v }),
            new(ChipScreenshot, p => p.ShowScreenshotButton, (p, v) => p with { ShowScreenshotButton = v }),
            new(ChipShaders, p => p.ShowShadersButton, (p, v) => p with { ShowShadersButton = v }),
            new(ChipPlaylist, p => p.ShowPlaylistButton, (p, v) => p with { ShowPlaylistButton = v }),
            new(ChipMiniPlayer, p => p.ShowMiniPlayerButton, (p, v) => p with { ShowMiniPlayerButton = v }),
            new(ChipAlwaysOnTop, p => p.ShowAlwaysOnTopButton, (p, v) => p with { ShowAlwaysOnTopButton = v }),
            new(ChipFullscreen, p => p.ShowFullscreenButton, (p, v) => p with { ShowFullscreenButton = v })
        ];
        SettingsPageHelpers.WireChips(ctx, _osdButtonChips);

        _controls.WireSlider(ctx, OsdDelaySlider, OsdDelayValue, v => $"{v:0.0}s",
            (p, v) => p with { OsdHideDelaySeconds = v });
        _controls.WireSlider(ctx, CursorDelaySlider, CursorDelayValue, v => $"{v:0.0}s",
            (p, v) => p with { CursorHideDelaySeconds = v });
        _controls.WireSlider(ctx, ToastDelaySlider, ToastDelayValue, v => $"{v:0.0}s",
            (p, v) => p with { ToastHideDelaySeconds = v });
        StatsModeRadios.SelectionChanged += (_, _) =>
        {
            StatsDisplayMode mode = StatsModeRadios.SelectedIndex == 1
                ? StatsDisplayMode.AutoHide
                : StatsDisplayMode.Toggle;
            Preferences updated = ctx.UpdatePref(p => p with { StatsDisplayMode = mode });
            UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
        };
        _controls.WireSlider(ctx, StatsDelaySlider, StatsDelayValue, v => $"{(int)v}s",
            (p, v) => p with { StatsHideDelaySeconds = v });

        Preferences defaults = SettingsPageHelpers.Defaults;
        _controls.TrackReset(OsdLayoutReset, p => p.OsdLayout == defaults.OsdLayout,
            p => p with { OsdLayout = defaults.OsdLayout });
        _controls.TrackReset(EdgeGradientOpacityReset, p => p.EdgeGradientOpacityPercent == defaults.EdgeGradientOpacityPercent,
            p => p with { EdgeGradientOpacityPercent = defaults.EdgeGradientOpacityPercent });
        _controls.TrackReset(PanelSurfaceOpacityReset, p => p.PanelSurfaceOpacityPercent == defaults.PanelSurfaceOpacityPercent,
            p => p with { PanelSurfaceOpacityPercent = defaults.PanelSurfaceOpacityPercent });
        _controls.TrackReset(FloatingPillLengthReset, p => p.FloatingPillLengthPercent == defaults.FloatingPillLengthPercent,
            p => p with { FloatingPillLengthPercent = defaults.FloatingPillLengthPercent });
        _controls.TrackReset(IconStyleReset, p => p.IconStyle == defaults.IconStyle,
            p => p with { IconStyle = defaults.IconStyle });
        _controls.TrackReset(ShowChapterReset, p => p.ShowChapterInTitleBar == defaults.ShowChapterInTitleBar,
            p => p with { ShowChapterInTitleBar = defaults.ShowChapterInTitleBar });
        _controls.TrackReset(ShowSeekThumbnailsReset, p => p.ShowSeekThumbnails == defaults.ShowSeekThumbnails,
            p => p with { ShowSeekThumbnails = defaults.ShowSeekThumbnails });
        _controls.TrackReset(KeepOsdOnPauseReset, p => p.KeepOsdOnPause == defaults.KeepOsdOnPause,
            p => p with { KeepOsdOnPause = defaults.KeepOsdOnPause });
        _controls.TrackReset(OsdDelayReset, p => Math.Abs(p.OsdHideDelaySeconds - defaults.OsdHideDelaySeconds) < 0.001,
            p => p with { OsdHideDelaySeconds = defaults.OsdHideDelaySeconds });
        _controls.TrackReset(CursorDelayReset, p => Math.Abs(p.CursorHideDelaySeconds - defaults.CursorHideDelaySeconds) < 0.001,
            p => p with { CursorHideDelaySeconds = defaults.CursorHideDelaySeconds });
        _controls.TrackReset(ToastDelayReset, p => Math.Abs(p.ToastHideDelaySeconds - defaults.ToastHideDelaySeconds) < 0.001,
            p => p with { ToastHideDelaySeconds = defaults.ToastHideDelaySeconds });
        _controls.TrackReset(StatsModeReset, p => p.StatsDisplayMode == defaults.StatsDisplayMode,
            p => p with { StatsDisplayMode = defaults.StatsDisplayMode });
        _controls.TrackReset(StatsDelayReset, p => Math.Abs(p.StatsHideDelaySeconds - defaults.StatsHideDelaySeconds) < 0.001,
            p => p with { StatsHideDelaySeconds = defaults.StatsHideDelaySeconds });
        _controls.TrackResetChips(OsdButtonsReset, _osdButtonChips);
    }

    public void Refresh(Preferences p)
    {
        SettingsPageHelpers.SelectTag(OsdLayoutCombo, p.OsdLayout.ToString());
        EdgeGradientOpacitySlider.Value = p.EdgeGradientOpacityPercent;
        PanelSurfaceOpacitySlider.Value = p.PanelSurfaceOpacityPercent;
        FloatingPillLengthSlider.Value = p.FloatingPillLengthPercent;
        SettingsPageHelpers.SelectTag(IconStyleCombo, p.IconStyle.ToString());
        ShowChapterToggle.IsOn = p.ShowChapterInTitleBar;
        ShowSeekThumbnailsToggle.IsOn = p.ShowSeekThumbnails;
        KeepOsdOnPauseToggle.IsOn = p.KeepOsdOnPause;
        foreach (BoolChipBinding binding in _osdButtonChips)
            binding.Chip.IsChecked = binding.Getter(p);
        OsdDelaySlider.Value = p.OsdHideDelaySeconds;
        CursorDelaySlider.Value = p.CursorHideDelaySeconds;
        ToastDelaySlider.Value = p.ToastHideDelaySeconds;
        StatsModeRadios.SelectedIndex = p.StatsDisplayMode == StatsDisplayMode.AutoHide ? 1 : 0;
        StatsDelaySlider.Value = p.StatsHideDelaySeconds;
    }

    public void UpdateResetButtons(Preferences p) => _controls.UpdateResetButtons(p);

    public void UpdateConditionalCards(Preferences p, bool animate)
    {
        if (_ctx is null)
            return;

        _ctx.SetFadeVisible(EdgeGradientOpacityCard, p.OsdLayout == OsdLayoutMode.EdgeGradient, animate);
        _ctx.SetFadeVisible(PanelSurfaceOpacityCard, p.OsdLayout != OsdLayoutMode.EdgeGradient, animate);
        _ctx.SetFadeVisible(FloatingPillLengthCard, p.OsdLayout == OsdLayoutMode.FloatingPill, animate);

        ChipShaders.IsEnabled = true;
        ChipShaders.Opacity = 1.0;
        ToolTipService.SetToolTip(ChipShaders, "Show or hide the Shaders button in the OSD");

        bool statsAutoHide = p.StatsDisplayMode == StatsDisplayMode.AutoHide;
        StatsDelayCard.IsEnabled = statsAutoHide;
        StatsDelayCard.Opacity = statsAutoHide ? 1.0 : 0.55;
        StatsDelayCard.Description = statsAutoHide
            ? "Seconds before the stats overlay auto-hides."
            : "Requires Display mode set to Auto-hide.";
    }

    public void UpdateSliderLabels() => _controls.UpdateSliderLabels();

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not null)
            _controls.HandleResetClick(sender, _ctx);
    }
}

