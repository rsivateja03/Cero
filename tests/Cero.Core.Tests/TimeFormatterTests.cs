using Cero.Core.Diagnostics;
using Cero.Core.Playback;

namespace Cero.Core.Tests;

[Collection("AppLogSerial")]
public sealed class TimeFormatterTests
{
    [Theory]
    [InlineData(-10, "00:00")]
    [InlineData(0, "00:00")]
    [InlineData(5, "00:05")]
    [InlineData(65, "01:05")]
    [InlineData(3599, "59:59")]
    [InlineData(3600, "1:00:00")]
    [InlineData(3723, "1:02:03")]
    public void Format_IntSeconds(int input, string expected)
    {
        Assert.Equal(expected, TimeFormatter.Format(input));
    }

    [Theory]
    [InlineData(double.NaN, "00:00")]
    [InlineData(double.PositiveInfinity, "00:00")]
    [InlineData(-1.5, "00:00")]
    [InlineData(95.9, "01:35")]
    public void Format_DoubleSeconds(double input, string expected)
    {
        Assert.Equal(expected, TimeFormatter.Format(input));
    }

    [Fact]
    public void MediaExtensionsAndClassifier_MatchCanonicalCounts()
    {
        Assert.Equal(13, MediaExtensions.Video.Count);
        Assert.Equal(4, MediaExtensions.Subtitle.Count);

        foreach (string ext in MediaExtensions.Video)
        {
            Assert.True(MediaFileClassifier.IsVideo($"video{ext}"));
            Assert.True(MediaFileClassifier.IsVideo($"video{ext.ToUpperInvariant()}"));
        }

        foreach (string ext in MediaExtensions.Subtitle)
        {
            Assert.True(MediaFileClassifier.IsSubtitle($"sub{ext}"));
            Assert.False(MediaFileClassifier.IsVideo($"sub{ext}"));
        }

        Assert.False(MediaFileClassifier.IsVideo(null));
        Assert.False(MediaFileClassifier.IsVideo("readme.txt"));
        Assert.False(MediaFileClassifier.IsSubtitle("video.mkv"));
    }

    [Fact]
    public void MediaStats_FormatHelpersWork()
    {
        Assert.Equal("—", MediaStats.FormatBytes(0));
        Assert.Equal("1.000 MiB", MediaStats.FormatBytes(1024 * 1024));
        Assert.Equal("2.000 GiB", MediaStats.FormatBytes(2L * 1024 * 1024 * 1024));

        Assert.Equal("calculating...", MediaStats.FormatBitrate(0));
        Assert.Equal("500 kbps", MediaStats.FormatBitrate(500_000));
        Assert.Equal("4.50 Mbps", MediaStats.FormatBitrate(4_500_000));
    }

    [Fact]
    public void AppLog_RotatesWhenExceedingMaxBytes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"CeroLogTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string logPath = Path.Combine(tempDir, "app.log");
        string prevPath = Path.Combine(tempDir, "app.prev.log");

        try
        {
            AppLog.Configure(logPath, prevPath, maxLogBytes: 120);
            AppLog.Info("Test", new string('A', 150));
            AppLog.Warn("Test", "after-rotation");

            Assert.True(File.Exists(prevPath));
            Assert.True(File.Exists(logPath));
            Assert.Contains("after-rotation", File.ReadAllText(logPath));
        }
        finally
        {
            TestLogInitializer.RedirectAppLogToTemp();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
