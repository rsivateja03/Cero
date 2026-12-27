using Cero.Core.Playback;
using Cero.Core.Preferences;

namespace Cero.Core.Tests;

public sealed class PlaylistStateTests
{
    [Fact]
    public void FromFolder_SelectsMatchingFileCaseInsensitively()
    {
        var state = PlaylistState.FromFolder(
            [@"C:\Media\Ep1.mkv", @"C:\Media\Ep2.mkv", @"C:\Media\Ep3.mkv"],
            @"c:\media\ep2.mkv");

        Assert.Equal(1, state.CurrentIndex);
        Assert.True(state.CanPrevious);
        Assert.True(state.CanNext);
        Assert.Equal(@"C:\Media\Ep2.mkv", state.CurrentPath);
    }

    [Fact]
    public void MovePreviousAndNext_FollowEndOfPlaylistModes()
    {
        var state = new PlaylistState(["a.mkv", "b.mkv"], 0);

        PlaylistStepResult prevAtStart = state.MovePrevious();
        Assert.False(prevAtStart.Moved);
        Assert.Equal(0, prevAtStart.State.CurrentIndex);

        PlaylistStepResult next = state.MoveNext(EndOfPlaylistMode.CloseWindow);
        Assert.True(next.Moved);
        Assert.False(next.ShouldCloseWindow);
        Assert.Equal(1, next.State.CurrentIndex);

        PlaylistStepResult closeEnd = next.State.MoveNext(EndOfPlaylistMode.CloseWindow);
        Assert.False(closeEnd.Moved);
        Assert.True(closeEnd.ShouldCloseWindow);

        PlaylistStepResult keepOpenEnd = next.State.MoveNext(EndOfPlaylistMode.KeepOpen);
        Assert.False(keepOpenEnd.Moved);
        Assert.False(keepOpenEnd.ShouldCloseWindow);
        Assert.Equal(1, keepOpenEnd.State.CurrentIndex);

        PlaylistStepResult repeatEnd = next.State.MoveNext(EndOfPlaylistMode.RepeatFolder);
        Assert.True(repeatEnd.Moved);
        Assert.False(repeatEnd.ShouldCloseWindow);
        Assert.Equal(0, repeatEnd.State.CurrentIndex);
    }

    [Fact]
    public void EmptyPlaylist_BehavesSafely()
    {
        PlaylistState empty = PlaylistState.Empty;
        Assert.False(empty.HasItems);
        Assert.Null(empty.CurrentPath);
        Assert.False(empty.CanPrevious);
        Assert.False(empty.CanNext);
        Assert.True(empty.MoveNext(EndOfPlaylistMode.CloseWindow).ShouldCloseWindow);
        Assert.False(empty.MoveNext(EndOfPlaylistMode.KeepOpen).ShouldCloseWindow);
    }
}

