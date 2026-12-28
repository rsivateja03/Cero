using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cero.Core.Playback;
using Cero.Core.Preferences;

namespace Cero.App.Windows.Settings.Pages;

public sealed partial class AudioSettingsPage : UserControl, ISettingsPage
{
    private readonly SettingsPageControls _controls = new();
    private SettingsPageContext? _ctx;
    private IReadOnlyList<AudioDeviceItem> _cachedAudioDevices = (AudioDeviceItem[])[new("auto", "System default")];
    private int _audioRefreshVersion;

    public AudioSettingsPage()
    {
        InitializeComponent();
    }

    internal void Initialize(SettingsPageContext ctx)
    {
        _ctx = ctx;

        _controls.WireSlider(ctx, DefaultVolumeSlider, DefaultVolumeValue, v => $"{(int)Math.Round(v)}%",
            (p, v) => p with { DefaultVolume = (int)Math.Round(v) });
        _controls.AddSliderLabel(() => MaxVolumeValue.Text = $"{(int)Math.Round(MaxVolumeSlider.Value)}%");
        MaxVolumeSlider.ValueChanged += (_, _) =>
        {
            MaxVolumeValue.Text = $"{(int)Math.Round(MaxVolumeSlider.Value)}%";
            if (ctx.IsLoading())
                return;

            Preferences updated = ctx.UpdatePref(p => p with { MaxVolume = (int)Math.Round(MaxVolumeSlider.Value) });
            ctx.RunSuppressed(() =>
            {
                DefaultVolumeSlider.Maximum = updated.MaxVolume;
                DefaultVolumeSlider.Value = updated.DefaultVolume;
                DefaultVolumeValue.Text = $"{updated.DefaultVolume}%";
            });
        };
        VolumeStepCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetInt(VolumeStepCombo, out int step))
                ctx.UpdatePref(p => p with { VolumeStepPercent = step });
        };
        AudioDelayStepCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetInt(AudioDelayStepCombo, out int ms))
                ctx.UpdatePref(p => p with { AudioDelayStepMs = ms });
        };
        AudioDeviceCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetString(AudioDeviceCombo, out string device))
                ctx.UpdatePref(p => p with { AudioDevice = device });
        };
        SettingsPageHelpers.WireLanguageTextBox(
            ctx,
            AudioLangBox,
            AudioLangApplyButton,
            AudioLangStatusGlyph,
            p => p.PreferredAudioLanguages,
            (p, normalized) => p with { PreferredAudioLanguages = normalized });
        NormalizeVolumeToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { NormalizeVolume = NormalizeVolumeToggle.IsOn });
        AudioPitchToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { AudioPitchCorrection = AudioPitchToggle.IsOn });
        PauseOnAudioDisconnectToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { PauseOnAudioDisconnect = PauseOnAudioDisconnectToggle.IsOn });

        Preferences defaults = SettingsPageHelpers.Defaults;
        _controls.TrackReset(DefaultVolumeReset, p => p.DefaultVolume == defaults.DefaultVolume,
            p => p with { DefaultVolume = defaults.DefaultVolume });
        _controls.TrackReset(MaxVolumeReset, p => p.MaxVolume == defaults.MaxVolume,
            p => p with { MaxVolume = defaults.MaxVolume });
        _controls.TrackReset(VolumeStepReset, p => p.VolumeStepPercent == defaults.VolumeStepPercent,
            p => p with { VolumeStepPercent = defaults.VolumeStepPercent });
        _controls.TrackReset(AudioDelayStepReset, p => p.AudioDelayStepMs == defaults.AudioDelayStepMs,
            p => p with { AudioDelayStepMs = defaults.AudioDelayStepMs });
        _controls.TrackReset(AudioDeviceReset, p => string.Equals(p.AudioDevice, defaults.AudioDevice, StringComparison.OrdinalIgnoreCase),
            p => p with { AudioDevice = defaults.AudioDevice });
        _controls.TrackReset(AudioLangReset, p => string.Equals(p.PreferredAudioLanguages, defaults.PreferredAudioLanguages, StringComparison.OrdinalIgnoreCase),
            p => p with { PreferredAudioLanguages = defaults.PreferredAudioLanguages });
        _controls.TrackReset(NormalizeVolumeReset, p => p.NormalizeVolume == defaults.NormalizeVolume,
            p => p with { NormalizeVolume = defaults.NormalizeVolume });
        _controls.TrackReset(AudioPitchReset, p => p.AudioPitchCorrection == defaults.AudioPitchCorrection,
            p => p with { AudioPitchCorrection = defaults.AudioPitchCorrection });
        _controls.TrackReset(PauseOnAudioDisconnectReset, p => p.PauseOnAudioDisconnect == defaults.PauseOnAudioDisconnect,
            p => p with { PauseOnAudioDisconnect = defaults.PauseOnAudioDisconnect });
    }

    public void Refresh(Preferences p)
    {
        MaxVolumeSlider.Value = p.MaxVolume;
        DefaultVolumeSlider.Maximum = p.MaxVolume;
        DefaultVolumeSlider.Value = p.DefaultVolume;
        SettingsPageHelpers.SelectTag(VolumeStepCombo, p.VolumeStepPercent.ToString(CultureInfo.InvariantCulture));
        SettingsPageHelpers.SelectTag(AudioDelayStepCombo, p.AudioDelayStepMs.ToString(CultureInfo.InvariantCulture));
        SyncAudioDeviceCombo(p.AudioDevice);
        AudioLangBox.Text = p.PreferredAudioLanguages;
        AudioLangApplyButton.IsEnabled = false;
        AudioLangStatusGlyph.Visibility = Visibility.Collapsed;
        ToolTipService.SetToolTip(AudioLangStatusGlyph, null);
        NormalizeVolumeToggle.IsOn = p.NormalizeVolume;
        AudioPitchToggle.IsOn = p.AudioPitchCorrection;
        PauseOnAudioDisconnectToggle.IsOn = p.PauseOnAudioDisconnect;
    }

    public void UpdateResetButtons(Preferences p) => _controls.UpdateResetButtons(p);

    public void UpdateConditionalCards(Preferences p, bool animate) { }

    public void UpdateSliderLabels() => _controls.UpdateSliderLabels();

    public void RefreshAudioDevicesAsync(string selectedDevice)
    {
        if (_ctx is not { } ctx)
            return;

        SyncAudioDeviceCombo(selectedDevice);
        int version = Interlocked.Increment(ref _audioRefreshVersion);
        _ = Task.Run(() =>
        {
            IReadOnlyList<AudioDeviceItem> devices = ctx.GetAudioDevices();
            ctx.Dispatcher.TryEnqueue(() =>
            {
                if (ctx.IsClosed() || version != Volatile.Read(ref _audioRefreshVersion))
                    return;

                _cachedAudioDevices = devices;
                SyncAudioDeviceCombo(ctx.Store.Current.AudioDevice);
            });
        });
    }

    private void SyncAudioDeviceCombo(string selectedDevice)
    {
        if (_ctx is not { } ctx)
            return;

        ctx.RunSuppressed(() =>
        {
            IReadOnlyList<AudioDeviceItem> devices = _cachedAudioDevices;
            AudioDeviceCombo.Items.Clear();

            ComboBoxItem? match = null;
            foreach (AudioDeviceItem device in devices)
            {
                var item = new ComboBoxItem { Content = device.Description, Tag = device.Name };
                AudioDeviceCombo.Items.Add(item);
                if (string.Equals(device.Name, selectedDevice, StringComparison.OrdinalIgnoreCase))
                    match = item;
            }

            if (match is null && !string.IsNullOrWhiteSpace(selectedDevice))
            {
                match = new ComboBoxItem { Content = $"{selectedDevice} (not connected)", Tag = selectedDevice };
                AudioDeviceCombo.Items.Add(match);
            }

            AudioDeviceCombo.SelectedItem = match ?? AudioDeviceCombo.Items.FirstOrDefault();
        });
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not null)
            _controls.HandleResetClick(sender, _ctx);
    }
}

