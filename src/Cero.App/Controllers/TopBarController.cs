using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Cero.App.State;
using Cero.Core.Preferences;
using Windows.UI;

namespace Cero.App.Controllers;

/// <summary>Controls the custom top-bar layout, drag strip, caption pill sizing, and slide+fade animation in lockstep with the OSD.</summary>
public sealed class TopBarController : IDisposable
{
    public const double ProximityHeightDip = 48.0;
    private const double FlushCaptionButtonWidth = 46.0;
    private const double FloatingCaptionButtonWidth = 38.0;
    private const float HiddenSlideOffsetY = -12.0f;
    private const int TopRevealIntentMs = 120;

    private readonly Grid _topBarRegion;
    private readonly Border _topBarSurface;
    private readonly Grid _topBarDragArea;
    private readonly Border _topBarCaptionPill;
    private readonly Button[] _captionButtons;
    private readonly PlayerSession _session;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _topRevealTimer;

    private OsdLayoutMode _layoutMode = OsdLayoutMode.EdgeGradient;
    private int _edgeGradientOpacityPercent = 80;
    private int _panelSurfaceOpacityPercent = 80;
    private bool _isVisible = true;
    private bool _isPointerNearTop;
    private bool _isTopRevealConfirmed;
    private bool _disposed;

    public bool IsPointerNearTop => _isPointerNearTop;

