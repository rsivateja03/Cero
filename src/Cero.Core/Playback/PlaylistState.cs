using Cero.Core.Preferences;

namespace Cero.Core.Playback;

public readonly record struct PlaylistStepResult(
    PlaylistState State,
    bool Moved,
    bool ShouldCloseWindow);

/// <summary>Pure immutable folder playlist cursor and navigation logic.</summary>
public sealed class PlaylistState
{
    public static PlaylistState Empty { get; } = new([], -1);

    public IReadOnlyList<string> Items { get; }
    public int CurrentIndex { get; }

    public int Count => Items.Count;
    public bool HasItems => Items.Count > 0;
    public string? CurrentPath => CurrentIndex >= 0 && CurrentIndex < Items.Count ? Items[CurrentIndex] : null;
    public bool CanPrevious => CurrentIndex > 0;
    public bool CanNext => CurrentIndex >= 0 && CurrentIndex < Items.Count - 1;

    public PlaylistState(IReadOnlyList<string> items, int currentIndex)
    {
        Items = items is { Count: > 0 } ? items.ToArray() : [];
        CurrentIndex = Items.Count == 0
            ? -1
            : Math.Clamp(currentIndex, 0, Items.Count - 1);
    }

    public static PlaylistState FromFolder(IReadOnlyList<string> items, string currentFilePath)
    {
        if (items.Count == 0)
            return new PlaylistState([currentFilePath], 0);

        int index = FindIndex(items, currentFilePath);
        if (index < 0)
            return new PlaylistState([currentFilePath], 0);

        return new PlaylistState(items, index);
    }

    public static int FindIndex(IReadOnlyList<string> items, string path)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i], path, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    public PlaylistState MoveTo(int index)
    {
        if (Items.Count == 0 || index < 0 || index >= Items.Count)
            return this;

        return new PlaylistState(Items, index);
    }

    public PlaylistStepResult MovePrevious()
    {
        if (!CanPrevious)
            return new PlaylistStepResult(this, Moved: false, ShouldCloseWindow: false);

        return new PlaylistStepResult(new PlaylistState(Items, CurrentIndex - 1), Moved: true, ShouldCloseWindow: false);
    }

    public PlaylistStepResult MoveNext(EndOfPlaylistMode endMode = EndOfPlaylistMode.CloseWindow)
    {
        if (Items.Count == 0)
            return new PlaylistStepResult(this, Moved: false, ShouldCloseWindow: endMode == EndOfPlaylistMode.CloseWindow);

        if (CanNext)
            return new PlaylistStepResult(new PlaylistState(Items, CurrentIndex + 1), Moved: true, ShouldCloseWindow: false);

        return endMode switch
        {
            EndOfPlaylistMode.RepeatFolder =>
                new PlaylistStepResult(new PlaylistState(Items, 0), Moved: true, ShouldCloseWindow: false),
            EndOfPlaylistMode.KeepOpen =>
                new PlaylistStepResult(this, Moved: false, ShouldCloseWindow: false),
            _ =>
                new PlaylistStepResult(this, Moved: false, ShouldCloseWindow: true)
        };
    }
}

