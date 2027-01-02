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
    private const double MinEdgeScrimHeightDip = 72.0;
    private const double MaxEdgeScrimHeightDip = 128.0;
    private const double EdgeScrimHeightFraction = 0.15;
    private const double MinCompactScrimHeightDip = 48.0;
    private const double MaxCompactScrimHeightDip = 72.0;
    private const double CompactScrimHeightFraction = 0.25;
    private const byte CompactScrimMaxAlpha = 0x99;
    private const double FlushCaptionButtonWidth = 46.0;
    private const double FloatingCaptionButtonWidth = 38.0;
    private const float HiddenSlideOffsetY = -12.0f;

    private readonly Grid _topBarRegion;
    private readonly Border _topBarEdgeScrim;
    private readonly Border _topBarSurface;
    private readonly FrameworkElement _rootContainer;
    private readonly Grid _topBarDragArea;
    private readonly Border _topBarCaptionPill;
    private readonly Button[] _captionButtons;
    private readonly PlayerSession _session;
    private readonly DispatcherTimer _hideTimer;

    private OsdLayoutMode _layoutMode = OsdLayoutMode.EdgeGradient;
    private int _edgeGradientOpacityPercent = 80;
    private int _panelSurfaceOpacityPercent = 80;
    private bool _isVisible = true;
    private bool _isPointerNearTop;
    private bool _isCompactOverlay;
    private readonly SolidColorBrush _transparentBrush = new(Colors.Transparent);
    private bool _disposed;

    public bool IsPointerNearTop => _isPointerNearTop;

    public TopBarController(
        Grid topBarRegion,
        Border topBarEdgeScrim,
        Border topBarSurface,
        FrameworkElement rootContainer,
        Grid topBarDragArea,
        Border topBarCaptionPill,
        Button minimizeButton,
        Button maximizeRestoreButton,
        Button closeButton,
        PlayerSession session)
    {
        _topBarRegion = topBarRegion;
        _topBarEdgeScrim = topBarEdgeScrim;
        _topBarSurface = topBarSurface;
        _rootContainer = rootContainer;
        _topBarDragArea = topBarDragArea;
        _topBarCaptionPill = topBarCaptionPill;
        _captionButtons = [minimizeButton, maximizeRestoreButton, closeButton];
        _session = session;
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _hideTimer.Tick += OnHideTick;

        ApplyLayout(_layoutMode);
        _topBarRegion.Opacity = 1;
        _topBarRegion.Translation = Vector3.Zero;
        _topBarRegion.IsHitTestVisible = true;
        _topBarEdgeScrim.Opacity = _layoutMode == OsdLayoutMode.EdgeGradient ? 1 : 0;
        _rootContainer.SizeChanged += OnRootContainerSizeChanged;
    }

    private void OnRootContainerSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateEdgeScrimHeight();

    private void UpdateEdgeScrimHeight()
    {
        double rootHeight = _rootContainer.ActualHeight;
        double target = _isCompactOverlay
            ? (rootHeight > 0
                ? Math.Clamp(rootHeight * CompactScrimHeightFraction, MinCompactScrimHeightDip, MaxCompactScrimHeightDip)
                : 56.0)
            : (rootHeight > 0
                ? Math.Clamp(rootHeight * EdgeScrimHeightFraction, MinEdgeScrimHeightDip, MaxEdgeScrimHeightDip)
                : 104.0);
        _topBarEdgeScrim.Height = target;
    }

    public void SetCompactMode(bool isCompact)
    {
        if (_isCompactOverlay == isCompact)
            return;

        _isCompactOverlay = isCompact;
        ApplyLayout(_layoutMode);
    }

    public void SetHideDelay(double seconds)
    {
        double clamped = double.IsFinite(seconds) ? Math.Clamp(seconds, 0.5, 8.0) : 1.5;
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

        if (!_isCompactOverlay && layout == OsdLayoutMode.SolidPanel)
        {
            _topBarRegion.Height = 32;
            _topBarDragArea.Height = 32;
            _topBarCaptionPill.Height = 32;
            _topBarCaptionPill.Margin = new Thickness(0);
            _topBarCaptionPill.Padding = new Thickness(0);
            _topBarCaptionPill.Background = _transparentBrush;
            _topBarCaptionPill.BorderThickness = new Thickness(0);
            _topBarCaptionPill.BorderBrush = null;
            _topBarCaptionPill.CornerRadius = new CornerRadius(0);
            SetCaptionButtonWidths(FlushCaptionButtonWidth);
        }
        else if (!_isCompactOverlay && layout == OsdLayoutMode.FloatingPill)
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
            _topBarRegion.Height = 32;
            _topBarDragArea.Height = 32;
            _topBarCaptionPill.Height = 32;
            _topBarCaptionPill.Margin = new Thickness(0);
            _topBarCaptionPill.Padding = new Thickness(0);
            _topBarCaptionPill.Background = _transparentBrush;
            _topBarCaptionPill.BorderThickness = new Thickness(0);
            _topBarCaptionPill.BorderBrush = null;
            _topBarCaptionPill.CornerRadius = new CornerRadius(0);
            SetCaptionButtonWidths(FlushCaptionButtonWidth);
        }

        UpdateEdgeScrimHeight();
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
        if (_isCompactOverlay)
        {
            _topBarSurface.Background = _transparentBrush;
            _topBarSurface.BorderThickness = new Thickness(0);
            _topBarSurface.BorderBrush = null;
            _topBarCaptionPill.Background = _transparentBrush;
            _topBarCaptionPill.BorderThickness = new Thickness(0);
            _topBarCaptionPill.BorderBrush = null;
            _topBarEdgeScrim.Background = OsdSurfaceHelper.BuildLinearScrim(Colors.Black, CompactScrimMaxAlpha, darkAtStart: true);
            _topBarEdgeScrim.Opacity = _isVisible ? 1 : 0;
            return;
        }

        Brush surfaceBrush = OsdSurfaceHelper.BuildSurfaceBrush(_panelSurfaceOpacityPercent);
        Brush borderBrush = OsdSurfaceHelper.ResolveSurfaceBorderBrush();

        if (_layoutMode == OsdLayoutMode.SolidPanel)
        {
            _topBarSurface.Background = surfaceBrush;
            _topBarSurface.BorderBrush = borderBrush;
            _topBarSurface.BorderThickness = new Thickness(0, 0, 0, 1);
            _topBarEdgeScrim.Background = null;
            _topBarEdgeScrim.Opacity = 0;
            return;
        }

        if (_layoutMode == OsdLayoutMode.FloatingPill)
        {
            _topBarSurface.Background = _transparentBrush;
            _topBarSurface.BorderThickness = new Thickness(0);
            _topBarSurface.BorderBrush = null;
            _topBarEdgeScrim.Background = null;
            _topBarEdgeScrim.Opacity = 0;

            _topBarCaptionPill.Background = surfaceBrush;
            _topBarCaptionPill.BorderBrush = borderBrush;
            return;
        }

        Color baseColor = OsdSurfaceHelper.ResolveScrimBaseColor();
        _topBarSurface.Background = _transparentBrush;
        _topBarSurface.BorderThickness = new Thickness(0);
        _topBarSurface.BorderBrush = null;
        _topBarEdgeScrim.Background = OsdSurfaceHelper.BuildLinearScrim(baseColor, OsdSurfaceHelper.PercentToAlpha(_edgeGradientOpacityPercent), darkAtStart: true);
        _topBarEdgeScrim.Opacity = _isVisible ? 1 : 0;
    }

    public void SetPointerNearTop(bool isNearTop)
    {
        if (_disposed)
            return;

        _isPointerNearTop = isNearTop;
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
        SetVisible(false);
    }

    public void ResetForEmptyState()
    {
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
        _topBarEdgeScrim.Opacity = visible && (_isCompactOverlay || _layoutMode == OsdLayoutMode.EdgeGradient) ? 1 : 0;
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
        _rootContainer.SizeChanged -= OnRootContainerSizeChanged;
    }
}
