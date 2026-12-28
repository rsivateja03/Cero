using Cero.Core.Playback;

namespace Cero.Core.Tests;

public sealed class ChapterListParserTests
{
    [Fact]
    public void Parse_ReadsTitlesAndClampsNegativeTimes()
    {
        const string json = """
            [
              { "title": "Opening", "time": 0 },
              { "title": "Main Story", "time": 95.5 },
              { "time": -12 },
              "skip-non-object"
            ]
            """;

        IReadOnlyList<ChapterItem> chapters = ChapterListParser.Parse(json);
        Assert.Equal(3, chapters.Count);
        Assert.Equal("Opening", chapters[0].Title);
        Assert.Equal(0, chapters[0].TimeSeconds);
        Assert.Equal("Main Story", chapters[1].Title);
        Assert.Equal(95.5, chapters[1].TimeSeconds);
        Assert.Null(chapters[2].Title);
        Assert.Equal(0, chapters[2].TimeSeconds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("[invalid")]
    public void Parse_ReturnsEmptyOnInvalidJson(string? json)
    {
        Assert.Empty(ChapterListParser.Parse(json));
    }

    [Fact]
    public void BuildLabel_FormatsTitledAndNumberedChapters()
    {
        Assert.Equal("Opening  (01:35)", ChapterListParser.BuildLabel(new ChapterItem("Opening", 95), 0));
        Assert.Equal("Chapter 3  (1:02:03)", ChapterListParser.BuildLabel(new ChapterItem(null, 3723), 2));
    }

    [Fact]
    public void FindTitleAt_ReturnsActiveTitledOrNumberedChapter()
    {
        ChapterItem[] chapters =
        [
            new("Prologue", 0),
            new("Opening", 90),
            new(null, 180)
        ];

        Assert.Null(ChapterListParser.FindTitleAt([], 50));
        Assert.Null(ChapterListParser.FindTitleAt(chapters, -1));
        Assert.Equal("Prologue", ChapterListParser.FindTitleAt(chapters, 0));
        Assert.Equal("Prologue", ChapterListParser.FindTitleAt(chapters, 89.9));
        Assert.Equal("Opening", ChapterListParser.FindTitleAt(chapters, 90));
        Assert.Equal("Chapter 3", ChapterListParser.FindTitleAt(chapters, 200));
    }
}

