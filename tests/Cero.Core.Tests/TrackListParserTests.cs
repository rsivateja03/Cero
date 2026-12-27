using Cero.Core.Playback;

namespace Cero.Core.Tests;

public sealed class TrackListParserTests
{
    [Fact]
    public void Parse_FiltersByKindAndReadsFields()
    {
        const string json = """
            [
              { "id": 1, "type": "video", "codec": "hevc", "selected": true },
              { "id": 2, "type": "audio", "lang": "eng", "title": "Stereo", "codec": "aac", "selected": false },
              { "id": 3, "type": "audio", "lang": "jpn", "codec": "flac", "selected": true },
              { "id": 4, "type": "sub", "lang": "en", "title": "Full", "selected": true },
              { "id": 5, "type": "sub", "selected": false }
            ]
            """;

        IReadOnlyList<TrackItem> audio = TrackListParser.Parse(json, TrackKind.Audio);
        Assert.Equal(2, audio.Count);
        Assert.Equal("2", audio[0].Id);
        Assert.Equal("ENG — Stereo", audio[0].Label);
        Assert.False(audio[0].IsSelected);
        Assert.Equal("3", audio[1].Id);
        Assert.Equal("JPN (flac)", audio[1].Label);
        Assert.True(audio[1].IsSelected);

        IReadOnlyList<TrackItem> subs = TrackListParser.Parse(json, TrackKind.Subtitle);
        Assert.Equal(2, subs.Count);
        Assert.Equal("EN — Full", subs[0].Label);
        Assert.Equal("Track 5", subs[1].Label);

        IReadOnlyList<TrackItem> videos = TrackListParser.Parse(json, TrackKind.Video);
        Assert.Single(videos);
        Assert.Equal("Track 1 (hevc)", videos[0].Label);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{}")]
    [InlineData("not-json")]
    public void Parse_ReturnsEmptyOnMissingOrMalformedInput(string? json)
    {
        Assert.Empty(TrackListParser.Parse(json, TrackKind.Audio));
    }

    [Fact]
    public void Cycle_AudioWrapsAround()
    {
        IReadOnlyList<TrackItem> tracks =
        [
            new("1", TrackKind.Audio, "ENG", IsSelected: false),
            new("2", TrackKind.Audio, "JPN", IsSelected: true)
        ];

        var (nextId, label) = TrackCycler.Next(tracks, TrackKind.Audio, includeOff: false);
        Assert.Equal("1", nextId);
        Assert.Equal("Audio: ENG", label);
    }

    [Fact]
    public void Cycle_SubtitlesIncludesOffState()
    {
        IReadOnlyList<TrackItem> tracks =
        [
            new("1", TrackKind.Subtitle, "ENG", IsSelected: false),
            new("2", TrackKind.Subtitle, "JPN", IsSelected: true)
        ];

        var (offId, offLabel) = TrackCycler.Next(tracks, TrackKind.Subtitle, includeOff: true);
        Assert.Equal("no", offId);
        Assert.Equal("Sub: Off", offLabel);

        IReadOnlyList<TrackItem> noneSelected =
        [
            new("1", TrackKind.Subtitle, "ENG", IsSelected: false)
        ];

        var (firstId, firstLabel) = TrackCycler.Next(noneSelected, TrackKind.Subtitle, includeOff: true);
        Assert.Equal("1", firstId);
        Assert.Equal("Sub: ENG", firstLabel);
    }

    [Fact]
    public void Cycle_EmptyListReturnsNullId()
    {
        var (audioId, audioLabel) = TrackCycler.Next([], TrackKind.Audio, includeOff: false);
        Assert.Null(audioId);
        Assert.Equal("No audio tracks", audioLabel);

        var (subId, subLabel) = TrackCycler.Next([], TrackKind.Subtitle, includeOff: true);
        Assert.Null(subId);
        Assert.Equal("No subtitles", subLabel);
    }
}

