using Cero.Core.Playback;

namespace Cero.Core.Tests;

public sealed class MediaFileClassifierTests
{
    [Theory]
    [InlineData(@"C:\Videos\movie.mkv", true)]
    [InlineData(@"C:\Videos\MOVIE.MP4", true)]
    [InlineData(@"C:\Videos\clip.webm", true)]
    [InlineData(@"C:\Videos\subs.srt", false)]
    [InlineData(@"C:\Videos\song.flac", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsVideo_ClassifiesExpectedExtensions(string? path, bool expected)
    {
        Assert.Equal(expected, MediaFileClassifier.IsVideo(path));
    }

    [Theory]
    [InlineData(@"C:\Subs\en.srt", true)]
    [InlineData(@"C:\Subs\en.ASS", true)]
    [InlineData(@"C:\Subs\en.ssa", true)]
    [InlineData(@"C:\Subs\en.vtt", true)]
    [InlineData(@"C:\Subs\movie.mkv", false)]
    [InlineData("   ", false)]
    public void IsSubtitle_ClassifiesExpectedExtensions(string? path, bool expected)
    {
        Assert.Equal(expected, MediaFileClassifier.IsSubtitle(path));
    }

    [Theory]
    [InlineData(@"C:\Audio\track.mp3", true)]
    [InlineData(@"C:\Audio\track.FLAC", true)]
    [InlineData(@"C:\Audio\track.eac3", true)]
    [InlineData(@"C:\Audio\track.mka", true)]
    [InlineData(@"C:\Audio\movie.mkv", false)]
    [InlineData(@"C:\Audio\track.mp3.txt", false)]
    [InlineData(@"C:\Audio\track", false)]
    public void IsAudio_ClassifiesExpectedExtensions(string? path, bool expected)
    {
        Assert.Equal(expected, MediaFileClassifier.IsAudio(path));
    }

    [Fact]
    public void MediaExtensions_HaveNoDuplicatesOrMissingLeadingDots()
    {
        foreach (IReadOnlyList<string> list in new[] { MediaExtensions.Video, MediaExtensions.Subtitle, MediaExtensions.Audio })
        {
            Assert.NotEmpty(list);
            Assert.All(list, ext => Assert.StartsWith(".", ext));
            Assert.Equal(list.Count, list.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }
}