    public TopBarController(
        Grid topBarRegion,
        Border topBarSurface,
        Grid topBarDragArea,
        Border topBarCaptionPill,
        Button minimizeButton,
        Button maximizeRestoreButton,
        Button closeButton,
        PlayerSession session)
    {
        _topBarRegion = topBarRegion;
        _topBarSurface = topBarSurface;
        _topBarDragArea = topBarDragArea;
        _topBarCaptionPill = topBarCaptionPill;
        _captionButtons = [minimizeButton, maximizeRestoreButton, closeButton];
        _session = session;
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _hideTimer.Tick += OnHideTick;

        _topRevealTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TopRevealIntentMs) };
        _topRevealTimer.Tick += OnTopRevealTick;

        ApplyLayout(_layoutMode);
        _topBarRegion.Opacity = 1;
        _topBarRegion.Translation = Vector3.Zero;
        _topBarRegion.IsHitTestVisible = true;
    }

    public void SetHideDelay(double seconds)
    {
        double clamped = double.IsFinite(seconds) ? Math.Clamp(seconds, 0.5, 5.0) : 1.5;
        _hideTimer.Interval = TimeSpan.FromSeconds(clamped);

        if (_hideTimer.IsEnabled)
        {
            _hideTimer.Stop();
            _hideTimer.Start();
        }
    }

    public void ApplyLayout(OsdLayoutMode layout)
    {
        _layoutMode = layout;

        if (layout == OsdLayoutMode.SolidPanel)
        {
            _topBarRegion.Height = 32;
            _topBarDragArea.Height = 32;
            _topBarCaptionPill.Height = 32;
            _topBarCaptionPill.Margin = new Thickness(0);
            _topBarCaptionPill.Padding = new Thickness(0);
            _topBarCaptionPill.Background = new SolidColorBrush(Colors.Transparent);
            _topBarCaptionPill.BorderThickness = new Thickness(0);
            _topBarCaptionPill.BorderBrush = null;
            _topBarCaptionPill.CornerRadius = new CornerRadius(0);
            SetCaptionButtonWidths(FlushCaptionButtonWidth);
        }
        else if (layout == OsdLayoutMode.FloatingPill)
        {
            _topBarRegion.Height = 42;
            _topBarDragArea.Height = 42;
            _topBarCaptionPill.Height = 34;
            _topBarCaptionPill.Margin = new Thickness(0, 8, 8, 0);
            _topBarCaptionPill.Padding = new Thickness(2, 0, 2, 0);
            _topBarCaptionPill.CornerRadius = OsdSurfaceHelper.ResolveOverlayCornerRadius();
            _topBarCaptionPill.BorderThickness = new Thickness(1);
            SetCaptionButtonWidths(FloatingCaptionButtonWidth);
        }
        else
        {
            _topBarRegion.Height = 64;
            _topBarDragArea.Height = 32;
            _topBarCaptionPill.Height = 32;
            _topBarCaptionPill.Margin = new Thickness(0);
            _topBarCaptionPill.Padding = new Thickness(0);
            _topBarCaptionPill.Background = new SolidColorBrush(Colors.Transparent);
            _topBarCaptionPill.BorderThickness = new Thickness(0);
            _topBarCaptionPill.BorderBrush = null;
            _topBarCaptionPill.CornerRadius = new CornerRadius(0);
            SetCaptionButtonWidths(FlushCaptionButtonWidth);
        }

        ApplyScrimTheme();
    }

    public void ApplyOpacityPreferences(int edgeGradientOpacityPercent, int panelSurfaceOpacityPercent)
    {
        _edgeGradientOpacityPercent = Math.Clamp(edgeGradientOpacityPercent, 40, 90);
        _panelSurfaceOpacityPercent = Math.Clamp(panelSurfaceOpacityPercent, 50, 92);
        ApplyScrimTheme();
    }

    public void ApplyScrimTheme()
    {
        Brush surfaceBrush = OsdSurfaceHelper.BuildSurfaceBrush(_panelSurfaceOpacityPercent);
        Brush borderBrush = OsdSurfaceHelper.ResolveSurfaceBorderBrush();

        if (_layoutMode == OsdLayoutMode.SolidPanel)
        {
            _topBarSurface.Background = surfaceBrush;
            _topBarSurface.BorderBrush = borderBrush;
            _topBarSurface.BorderThickness = new Thickness(0, 0, 0, 1);
            return;
        }

        if (_layoutMode == OsdLayoutMode.FloatingPill)
        {
            _topBarSurface.Background = new SolidColorBrush(Colors.Transparent);
            _topBarSurface.BorderThickness = new Thickness(0);
            _topBarSurface.BorderBrush = null;

            _topBarCaptionPill.Background = surfaceBrush;
            _topBarCaptionPill.BorderBrush = borderBrush;
            return;
        }

        Color baseColor = OsdSurfaceHelper.ResolveScrimBaseColor();
        _topBarSurface.Background = OsdSurfaceHelper.BuildLinearScrim(baseColor, OsdSurfaceHelper.PercentToAlpha(_edgeGradientOpacityPercent), darkAtStart: true);
        _topBarSurface.BorderThickness = new Thickness(0);
        _topBarSurface.BorderBrush = null;
    }

    public void SetPointerNearTop(bool isNearTop)
    {
        if (_disposed)
            return;

        if (!isNearTop)
        {
            _topRevealTimer.Stop();
            _isTopRevealConfirmed = false;
            _isPointerNearTop = false;
            Refresh();
            return;
        }

        if (_isVisible || !_session.HasMedia)
        {
            _topRevealTimer.Stop();
            _isTopRevealConfirmed = true;
            _isPointerNearTop = true;
            Refresh();
            return;
        }

        if (!_isTopRevealConfirmed && !_topRevealTimer.IsEnabled)
            _topRevealTimer.Start();
    }

    private void OnTopRevealTick(object? sender, object e)
    {
        _topRevealTimer.Stop();
        if (_disposed)
            return;

        _isTopRevealConfirmed = true;
        _isPointerNearTop = true;
        Refresh();
    }

    public void Refresh()
    {
        if (_disposed)
            return;

        if (!_session.HasMedia || _isPointerNearTop)
        {
            _hideTimer.Stop();
            SetVisible(true);
            return;
        }

        if (_isVisible && !_hideTimer.IsEnabled)
            _hideTimer.Start();
    }

    public void Reveal()
    {
        if (_disposed)
            return;

        SetVisible(true);
        _hideTimer.Stop();
        if (_session.HasMedia && !_isPointerNearTop)
            _hideTimer.Start();
    }

    public void HideImmediate()
    {
        _hideTimer.Stop();
        _topRevealTimer.Stop();
        _isTopRevealConfirmed = false;
        SetVisible(false);
    }

    public void ResetForEmptyState()
    {
        _topRevealTimer.Stop();
        _isTopRevealConfirmed = false;
        _isPointerNearTop = false;
        _hideTimer.Stop();
        SetVisible(true);
    }

    private void SetVisible(bool visible)
    {
        if (visible == _isVisible)
            return;

        _isVisible = visible;
        _topBarRegion.Opacity = visible ? 1 : 0;
        _topBarRegion.Translation = visible ? Vector3.Zero : new Vector3(0, HiddenSlideOffsetY, 0);
        _topBarRegion.IsHitTestVisible = visible;
    }

    private void SetCaptionButtonWidths(double width)
    {
        foreach (Button button in _captionButtons)
            button.Width = width;
    }

    private void OnHideTick(object? sender, object e)
    {
        _hideTimer.Stop();
        if (_session.HasMedia && !_isPointerNearTop)
            SetVisible(false);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _hideTimer.Stop();
        _hideTimer.Tick -= OnHideTick;
        _topRevealTimer.Stop();
        _topRevealTimer.Tick -= OnTopRevealTick;
    }
}
