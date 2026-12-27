namespace Cero.Core.Playback;

public readonly record struct PixelSize(int Width, int Height);

/// <summary>Pure geometry helpers for aspect-ratio window fitting against a stable reference box.</summary>
public static class AspectFitCalculator
{
    public const double DefaultRatioDeadzone = 0.015; // 1.5%
    public const double MinReferenceFraction = 0.10;

    public static bool TryComputeAspectRatio(int displayWidth, int displayHeight, out double aspectRatio)
    {
        if (displayWidth > 0 && displayHeight > 0)
        {
            double ratio = (double)displayWidth / displayHeight;
            if (double.IsFinite(ratio) && ratio > 0.05 && ratio < 20.0)
            {
                aspectRatio = ratio;
                return true;
            }
        }

        aspectRatio = 0;
        return false;
    }

    public static bool RatiosEffectivelyEqual(
        double a,
        double b,
        double relativeDeadzone = DefaultRatioDeadzone)
    {
        if (!double.IsFinite(a) || !double.IsFinite(b) || a <= 0 || b <= 0)
            return false;

        double max = Math.Max(a, b);
        return Math.Abs(a - b) / max <= relativeDeadzone;
    }

    /// <summary>Fits the given aspect ratio inside a maximum client bounding box while respecting minimum dimensions.</summary>
    public static PixelSize FitInsideBox(
        double aspectRatio,
        int maxClientWidth,
        int maxClientHeight,
        int minClientWidth,
        int minClientHeight)
    {
        if (!double.IsFinite(aspectRatio) || aspectRatio <= 0 || maxClientWidth <= 0 || maxClientHeight <= 0)
            return new PixelSize(Math.Max(1, maxClientWidth), Math.Max(1, maxClientHeight));

        double width = maxClientWidth;
        double height = width / aspectRatio;

        if (height > maxClientHeight)
        {
            height = maxClientHeight;
            width = height * aspectRatio;
        }

        return ClampToBounds(width, height, maxClientWidth, maxClientHeight, minClientWidth, minClientHeight);
    }

    /// <summary>
    /// Computes the monitor-relative reference box fraction represented by a client size
    /// (max of width/height ratios so any aspect-fitted window recovers its exact target box without ratcheting).
    /// </summary>
    public static double ComputeBoxFraction(
        int clientWidth,
        int clientHeight,
        int monitorOuterWidth,
        int monitorOuterHeight)
    {
        if (clientWidth <= 0 || clientHeight <= 0 || monitorOuterWidth <= 0 || monitorOuterHeight <= 0)
            return 0.80;

        double widthFraction = (double)clientWidth / monitorOuterWidth;
        double heightFraction = (double)clientHeight / monitorOuterHeight;
        return Math.Clamp(Math.Max(widthFraction, heightFraction), MinReferenceFraction, 1.0);
    }

    private static PixelSize ClampToBounds(
        double width,
        double height,
        int maxWidth,
        int maxHeight,
        int minWidth,
        int minHeight)
    {
        int safeMinW = Math.Clamp(minWidth, 1, Math.Max(1, maxWidth));
        int safeMinH = Math.Clamp(minHeight, 1, Math.Max(1, maxHeight));

        int w = Math.Clamp((int)Math.Round(width), safeMinW, Math.Max(1, maxWidth));
        int h = Math.Clamp((int)Math.Round(height), safeMinH, Math.Max(1, maxHeight));
        return new PixelSize(w, h);
    }
}

