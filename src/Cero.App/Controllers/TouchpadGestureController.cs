using Cero.App.Windows;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Native.Win32;
using Cero.Platform;

namespace Cero.App.Controllers;

/// <summary>
/// Uses foreground Win32 Raw Input (RIM_TYPEHID touchpad vs RIM_TYPEMOUSE wheel) to normalize
/// Precision Touchpad scroll direction to match mouse wheel (up = volume up, right = seek forward)
/// regardless of Windows natural scrolling, and scales both with GestureSensitivityPercent.
/// </summary>
public sealed class TouchpadGestureController : IDisposable
{
    private const long TouchpadRefreshGapMs = 500;

    private readonly WindowChromeController _chrome;
    private readonly PreferencesStore _preferencesStore;
    private readonly TransportController _transport;
    private readonly VolumeController _volume;
    private readonly GestureStepAccumulator _touchpadAccumulator = new();
    private readonly GestureStepAccumulator _wheelAccumulator = new();

    private bool _rawInputRegistered;
    private bool _activeSourceIsTouchpad;
    private bool _isNaturalVertical = true;
    private bool _isNaturalHorizontal = true;
    private long _lastTouchpadHidMs;
    private bool _disposed;

    public TouchpadGestureController(
        WindowChromeController chrome,
        PreferencesStore preferencesStore,
        TransportController transport,
        VolumeController volume)
    {
        ArgumentNullException.ThrowIfNull(chrome);
        ArgumentNullException.ThrowIfNull(preferencesStore);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(volume);

        _chrome = chrome;
        _preferencesStore = preferencesStore;
        _transport = transport;
        _volume = volume;

        (_isNaturalVertical, _isNaturalHorizontal) = TouchpadSettings.GetNaturalScrollFlags();

        if (RawInputNative.RegisterMouseAndTouchpad(_chrome.Hwnd))
        {
            _rawInputRegistered = true;
            _chrome.RawInputHandler = OnRawInput;
        }
        else
        {
            AppLog.Warn(
                LogLayer.Native,
                nameof(TouchpadGestureController),
                "RegisterRawInputDevices failed; touchpad natural-scroll normalization disabled.");
        }
    }

    public bool HandleWheelDelta(bool isHorizontal, int delta, bool shiftDown)
    {
        if (_disposed || delta == 0)
            return false;

        Preferences prefs = _preferencesStore.Current;
        WheelGestureAction action = isHorizontal
            ? prefs.HorizontalWheelAction
            : (shiftDown ? prefs.ShiftWheelAction : prefs.MouseWheelAction);
        if (action == WheelGestureAction.Off)
            return false;

        bool isTouchpad = _activeSourceIsTouchpad;
        int normalizedDelta = GestureStepAccumulator.NormalizeDelta(
            isHorizontal,
            delta,
            isTouchpad,
            _isNaturalVertical,
            _isNaturalHorizontal);

        GestureStepAccumulator accumulator = isTouchpad ? _touchpadAccumulator : _wheelAccumulator;
        double threshold = GestureStepAccumulator.WheelThresholdDelta(prefs.GestureSensitivityPercent);
        int steps = accumulator.Accumulate(isHorizontal, normalizedDelta, threshold, Environment.TickCount64);
        if (steps == 0)
            return true;

        switch (action)
        {
            case WheelGestureAction.Volume:
                _volume.AdjustVolume(steps * prefs.VolumeStepPercent);
                break;
            case WheelGestureAction.Seek:
                _transport.SeekSteps(steps);
                break;
        }

        return true;
    }

    private void OnRawInput(IntPtr hRawInput)
    {
        if (_disposed)
            return;

        RawWheelSource source = RawInputNative.ClassifyWheelInput(hRawInput);
        if (source == RawWheelSource.TouchpadHid)
        {
            long now = Environment.TickCount64;
            if (now - _lastTouchpadHidMs > TouchpadRefreshGapMs)
                (_isNaturalVertical, _isNaturalHorizontal) = TouchpadSettings.GetNaturalScrollFlags();

            _lastTouchpadHidMs = now;
            _activeSourceIsTouchpad = true;
        }
        else if (source == RawWheelSource.MouseWheel)
        {
            _activeSourceIsTouchpad = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_chrome.RawInputHandler == OnRawInput)
            _chrome.RawInputHandler = null;

        if (_rawInputRegistered)
        {
            _rawInputRegistered = false;
            RawInputNative.UnregisterMouseAndTouchpad();
        }
    }
}
