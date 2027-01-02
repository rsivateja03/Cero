using Microsoft.UI.Xaml.Controls;
using Cero.Core.Preferences;

namespace Cero.App.Controls;

public sealed record PlayerContextMenuState(
    bool HasMedia,
    bool IsPaused,
    bool HasPlaylistItems,
    bool HasAudioTracks,
    bool HasSubtitleTracks,
    bool HasChapters,
    bool HasShaders,
    bool IsAlwaysOnTop,
    bool IsCompactOverlay,
    bool IsFullscreen);

public sealed record PlayerContextMenuActions(
    Action TogglePlayPause,
    Action<int> SeekRelative,
    Action TogglePlaylist,
    Action<IList<MenuFlyoutItemBase>> PopulateAudioItems,
    Action<IList<MenuFlyoutItemBase>> PopulateAudioDeviceItems,
    Action<IList<MenuFlyoutItemBase>> PopulateSubtitleItems,
    Action<IList<MenuFlyoutItemBase>> PopulateChapterItems,
    Action<IList<MenuFlyoutItemBase>> PopulateShaderItems,
    Action<IList<MenuFlyoutItemBase>> PopulateSpeedItems,
    Action TakeScreenshot,
    Action ToggleInfo,
    Action ToggleAlwaysOnTop,
    Action ToggleCompactOverlay,
    Action ToggleFullscreen,
    Action ToggleShortcutsOverlay,
    Action OpenFile,
    Action LoadSubtitleFile,
    Action LoadAudioFile,
    Action OpenSettings,
    Action CloseWindow);

/// <summary>Builds the customizable text-only right-click context menu for MainWindow.</summary>
public static class PlayerContextMenuBuilder
{
    public static void Populate(
        IList<MenuFlyoutItemBase> items,
        Preferences prefs,
        PlayerContextMenuState state,
        PlayerContextMenuActions actions)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(prefs);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(actions);

        items.Clear();

        if (prefs.ShowCtxPlayPause)
            AddItem(items, state.IsPaused ? "Play" : "Pause", state.HasMedia, actions.TogglePlayPause);

        if (prefs.ShowCtxSeek)
        {
            AddItem(items, "Seek back", state.HasMedia, () => actions.SeekRelative(-1));
            AddItem(items, "Seek forward", state.HasMedia, () => actions.SeekRelative(1));
        }

        if (prefs.ShowCtxPlaylist || prefs.ShowCtxAudio || prefs.ShowCtxAudioDevice || prefs.ShowCtxSubtitles ||
            prefs.ShowCtxChapters || prefs.ShowCtxShaders || prefs.ShowCtxSpeed)
        {
            AddSeparatorIfNeeded(items);
        }

        if (prefs.ShowCtxPlaylist)
            AddItem(items, "Playlist", state.HasMedia && state.HasPlaylistItems, actions.TogglePlaylist);

        if (prefs.ShowCtxAudio)
            AddSubMenu(items, "Audio", state.HasMedia && state.HasAudioTracks, actions.PopulateAudioItems);

        if (prefs.ShowCtxAudioDevice)
            AddSubMenu(items, "Audio device", isEnabled: true, actions.PopulateAudioDeviceItems);

        if (prefs.ShowCtxSubtitles)
            AddSubMenu(items, "Subtitles", state.HasMedia && state.HasSubtitleTracks, actions.PopulateSubtitleItems);

        if (prefs.ShowCtxChapters)
            AddSubMenu(items, "Chapters", state.HasMedia && state.HasChapters, actions.PopulateChapterItems);

        if (prefs.ShowCtxShaders)
            AddSubMenu(items, "Shaders", state.HasMedia && state.HasShaders, actions.PopulateShaderItems);

        if (prefs.ShowCtxSpeed)
            AddSubMenu(items, "Speed", state.HasMedia, actions.PopulateSpeedItems);

        if (prefs.ShowCtxScreenshot || prefs.ShowCtxInfo || prefs.ShowCtxAlwaysOnTop || prefs.ShowCtxMiniPlayer || prefs.ShowCtxFullscreen)
            AddSeparatorIfNeeded(items);

        if (prefs.ShowCtxScreenshot)
            AddItem(items, "Screenshot", state.HasMedia, actions.TakeScreenshot);

        if (prefs.ShowCtxInfo)
            AddItem(items, "Info", state.HasMedia, actions.ToggleInfo);

        if (prefs.ShowCtxAlwaysOnTop)
            AddItem(items, state.IsAlwaysOnTop ? "Unpin from top" : "Always on top", isEnabled: !state.IsCompactOverlay, actions.ToggleAlwaysOnTop);

        if (prefs.ShowCtxMiniPlayer)
            AddItem(items, state.IsCompactOverlay ? "Exit mini player" : "Mini player", state.HasMedia || state.IsCompactOverlay, actions.ToggleCompactOverlay);

        if (prefs.ShowCtxFullscreen)
            AddItem(items, state.IsFullscreen ? "Exit fullscreen" : "Fullscreen", isEnabled: true, actions.ToggleFullscreen);

        AddSeparatorIfNeeded(items);

        if (prefs.ShowCtxShortcuts)
            AddItem(items, "Keyboard shortcuts (?)", isEnabled: true, actions.ToggleShortcutsOverlay);

        var openSub = new MenuFlyoutSubItem { Text = "Open" };
        AddItem(openSub.Items, "Video file…", isEnabled: true, actions.OpenFile);
        AddItem(openSub.Items, "Subtitle file…", state.HasMedia, actions.LoadSubtitleFile);
        AddItem(openSub.Items, "Audio file…", state.HasMedia, actions.LoadAudioFile);
        items.Add(openSub);

        AddItem(items, "Settings", isEnabled: true, actions.OpenSettings);
        AddItem(items, "Close", isEnabled: true, actions.CloseWindow);
    }

    private static void AddSeparatorIfNeeded(IList<MenuFlyoutItemBase> items)
    {
        if (items.Count > 0 && items[^1] is not MenuFlyoutSeparator)
            items.Add(new MenuFlyoutSeparator());
    }

    private static void AddItem(IList<MenuFlyoutItemBase> items, string text, bool isEnabled, Action onClick)
    {
        var item = new MenuFlyoutItem { Text = text, IsEnabled = isEnabled };
        item.Click += (_, _) => onClick();
        items.Add(item);
    }

    private static void AddSubMenu(
        IList<MenuFlyoutItemBase> items,
        string text,
        bool isEnabled,
        Action<IList<MenuFlyoutItemBase>> populate)
    {
        var sub = new MenuFlyoutSubItem { Text = text, IsEnabled = isEnabled };
        if (isEnabled)
            populate(sub.Items);
        items.Add(sub);
    }
}

