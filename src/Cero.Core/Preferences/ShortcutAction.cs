using System.Text.Json.Serialization;

namespace Cero.Core.Preferences;

[JsonConverter(typeof(JsonStringEnumConverter<ShortcutAction>))]
public enum ShortcutAction
{
    [JsonStringEnumMemberName("PlayPause")] PlayPause,
    [JsonStringEnumMemberName("SeekBack")] SeekBack,
    [JsonStringEnumMemberName("SeekForward")] SeekForward,
    [JsonStringEnumMemberName("FrameBack")] FrameBack,
    [JsonStringEnumMemberName("FrameForward")] FrameForward,
    [JsonStringEnumMemberName("VolumeUp")] VolumeUp,
    [JsonStringEnumMemberName("VolumeDown")] VolumeDown,
    [JsonStringEnumMemberName("Mute")] Mute,
    [JsonStringEnumMemberName("Fullscreen")] Fullscreen,
    [JsonStringEnumMemberName("CycleSub")] CycleSub,
    [JsonStringEnumMemberName("CycleAudio")] CycleAudio,
    [JsonStringEnumMemberName("CycleShaders")] CycleShaders,
    [JsonStringEnumMemberName("SpeedDown")] SpeedDown,
    [JsonStringEnumMemberName("SpeedUp")] SpeedUp,
    [JsonStringEnumMemberName("SubDelayDown")] SubDelayDown,
    [JsonStringEnumMemberName("SubDelayUp")] SubDelayUp,
    [JsonStringEnumMemberName("AudioDelayDown")] AudioDelayDown,
    [JsonStringEnumMemberName("AudioDelayUp")] AudioDelayUp,
    [JsonStringEnumMemberName("PreviousChapter")] PreviousChapter,
    [JsonStringEnumMemberName("NextChapter")] NextChapter,
    [JsonStringEnumMemberName("PreviousFile")] PreviousFile,
    [JsonStringEnumMemberName("NextFile")] NextFile,
    [JsonStringEnumMemberName("TogglePlaylist")] TogglePlaylist,
    [JsonStringEnumMemberName("ToggleLoopFile")] ToggleLoopFile,
    [JsonStringEnumMemberName("Screenshot")] Screenshot,
    [JsonStringEnumMemberName("OpenFile")] OpenFile,
    [JsonStringEnumMemberName("OpenSettings")] OpenSettings,
    [JsonStringEnumMemberName("ToggleStats")] ToggleStats,
    [JsonStringEnumMemberName("ToggleAlwaysOnTop")] ToggleAlwaysOnTop,
    [JsonStringEnumMemberName("ToggleCompactOverlay")] ToggleCompactOverlay,
    [JsonStringEnumMemberName("ToggleShortcutsOverlay")] ToggleShortcutsOverlay,
    [JsonStringEnumMemberName("CloseWindow")] CloseWindow
}
