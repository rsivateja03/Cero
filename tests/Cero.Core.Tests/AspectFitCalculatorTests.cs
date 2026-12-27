using Cero.Core.Playback;

namespace Cero.Core.Tests;

public sealed class AspectFitCalculatorTests
{
    [Fact]
    public void TryComputeAspectRatio_ValidatesInputs()
    {
        Assert.True(AspectFitCalculator.TryComputeAspectRatio(1920, 1080, out double hd));
        Assert.Equal(16.0 / 9.0, hd, precision: 4);

        Assert.False(AspectFitCalculator.TryComputeAspectRatio(0, 1080, out _));
        Assert.False(AspectFitCalculator.TryComputeAspectRatio(1920, -1, out _));
    }

    [Fact]
    public void RatiosEffectivelyEqual_AppliesDeadzone()
    {
        Assert.True(AspectFitCalculator.RatiosEffectivelyEqual(16.0 / 9.0, 1.77));
        Assert.False(AspectFitCalculator.RatiosEffectivelyEqual(16.0 / 9.0, 2.39));
        Assert.False(AspectFitCalculator.RatiosEffectivelyEqual(16.0 / 9.0, 4.0 / 3.0));
    }

    [Fact]
    public void FitInsideBox_FitsLandscapeUltrawideAndPortrait()
    {
        // 16:9 inside 1536x864
        PixelSize hd = AspectFitCalculator.FitInsideBox(16.0 / 9.0, 1536, 864, 600, 280);
        Assert.Equal(new PixelSize(1536, 864), hd);

        // 2.39:1 inside 1536x864 -> full width, shorter height
        PixelSize scope = AspectFitCalculator.FitInsideBox(2.39, 1536, 864, 600, 280);
        Assert.Equal(1536, scope.Width);
        Assert.Equal(643, scope.Height);

        // 9:16 portrait inside 1536x864 with minWidth 600 -> height hits 864, width floored at 600
        PixelSize portrait = AspectFitCalculator.FitInsideBox(9.0 / 16.0, 1536, 864, 600, 280);
        Assert.Equal(600, portrait.Width);
        Assert.Equal(864, portrait.Height);
    }

    [Fact]
    public void ComputeBoxFraction_RecoversTargetScaleAcrossAspectRatios()
    {
        // On a 1920x1080 monitor at 80% (1536x864), every fitted aspect ratio recovers 0.80.
        Assert.Equal(0.80, AspectFitCalculator.ComputeBoxFraction(1536, 864, 1920, 1080), precision: 3);
        Assert.Equal(0.80, AspectFitCalculator.ComputeBoxFraction(1536, 643, 1920, 1080), precision: 3); // 2.39:1
        Assert.Equal(0.80, AspectFitCalculator.ComputeBoxFraction(1152, 864, 1920, 1080), precision: 3); // 4:3
        Assert.Equal(0.80, AspectFitCalculator.ComputeBoxFraction(600, 864, 1920, 1080), precision: 3);  // 9:16 floored

        // Manual resize of a 2.39:1 video to 1000x418 recovers the 1000px-wide box fraction.
        Assert.Equal(1000.0 / 1920.0, AspectFitCalculator.ComputeBoxFraction(1000, 418, 1920, 1080), precision: 3);
    }

    [Fact]
    public void FitInsideBox_SwitchingVideosNeverShrinksWindow()
    {
        const int monitorW = 1920;
        const int monitorH = 1080;
        const double fraction = 0.80;
        int boxW = (int)Math.Round(monitorW * fraction);
        int boxH = (int)Math.Round(monitorH * fraction);

        PixelSize first169 = AspectFitCalculator.FitInsideBox(16.0 / 9.0, boxW, boxH, 600, 280);
        PixelSize scope = AspectFitCalculator.FitInsideBox(2.39, boxW, boxH, 600, 280);
        PixelSize classic43 = AspectFitCalculator.FitInsideBox(4.0 / 3.0, boxW, boxH, 600, 280);
        PixelSize portrait = AspectFitCalculator.FitInsideBox(9.0 / 16.0, boxW, boxH, 600, 280);
        PixelSize backTo169 = AspectFitCalculator.FitInsideBox(16.0 / 9.0, boxW, boxH, 600, 280);
        PixelSize backToScope = AspectFitCalculator.FitInsideBox(2.39, boxW, boxH, 600, 280);

        Assert.Equal(first169, backTo169);
        Assert.Equal(scope, backToScope);
        Assert.Equal(0.80, AspectFitCalculator.ComputeBoxFraction(scope.Width, scope.Height, monitorW, monitorH), precision: 3);
        Assert.Equal(0.80, AspectFitCalculator.ComputeBoxFraction(classic43.Width, classic43.Height, monitorW, monitorH), precision: 3);
        Assert.Equal(0.80, AspectFitCalculator.ComputeBoxFraction(portrait.Width, portrait.Height, monitorW, monitorH), precision: 3);
    }

    [Fact]
    public void ComputeBoxFraction_HandlesInvalidInputsAndClamping()
    {
        Assert.Equal(0.80, AspectFitCalculator.ComputeBoxFraction(0, 800, 1920, 1080));
        Assert.Equal(AspectFitCalculator.MinReferenceFraction, AspectFitCalculator.ComputeBoxFraction(50, 50, 1920, 1080));
        Assert.Equal(1.0, AspectFitCalculator.ComputeBoxFraction(2400, 1200, 1920, 1080));
    }
}

