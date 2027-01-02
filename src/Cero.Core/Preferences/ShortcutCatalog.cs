namespace Cero.Core.Preferences;

public sealed record ShortcutRowSpec(
    string DisplayLabel,
    ShortcutAction Primary,
    ShortcutAction? Secondary = null);

public sealed record ShortcutCategorySpec(
    string Title,
    string Glyph,
    IReadOnlyList<ShortcutRowSpec> Rows,
    int DefaultColumn);

public sealed record ShortcutOverlayRowSpec(ShortcutAction Action, string Label);

public sealed record ShortcutOverlaySectionSpec(
    string Title,
    string Glyph,
    IReadOnlyList<ShortcutOverlayRowSpec> Rows);

/// <summary>Single source of truth for built-in shortcut labels, Settings board categories, and in-player overlay sections.</summary>
public static class ShortcutCatalog
{
    public static IReadOnlyList<(ShortcutAction Action, string Label)> AllActions { get; } =
    [
        (ShortcutAction.PlayPause, "Play / Pause"),
        (ShortcutAction.SeekBack, "Seek back"),
        (ShortcutAction.SeekForward, "Seek forward"),
        (ShortcutAction.FrameBack, "Previous frame"),
        (ShortcutAction.FrameForward, "Next frame"),
        (ShortcutAction.VolumeUp, "Volume up"),
        (ShortcutAction.VolumeDown, "Volume down"),
        (ShortcutAction.CycleSub, "Cycle subtitles"),
        (ShortcutAction.CycleAudio, "Cycle audio"),
        (ShortcutAction.CycleShaders, "Cycle shaders"),
        (ShortcutAction.Mute, "Mute"),
        (ShortcutAction.Fullscreen, "Fullscreen"),
        (ShortcutAction.SpeedDown, "Speed −"),
        (ShortcutAction.SpeedUp, "Speed +"),
        (ShortcutAction.SubDelayDown, "Subtitle delay −"),
        (ShortcutAction.SubDelayUp, "Subtitle delay +"),
        (ShortcutAction.AudioDelayDown, "Audio delay −"),
        (ShortcutAction.AudioDelayUp, "Audio delay +"),
        (ShortcutAction.PreviousChapter, "Previous chapter"),
        (ShortcutAction.NextChapter, "Next chapter"),
        (ShortcutAction.PreviousFile, "Previous file"),
        (ShortcutAction.NextFile, "Next file"),
        (ShortcutAction.TogglePlaylist, "Playlist"),
        (ShortcutAction.ToggleLoopFile, "Loop file"),
        (ShortcutAction.Screenshot, "Screenshot"),
        (ShortcutAction.OpenFile, "Open file"),
        (ShortcutAction.OpenSettings, "Settings"),
        (ShortcutAction.ToggleStats, "Info"),
        (ShortcutAction.ToggleAlwaysOnTop, "Always on top"),
        (ShortcutAction.ToggleCompactOverlay, "Mini player"),
        (ShortcutAction.ToggleShortcutsOverlay, "Shortcuts overlay"),
        (ShortcutAction.CloseWindow, "Close window")
    ];

    private static readonly Dictionary<ShortcutAction, string> LabelsByAction =
        AllActions.ToDictionary(pair => pair.Action, pair => pair.Label);

    public static string GetActionLabel(ShortcutAction action) =>
        LabelsByAction.TryGetValue(action, out string? label) ? label : action.ToString();

