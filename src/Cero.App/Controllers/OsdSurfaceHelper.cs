using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace Cero.App.Controllers;

/// <summary>Shared scrim, surface brush, border, and corner-radius helpers for OSD and TopBar chrome.</summary>
internal static class OsdSurfaceHelper
{
    public static Color ResolveScrimBaseColor()
    {
        if (Application.Current?.Resources is ResourceDictionary resources &&
            resources.TryGetValue("PlayerScrimBaseColor", out object value) &&
            value is Color color)
        {
            return color;
        }

        return Color.FromArgb(0xFF, 0x00, 0x00, 0x00);
    }

    public static byte PercentToAlpha(int percent) =>
        (byte)Math.Round(Math.Clamp(percent, 0, 100) / 100.0 * 255.0);

    public static SolidColorBrush BuildSurfaceBrush(int opacityPercent)
    {
        Color rgb = Color.FromArgb(0xFF, 0x1F, 0x1F, 0x1F);
        if (Application.Current?.Resources is ResourceDictionary resources &&
            resources.TryGetValue("PlayerSurfaceBrush", out object value) &&
            value is SolidColorBrush brush)
        {
            rgb = brush.Color;
        }

        return new SolidColorBrush(Color.FromArgb(PercentToAlpha(opacityPercent), rgb.R, rgb.G, rgb.B));
    }

    public static Brush ResolveSurfaceBorderBrush() =>
        Application.Current?.Resources?["PlayerSurfaceBorderBrush"] as Brush
        ?? new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));

    public static CornerRadius ResolveOverlayCornerRadius()
    {
        if (Application.Current?.Resources is ResourceDictionary resources &&
            resources.TryGetValue("OverlayCornerRadius", out object value) &&
            value is CornerRadius cornerRadius)
        {
            return cornerRadius;
        }

        return new CornerRadius(8);
    }

    public static LinearGradientBrush BuildLinearScrim(Color baseColor, byte maxAlpha, bool darkAtStart)
    {
        // Ease-in quadratic curve (t^2.0) starts with zero slope so the fade edge dissolves while keeping title text legible.
        const int StopCount = 10;
        const double Exponent = 2.0;

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };

        for (int i = 0; i <= StopCount; i++)
        {
            double t = (double)i / StopCount;
            double factor = Math.Pow(t, Exponent);
            double pos = darkAtStart ? 1.0 - t : t;
            byte a = (byte)Math.Round(maxAlpha * factor);
            var stop = new GradientStop { Offset = pos, Color = Color.FromArgb(a, baseColor.R, baseColor.G, baseColor.B) };
            if (darkAtStart)
                brush.GradientStops.Insert(0, stop);
            else
                brush.GradientStops.Add(stop);
        }

        return brush;
    }
}

