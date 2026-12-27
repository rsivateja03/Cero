using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.App.State;
using Cero.Core.Persistence;
using Cero.Core.Preferences;

namespace Cero.App.Controllers;

/// <summary>Owns volume slider, mute toggle, 4-state icon glyph, echo guard, DefaultVolume, and MaxVolume.</summary>
public sealed class VolumeController : IDisposable
{
    private readonly IMediaEngine _engine;
    private readonly PlayerSession _session;
    private readonly PreferencesStore _preferencesStore;
    private readonly DispatcherQueue _dispatcher;
    private readonly Slider _volumeSlider;
    private readonly ContentControl _volumeIconHost;
    private readonly ToastController _toast;

    private IconStyleMode _iconStyle = IconStyleMode.Outlined;
    private bool _isUpdatingFromEngine;
    private bool _disposed;

    public VolumeController(
        IMediaEngine engine,
        PlayerSession session,
        PreferencesStore preferencesStore,
        DispatcherQueue dispatcher,
        Slider volumeSlider,
        ContentControl volumeIconHost,
        ToastController toast)
    {
        _engine = engine;
        _session = session;
        _preferencesStore = preferencesStore;
        _dispatcher = dispatcher;
        _volumeSlider = volumeSlider;
        _volumeIconHost = volumeIconHost;
        _toast = toast;

        _volumeSlider.ValueChanged += OnSliderValueChanged;
        _engine.VolumeChanged += OnEngineVolumeChanged;
        _engine.MuteChanged += OnEngineMuteChanged;
    }

    public void SetIconStyle(IconStyleMode style)
    {
        _iconStyle = style;
        UpdateIcon();
    }

    public void ApplyStartupVolume()
    {
        var prefs = _preferencesStore.Current;
        ApplyMaxVolume(prefs.MaxVolume);

        double initial = Math.Clamp(prefs.DefaultVolume, 0, prefs.MaxVolume);
        _session.Volume = initial;
        SetSliderSilently(initial);
        UpdateIcon();
        _engine.SetVolume(initial);
    }

    public void ApplyMaxVolume(int maxVolume)
    {
        int clamped = Math.Clamp(maxVolume, 100, 150);
        _isUpdatingFromEngine = true;
        try
        {
            _volumeSlider.Maximum = clamped;
            if (_session.Volume > clamped)
            {
                _session.Volume = clamped;
                _volumeSlider.Value = clamped;
                _engine.SetVolume(clamped);
            }
        }
        finally
        {
            _isUpdatingFromEngine = false;
        }
    }

    public void ToggleMute()
    {
        if (_disposed || !_session.HasMedia)
            return;

        bool nextMuted = !_session.IsMuted;
        _session.IsMuted = nextMuted;
        _engine.SetMute(nextMuted);
        UpdateIcon();
        _toast.Show(nextMuted ? "Muted" : $"Volume {(int)Math.Round(_session.Volume)}%", icon: nextMuted ? AppIconId.VolumeMute : AppIconId.VolumeHigh);
    }

    public void AdjustVolume(double delta)
    {
        if (_disposed || !_session.HasMedia)
            return;

        double max = _preferencesStore.Current.MaxVolume;
        double next = Math.Clamp(Math.Round(_session.Volume + delta), 0, max);
        _session.Volume = next;
        SetSliderSilently(next);
        _engine.SetVolume(next);

        if (_session.IsMuted && next > 0)
        {
            _session.IsMuted = false;
            _engine.SetMute(false);
        }

        UpdateIcon();
        _toast.Show($"Volume {(int)Math.Round(next)}%", icon: delta >= 0 ? AppIconId.Add : AppIconId.Subtract);
    }

    private void OnSliderValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_isUpdatingFromEngine || _disposed)
            return;

        double next = Math.Clamp(e.NewValue, 0, _preferencesStore.Current.MaxVolume);
        _session.Volume = next;
        _engine.SetVolume(next);

        if (_session.IsMuted && next > 0)
        {
            _session.IsMuted = false;
            _engine.SetMute(false);
        }

        UpdateIcon();
    }

    private void OnEngineVolumeChanged(double volume)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed || !double.IsFinite(volume))
                return;

            _session.Volume = volume;
            SetSliderSilently(Math.Clamp(volume, _volumeSlider.Minimum, _volumeSlider.Maximum));
            UpdateIcon();
        });
    }

    private void OnEngineMuteChanged(bool isMuted)
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed)
                return;

            _session.IsMuted = isMuted;
            UpdateIcon();
        });
    }

    private void SetSliderSilently(double value)
    {
        _isUpdatingFromEngine = true;
        try
        {
            _volumeSlider.Value = value;
        }
        finally
        {
            _isUpdatingFromEngine = false;
        }
    }

    private void UpdateIcon()
    {
        AppIconId icon;
        if (_session.IsMuted || _session.Volume <= 0.1)
            icon = AppIconId.VolumeMute;
        else if (_session.Volume < 34)
            icon = AppIconId.VolumeLow;
        else if (_session.Volume < 67)
            icon = AppIconId.VolumeMed;
        else
            icon = AppIconId.VolumeHigh;

        AppIcons.Apply(_volumeIconHost, icon, _iconStyle);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _volumeSlider.ValueChanged -= OnSliderValueChanged;
        _engine.VolumeChanged -= OnEngineVolumeChanged;
        _engine.MuteChanged -= OnEngineMuteChanged;
    }
}