    public static IReadOnlyList<ShortcutCategorySpec> BuiltInCategories { get; } =
    [
        new(
            "Playback",
            "\uE768",
            [
                new("Play / Pause", ShortcutAction.PlayPause),
                new("Seek back / fwd", ShortcutAction.SeekBack, ShortcutAction.SeekForward),
                new("Frame step − / +", ShortcutAction.FrameBack, ShortcutAction.FrameForward),
                new("Speed − / +", ShortcutAction.SpeedDown, ShortcutAction.SpeedUp),
                new("Chapters", ShortcutAction.PreviousChapter, ShortcutAction.NextChapter),
                new("Previous / Next file", ShortcutAction.PreviousFile, ShortcutAction.NextFile),
                new("Loop file", ShortcutAction.ToggleLoopFile),
                new("Playlist", ShortcutAction.TogglePlaylist)
            ],
            DefaultColumn: 0),
        new(
            "Audio",
            "\uE8D6",
            [
                new("Volume − / +", ShortcutAction.VolumeDown, ShortcutAction.VolumeUp),
                new("Mute", ShortcutAction.Mute),
                new("Cycle audio", ShortcutAction.CycleAudio),
                new("Audio delay", ShortcutAction.AudioDelayDown, ShortcutAction.AudioDelayUp)
            ],
            DefaultColumn: 1),
        new(
            "Subtitles",
            "\uED1E",
            [
                new("Cycle subtitles", ShortcutAction.CycleSub),
                new("Subtitle delay", ShortcutAction.SubDelayDown, ShortcutAction.SubDelayUp)
            ],
            DefaultColumn: 0),
        new(
            "Window & Tools",
            "\uE740",
            [
                new("Fullscreen", ShortcutAction.Fullscreen),
                new("Mini player", ShortcutAction.ToggleCompactOverlay),
                new("Always on top", ShortcutAction.ToggleAlwaysOnTop),
                new("Cycle shaders", ShortcutAction.CycleShaders),
                new("Info", ShortcutAction.ToggleStats),
                new("Shortcuts overlay", ShortcutAction.ToggleShortcutsOverlay),
                new("Screenshot", ShortcutAction.Screenshot),
                new("Open file", ShortcutAction.OpenFile),
                new("Settings", ShortcutAction.OpenSettings),
                new("Close window", ShortcutAction.CloseWindow)
            ],
            DefaultColumn: 1)
    ];

    public static IReadOnlyList<ShortcutOverlaySectionSpec> OverlaySections { get; } =
    [
        new(
            "Playback",
            "\uE768",
            BuildOverlayRows(
                ShortcutAction.PlayPause,
                ShortcutAction.SeekBack,
                ShortcutAction.SeekForward,
                ShortcutAction.FrameBack,
                ShortcutAction.FrameForward,
                ShortcutAction.SpeedDown,
                ShortcutAction.SpeedUp,
                ShortcutAction.PreviousChapter,
                ShortcutAction.NextChapter,
                ShortcutAction.PreviousFile,
                ShortcutAction.NextFile,
                ShortcutAction.ToggleLoopFile,
                ShortcutAction.TogglePlaylist)),
        new(
            "Audio & Subtitles",
            "\uE8D6",
            BuildOverlayRows(
                ShortcutAction.VolumeUp,
                ShortcutAction.VolumeDown,
                ShortcutAction.Mute,
                ShortcutAction.CycleAudio,
                ShortcutAction.AudioDelayDown,
                ShortcutAction.AudioDelayUp,
                ShortcutAction.CycleSub,
                ShortcutAction.SubDelayDown,
                ShortcutAction.SubDelayUp)),
        new(
            "Window & Tools",
            "\uE771",
            BuildOverlayRows(
                ShortcutAction.Fullscreen,
                ShortcutAction.ToggleCompactOverlay,
                ShortcutAction.ToggleAlwaysOnTop,
                ShortcutAction.CycleShaders,
                ShortcutAction.ToggleStats,
                ShortcutAction.Screenshot,
                ShortcutAction.ToggleShortcutsOverlay,
                ShortcutAction.OpenFile,
                ShortcutAction.OpenSettings,
                ShortcutAction.CloseWindow))
    ];

    private static ShortcutOverlayRowSpec[] BuildOverlayRows(params ShortcutAction[] actions)
    {
        var rows = new ShortcutOverlayRowSpec[actions.Length];
        for (int i = 0; i < actions.Length; i++)
            rows[i] = new ShortcutOverlayRowSpec(actions[i], GetActionLabel(actions[i]));
        return rows;
    }
}

