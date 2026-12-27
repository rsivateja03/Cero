using Cero.Core.Playback;
using Cero.Core.Preferences;

namespace Cero.Core.Tests;

public sealed class SubtitlePolicyTests
{
    [Fact]
    public void ShouldEnable_NoExceptionsReturnsDefault()
    {
        Assert.True(SubtitlePolicy.ShouldEnableSubtitles(true, "", "jpn"));
        Assert.False(SubtitlePolicy.ShouldEnableSubtitles(false, "   ", "jpn"));
        Assert.True(SubtitlePolicy.ShouldEnableSubtitles(true, "eng", null));
    }

    [Fact]
    public void ShouldEnable_FlipsDefaultWhenAudioMatchesAlias()
    {
        // Default ON, except English audio -> OFF
        Assert.False(SubtitlePolicy.ShouldEnableSubtitles(true, "eng", "en"));
        Assert.False(SubtitlePolicy.ShouldEnableSubtitles(true, "en, fr", "en-US"));
        Assert.True(SubtitlePolicy.ShouldEnableSubtitles(true, "eng", "jpn"));

        // Default OFF, except Japanese/Korean audio -> ON
        Assert.True(SubtitlePolicy.ShouldEnableSubtitles(false, "jpn, kor", "ja"));
        Assert.True(SubtitlePolicy.ShouldEnableSubtitles(false, "jpn, kor", "ko-KR"));
        Assert.False(SubtitlePolicy.ShouldEnableSubtitles(false, "jpn, kor", "eng"));
    }

    [Fact]
    public void ShortcutKey_NormalizesAndDecomposesChords()
    {
        Assert.True(ShortcutKey.TryParse("control + shift + s", out ShortcutKey chord));
        Assert.Equal("Ctrl+Shift+s", chord.Name);

        var (ctrl, shift, alt, key) = chord.Decompose();
        Assert.True(ctrl);
        Assert.True(shift);
        Assert.False(alt);
        Assert.Equal("s", key);

        Assert.False(ShortcutKey.TryParse("Ctrl+", out _));
        Assert.False(ShortcutKey.TryParse("Super+A", out _));
        Assert.False(ShortcutKey.TryParse("bad key", out _));
    }
}

