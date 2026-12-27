using Microsoft.UI.Xaml.Controls;
using Cero.Core.Playback;

namespace Cero.App.Controls;

/// <summary>Builds audio, subtitle, and chapter MenuFlyout items from immutable Core snapshots.</summary>
public static class TrackFlyoutBuilder
{
    public static void PopulateTracks(
        MenuFlyout flyout,
        IReadOnlyList<TrackItem> tracks,
        bool includeOff,
        Action<string> onSelectTrackId)
    {
        ArgumentNullException.ThrowIfNull(flyout);
        PopulateTracks(flyout.Items, tracks, includeOff, onSelectTrackId);
    }

    public static void PopulateTracks(
        IList<MenuFlyoutItemBase> items,
        IReadOnlyList<TrackItem> tracks,
        bool includeOff,
        Action<string> onSelectTrackId)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(tracks);
        ArgumentNullException.ThrowIfNull(onSelectTrackId);

        items.Clear();

        if (tracks.Count == 0)
        {
            items.Add(new MenuFlyoutItem { Text = "No tracks", IsEnabled = false });
            return;
        }

        if (includeOff)
        {
            bool anySelected = tracks.Any(t => t.IsSelected);
            var offItem = new ToggleMenuFlyoutItem { Text = "Off", IsChecked = !anySelected };
            offItem.Click += (_, _) => onSelectTrackId("no");
            items.Add(offItem);
        }

        foreach (TrackItem track in tracks)
        {
            string trackId = track.Id;
            var item = new ToggleMenuFlyoutItem
            {
                Text = track.Label,
                IsChecked = track.IsSelected
            };
            item.Click += (_, _) => onSelectTrackId(trackId);
            items.Add(item);
        }
    }

    public static void PopulateChapters(
        MenuFlyout flyout,
        IReadOnlyList<ChapterItem> chapters,
        long currentChapterIndex,
        Action<long> onSelectChapterIndex)
    {
        ArgumentNullException.ThrowIfNull(flyout);
        PopulateChapters(flyout.Items, chapters, currentChapterIndex, onSelectChapterIndex);
    }

    public static void PopulateChapters(
        IList<MenuFlyoutItemBase> items,
        IReadOnlyList<ChapterItem> chapters,
        long currentChapterIndex,
        Action<long> onSelectChapterIndex)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(chapters);
        ArgumentNullException.ThrowIfNull(onSelectChapterIndex);

        items.Clear();

        if (chapters.Count == 0)
        {
            items.Add(new MenuFlyoutItem { Text = "No chapters", IsEnabled = false });
            return;
        }

        for (int i = 0; i < chapters.Count; i++)
        {
            long index = i;
            var item = new ToggleMenuFlyoutItem
            {
                Text = ChapterListParser.BuildLabel(chapters[i], i),
                IsChecked = i == currentChapterIndex
            };
            item.Click += (_, _) => onSelectChapterIndex(index);
            items.Add(item);
        }
    }
}

