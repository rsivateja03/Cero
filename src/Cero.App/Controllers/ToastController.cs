using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cero.App.Controls;
using Cero.Core.Preferences;

namespace Cero.App.Controllers;

/// <summary>Controls the top-right transient toast notification pill with optional accent icon.</summary>
public sealed class ToastController : IDisposable
{
    private readonly Border _toastPill;
    private readonly ContentControl _toastIconHost;
    private readonly TextBlock _toastTextBlock;
    private readonly DispatcherTimer _hideTimer;
    private double _defaultDurationSeconds = 1.4;
    private IconStyleMode _iconStyle = IconStyleMode.Outlined;
    private AppIconId? _lastIcon;
    private bool _disposed;

    public ToastController(Border toastPill, ContentControl toastIconHost, TextBlock toastTextBlock)
    {
        _toastPill = toastPill;
        _toastIconHost = toastIconHost;
        _toastTextBlock = toastTextBlock;
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
        _hideTimer.Tick += OnHideTick;
    }

    public void SetInsets(double topInsetDip, double rightInsetDip = 16.0)
    {
        _toastPill.Margin = new Thickness(0, Math.Max(16.0, topInsetDip), Math.Max(8.0, rightInsetDip), 0);
    }

    public void SetIconStyle(IconStyleMode style)
    {
        _iconStyle = style;
        if (_lastIcon is AppIconId icon)
            AppIcons.Apply(_toastIconHost, icon, _iconStyle);
    }

    public void SetDefaultDuration(double seconds)
    {
        _defaultDurationSeconds = double.IsFinite(seconds) ? Math.Clamp(seconds, 0.5, 5.0) : 1.4;
        _hideTimer.Interval = TimeSpan.FromSeconds(_defaultDurationSeconds);
    }

    public void Show(string message, AppIconId? icon = null)
    {
        if (_disposed || string.IsNullOrWhiteSpace(message))
            return;

        _lastIcon = icon;
        if (icon is AppIconId id)
        {
            AppIcons.Apply(_toastIconHost, id, _iconStyle);
            _toastIconHost.Visibility = Visibility.Visible;
        }
        else
        {
            _toastIconHost.Visibility = Visibility.Collapsed;
        }

        string sanitized = ToastTextSanitizer.Sanitize(message);
        if (string.IsNullOrEmpty(sanitized))
            return;

        _toastTextBlock.Text = sanitized;
        _toastPill.Opacity = 1;

        _hideTimer.Stop();
        _hideTimer.Interval = TimeSpan.FromSeconds(_defaultDurationSeconds);
        _hideTimer.Start();
    }

    public void Hide()
    {
        _hideTimer.Stop();
        _toastPill.Opacity = 0;
    }

    private void OnHideTick(object? sender, object e) => Hide();

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _hideTimer.Stop();
        _hideTimer.Tick -= OnHideTick;
    }
}
