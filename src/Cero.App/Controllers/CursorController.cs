using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Cero.App.Controls;
using Cero.App.State;
using Cero.Core.Diagnostics;
using Cero.Native.Win32;
using WinRT;

namespace Cero.App.Controllers;

/// <summary>
/// Auto-hides and restores the cursor strictly over the video-surface CursorHostGrid using an in-memory
/// blank HCURSOR wrapped via IInputCursorStaticsInterop::CreateFromHCursor (Native AOT-safe, zero reflection).
/// </summary>
public sealed class CursorController : IDisposable
{
    private readonly CursorHostGrid _host;
    private readonly PlayerSession _session;
    private readonly Func<bool> _isHeldVisible;
    private readonly DispatcherTimer _hideTimer;
    private readonly InputSystemCursor _arrowCursor;
    private readonly IntPtr _blankHCursor;
    private readonly InputCursor? _blankCursor;

    private bool _isHidden;
    private bool _disposed;

    public CursorController(
        CursorHostGrid host,
        PlayerSession session,
        Func<bool> isHeldVisible)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(isHeldVisible);

        _host = host;
        _session = session;
        _isHeldVisible = isHeldVisible;

        _arrowCursor = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
        _blankHCursor = CursorNative.CreateBlankCursor();
        _blankCursor = TryCreateBlankInputCursor(_blankHCursor);

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.0) };
        _hideTimer.Tick += OnHideTick;

        _host.SetCursor(_arrowCursor);
    }

    public void SetHideDelay(double seconds)
    {
        double clamped = double.IsFinite(seconds) ? Math.Clamp(seconds, 0.5, 8.0) : 2.0;
        _hideTimer.Interval = TimeSpan.FromSeconds(clamped);
        if (_hideTimer.IsEnabled)
        {
            _hideTimer.Stop();
            _hideTimer.Start();
        }
    }

    public void NotifyPointerActivity()
    {
        if (_disposed)
            return;

        ShowCursor();
        _hideTimer.Stop();

        if (CanHideNow())
            _hideTimer.Start();
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        if (!CanHideNow())
        {
            _hideTimer.Stop();
            ShowCursor();
            return;
        }

        if (!_isHidden && !_hideTimer.IsEnabled)
            _hideTimer.Start();
    }

    public void ForceVisible()
    {
        if (_disposed)
            return;

        _hideTimer.Stop();
        ShowCursor();
    }

    private void OnHideTick(object? sender, object e)
    {
        _hideTimer.Stop();
        if (_disposed || !CanHideNow() || _blankCursor is null)
            return;

        _isHidden = true;
        _host.SetCursor(_blankCursor);
    }

    private void ShowCursor()
    {
        if (!_isHidden)
            return;

        _isHidden = false;
        _host.SetCursor(_arrowCursor);
    }

    private bool CanHideNow() =>
        _session.HasMedia && !_session.IsPaused && !_isHeldVisible();

    private static InputCursor? TryCreateBlankInputCursor(IntPtr hCursor)
    {
        if (hCursor == IntPtr.Zero)
        {
            AppLog.Warn(LogLayer.Native, nameof(CursorController), "CreateBlankCursor returned zero; cursor auto-hide disabled.");
            return null;
        }

        if (!CursorNative.TryCreateInputCursorFromHCursor(hCursor, out IntPtr abiPtr, out string? failureReason))
        {
            AppLog.Warn(LogLayer.Native, nameof(CursorController), $"{failureReason} Cursor auto-hide disabled.");
            return null;
        }

        try
        {
            return MarshalInspectable<InputCursor>.FromAbi(abiPtr);
        }
        finally
        {
            _ = Marshal.Release(abiPtr);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _hideTimer.Stop();
        _hideTimer.Tick -= OnHideTick;

        _isHidden = false;
        _host.SetCursor(null);
        _blankCursor?.Dispose();
        if (_blankHCursor != IntPtr.Zero)
            _ = CursorNative.DestroyCursor(_blankHCursor);
        _arrowCursor.Dispose();
    }
}
