using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Cero.Core.Diagnostics;
using Cero.Core.Playback;
using Cero.Core.Preferences;

namespace Cero.App.Windows.Settings.Pages;

public sealed partial class PlaybackSettingsPage : UserControl, ISettingsPage
{
    private readonly SettingsPageControls _controls = new();
    private SettingsPageContext? _ctx;

    public PlaybackSettingsPage()
    {
        InitializeComponent();
    }

    internal void Initialize(SettingsPageContext ctx)
    {
        _ctx = ctx;

        SeekStepCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetInt(SeekStepCombo, out int seconds))
                ctx.UpdatePref(p => p with { SeekStepSeconds = seconds });
        };
        SeekFeedbackCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(SeekFeedbackCombo, out SeekFeedbackMode mode))
                ctx.UpdatePref(p => p with { SeekFeedback = mode });
        };
        HrSeekCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(HrSeekCombo, out HrSeekMode mode))
                ctx.UpdatePref(p => p with { HrSeek = mode });
        };
        EndOfPlaylistCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(EndOfPlaylistCombo, out EndOfPlaylistMode mode))
                ctx.UpdatePref(p => p with { EndOfPlaylist = mode });
        };
        ResumeToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { ResumeLastPosition = ResumeToggle.IsOn });
        ScreenshotFormatCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetEnum(ScreenshotFormatCombo, out ScreenshotFormat format))
            {
                Preferences updated = ctx.UpdatePref(p => p with { ScreenshotFormat = format });
                UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
            }
        };
        _controls.WireSlider(ctx, ScreenshotQualitySlider, ScreenshotQualityValue, v => $"{(int)Math.Round(v)}",
            (p, v) => p with { ScreenshotQuality = (int)Math.Round(v) });
        ScreenshotSubtitlesToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { ScreenshotIncludeSubtitles = ScreenshotSubtitlesToggle.IsOn });

        Preferences defaults = SettingsPageHelpers.Defaults;
        _controls.TrackReset(SeekStepReset, p => p.SeekStepSeconds == defaults.SeekStepSeconds,
            p => p with { SeekStepSeconds = defaults.SeekStepSeconds });
        _controls.TrackReset(SeekFeedbackReset, p => p.SeekFeedback == defaults.SeekFeedback,
            p => p with { SeekFeedback = defaults.SeekFeedback });
        _controls.TrackReset(HrSeekReset, p => p.HrSeek == defaults.HrSeek,
            p => p with { HrSeek = defaults.HrSeek });
        _controls.TrackReset(EndOfPlaylistReset, p => p.EndOfPlaylist == defaults.EndOfPlaylist,
            p => p with { EndOfPlaylist = defaults.EndOfPlaylist });
        _controls.TrackReset(ResumeReset, p => p.ResumeLastPosition == defaults.ResumeLastPosition,
            p => p with { ResumeLastPosition = defaults.ResumeLastPosition });
        _controls.TrackReset(ScreenshotFolderReset, p => string.IsNullOrEmpty(p.ScreenshotDirectory),
            p => p with { ScreenshotDirectory = string.Empty });
        _controls.TrackReset(ScreenshotFormatReset, p => p.ScreenshotFormat == defaults.ScreenshotFormat,
            p => p with { ScreenshotFormat = defaults.ScreenshotFormat });
        _controls.TrackReset(ScreenshotQualityReset, p => p.ScreenshotQuality == defaults.ScreenshotQuality,
            p => p with { ScreenshotQuality = defaults.ScreenshotQuality });
        _controls.TrackReset(ScreenshotSubtitlesReset, p => p.ScreenshotIncludeSubtitles == defaults.ScreenshotIncludeSubtitles,
            p => p with { ScreenshotIncludeSubtitles = defaults.ScreenshotIncludeSubtitles });
    }

    public void Refresh(Preferences p)
    {
        SettingsPageHelpers.SelectTag(SeekStepCombo, p.SeekStepSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        SettingsPageHelpers.SelectTag(SeekFeedbackCombo, p.SeekFeedback.ToString());
        SettingsPageHelpers.SelectTag(HrSeekCombo, p.HrSeek.ToString());
        SettingsPageHelpers.SelectTag(EndOfPlaylistCombo, p.EndOfPlaylist.ToString());
        ResumeToggle.IsOn = p.ResumeLastPosition;
        string folderLabel = string.IsNullOrWhiteSpace(p.ScreenshotDirectory)
            ? ScreenshotPathBuilder.DefaultDisplayFolder
            : p.ScreenshotDirectory;
        ScreenshotFolderText.Text = folderLabel;
        ToolTipService.SetToolTip(ScreenshotFolderText, folderLabel);
        SettingsPageHelpers.SelectTag(ScreenshotFormatCombo, p.ScreenshotFormat.ToString());
        ScreenshotQualitySlider.Value = p.ScreenshotQuality;
        ScreenshotSubtitlesToggle.IsOn = p.ScreenshotIncludeSubtitles;
        UpdateClearResumeButton();
    }

    public void UpdateResetButtons(Preferences p) => _controls.UpdateResetButtons(p);

    public void UpdateConditionalCards(Preferences p, bool animate)
    {
        if (_ctx is null)
            return;

        _ctx.SetFadeVisible(ScreenshotQualityCard, p.ScreenshotFormat != ScreenshotFormat.Png, animate);
    }

    public void UpdateSliderLabels() => _controls.UpdateSliderLabels();

    public void UpdateClearResumeButton()
    {
        if (_ctx is null)
            return;

        int count = _ctx.ResumeStore.Count;
        ClearResumeButton.Content = count > 0 ? $"Clear ({count} saved)" : "Clear (empty)";
        ClearResumeButton.IsEnabled = count > 0;
    }

    private void ClearResumeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is null)
            return;

        _ctx.ResumeStore.Clear();
        _ctx.ResumeStore.Flush();
        UpdateClearResumeButton();
    }

    private async void ScreenshotFolderBrowseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is null || _ctx.IsClosed())
            return;

        try
        {
            var picker = new FolderPicker(_ctx.OwnerWindowId);
            PickFolderResult? folder = await picker.PickSingleFolderAsync();
            if (folder is null || string.IsNullOrWhiteSpace(folder.Path) || _ctx.IsClosed())
                return;

            _ctx.UpdatePref(p => p with { ScreenshotDirectory = folder.Path });
        }
        catch (Exception ex)
        {
            AppLog.Warn(nameof(PlaybackSettingsPage), "Failed to pick screenshot folder", ex);
        }
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not null)
            _controls.HandleResetClick(sender, _ctx);
    }
}

