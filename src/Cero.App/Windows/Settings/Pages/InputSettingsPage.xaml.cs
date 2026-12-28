using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cero.Core.Preferences;

namespace Cero.App.Windows.Settings.Pages;

public sealed partial class InputSettingsPage : UserControl, ISettingsPage
{
    private readonly SettingsPageControls _controls = new();
    private SettingsPageContext? _ctx;
    private BoolChipBinding[] _ctxMenuChips = [];

    public InputSettingsPage()
    {
        InitializeComponent();
    }

    internal void Initialize(SettingsPageContext ctx)
    {
        _ctx = ctx;

        MouseWheelCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(MouseWheelCombo, out WheelGestureAction action))
                ctx.UpdatePref(p => p with { MouseWheelAction = action });
        };
        ShiftWheelCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(ShiftWheelCombo, out WheelGestureAction action))
                ctx.UpdatePref(p => p with { ShiftWheelAction = action });
        };
        HorizontalWheelCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(HorizontalWheelCombo, out WheelGestureAction action))
                ctx.UpdatePref(p => p with { HorizontalWheelAction = action });
        };
        _controls.WireSlider(ctx, GestureSensitivitySlider, GestureSensitivityValue, v => $"{(int)v}%",
            (p, v) => p with { GestureSensitivityPercent = (int)v });
        RightClickCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(RightClickCombo, out ClickGestureAction action))
            {
                Preferences updated = ctx.UpdatePref(p => p with { RightClickAction = action });
                UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
            }
        };
        MiddleClickCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(MiddleClickCombo, out ClickGestureAction action))
                ctx.UpdatePref(p => p with { MiddleClickAction = action });
        };
        DoubleClickCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(DoubleClickCombo, out ClickGestureAction action))
                ctx.UpdatePref(p => p with { DoubleClickAction = action });
        };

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
        SettingsPageHelpers.WireChips(ctx, _ctxMenuChips);

        Preferences defaults = SettingsPageHelpers.Defaults;
        _controls.TrackReset(MouseWheelReset, p => p.MouseWheelAction == defaults.MouseWheelAction,
            p => p with { MouseWheelAction = defaults.MouseWheelAction });
        _controls.TrackReset(ShiftWheelReset, p => p.ShiftWheelAction == defaults.ShiftWheelAction,
            p => p with { ShiftWheelAction = defaults.ShiftWheelAction });
        _controls.TrackReset(HorizontalWheelReset, p => p.HorizontalWheelAction == defaults.HorizontalWheelAction,
            p => p with { HorizontalWheelAction = defaults.HorizontalWheelAction });
        _controls.TrackReset(GestureSensitivityReset, p => p.GestureSensitivityPercent == defaults.GestureSensitivityPercent,
            p => p with { GestureSensitivityPercent = defaults.GestureSensitivityPercent });
        _controls.TrackReset(RightClickReset, p => p.RightClickAction == defaults.RightClickAction,
            p => p with { RightClickAction = defaults.RightClickAction });
        _controls.TrackReset(MiddleClickReset, p => p.MiddleClickAction == defaults.MiddleClickAction,
            p => p with { MiddleClickAction = defaults.MiddleClickAction });
        _controls.TrackReset(DoubleClickReset, p => p.DoubleClickAction == defaults.DoubleClickAction,
            p => p with { DoubleClickAction = defaults.DoubleClickAction });
        _controls.TrackResetChips(CtxMenuReset, _ctxMenuChips);
    }

    public void Refresh(Preferences p)
    {
        SettingsPageHelpers.SelectTag(MouseWheelCombo, p.MouseWheelAction.ToString());
        SettingsPageHelpers.SelectTag(ShiftWheelCombo, p.ShiftWheelAction.ToString());
        SettingsPageHelpers.SelectTag(HorizontalWheelCombo, p.HorizontalWheelAction.ToString());
        GestureSensitivitySlider.Value = p.GestureSensitivityPercent;
        SettingsPageHelpers.SelectTag(RightClickCombo, p.RightClickAction.ToString());
        SettingsPageHelpers.SelectTag(MiddleClickCombo, p.MiddleClickAction.ToString());
        SettingsPageHelpers.SelectTag(DoubleClickCombo, p.DoubleClickAction.ToString());
        foreach (BoolChipBinding binding in _ctxMenuChips)
            binding.Chip.IsChecked = binding.Getter(p);
    }

    public void UpdateResetButtons(Preferences p) => _controls.UpdateResetButtons(p);

    public void UpdateConditionalCards(Preferences p, bool animate)
    {
        if (_ctx is null)
            return;

        _ctx.SetFadeVisible(RightClickMenuCard, p.RightClickAction == ClickGestureAction.ContextMenu, animate);
    }

    public void UpdateSliderLabels() => _controls.UpdateSliderLabels();

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not null)
            _controls.HandleResetClick(sender, _ctx);
    }
}

