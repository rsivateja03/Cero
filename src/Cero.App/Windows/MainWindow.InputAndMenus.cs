using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Cero.App.Controllers;
using Cero.App.Controls;
using Cero.App.Engine;
using Cero.Core.Diagnostics;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Native.Win32;
using Cero.Platform;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;
using WinRT.Interop;

namespace Cero.App.Windows;

public sealed partial class MainWindow
{
    private void VideoSwapChainPanel_Tapped(object sender, TappedRoutedEventArgs e) =>
        RestoreKeyboardFocus();

    private void VideoSwapChainPanel_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (!_composer.Session.HasMedia || ShortcutsOverlay.IsOpen)
            return;

        switch (Program.PreferencesStore.Current.DoubleClickAction)
        {
            case ClickGestureAction.Fullscreen:
                _composer.Chrome.ToggleFullscreen();
                break;
            case ClickGestureAction.PlayPause:
                _composer.Transport.TogglePlayPause();
                break;
        }
    }

    private void VideoSwapChainPanel_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        switch (Program.PreferencesStore.Current.RightClickAction)
        {
            case ClickGestureAction.ContextMenu:
                PlayerContextMenu.ShowAt(VideoSwapChainPanel, e.GetPosition(VideoSwapChainPanel));
                e.Handled = true;
                break;
            case ClickGestureAction.PlayPause:
                if (_composer.Session.HasMedia && !ShortcutsOverlay.IsOpen)
                    _composer.Transport.TogglePlayPause();
                e.Handled = true;
                break;
            case ClickGestureAction.Fullscreen:
                if (_composer.Session.HasMedia && !ShortcutsOverlay.IsOpen)
                    _composer.Chrome.ToggleFullscreen();
                e.Handled = true;
                break;
            case ClickGestureAction.Off:
                e.Handled = true;
                break;
        }
    }

    private void RootGrid_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (!_composer.Session.HasMedia || ShortcutsOverlay.IsOpen)
            return;

        if (e.OriginalSource is DependencyObject src && IsInsideFlyoutOrOverlay(src))
            return;

        var props = e.GetCurrentPoint(RootGrid).Properties;
        int delta = props.MouseWheelDelta;
        if (delta == 0)
            return;

        bool shiftDown = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        if (_composer.TouchpadGestures.HandleWheelDelta(props.IsHorizontalMouseWheel, delta, shiftDown))
            e.Handled = true;
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_composer.Session.HasMedia || ShortcutsOverlay.IsOpen)
            return;

        if (!e.GetCurrentPoint(RootGrid).Properties.IsMiddleButtonPressed)
            return;

        switch (Program.PreferencesStore.Current.MiddleClickAction)
        {
            case ClickGestureAction.PlayPause:
                _composer.Transport.TogglePlayPause();
                e.Handled = true;
                break;
            case ClickGestureAction.Fullscreen:
                _composer.Chrome.ToggleFullscreen();
                e.Handled = true;
                break;
        }
    }

    private static bool IsInsideFlyoutOrOverlay(DependencyObject obj)
    {
        DependencyObject? cur = obj;
        while (cur is not null)
        {
            if (cur is Microsoft.UI.Xaml.Controls.Primitives.Popup or ListView or MenuFlyoutPresenter or FlyoutPresenter)
                return true;
            cur = VisualTreeHelper.GetParent(cur);
        }

        return false;
    }

    private void RootGrid_DragOver(object sender, DragEventArgs e) =>
        _composer.Drop.HandleDragOver(e);

    private async void RootGrid_Drop(object sender, DragEventArgs e) =>
        await _composer.Drop.HandleDropAsync(e);

    private void RootGrid_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        Point pos = e.GetCurrentPoint(RootGrid).Position;
        // Ignore synthetic jitter fired when the title bar collapses/expands or layout updates.
        if (Math.Abs(pos.X - _lastPointerPos.X) < 1.5 && Math.Abs(pos.Y - _lastPointerPos.Y) < 1.5)
            return;

        _lastPointerPos = pos;

        bool nearTop = _composer.Chrome.IsCompactOverlay || pos.Y <= TopBarController.ProximityHeightDip;
        bool nearBottom = _composer.Chrome.IsCompactOverlay || pos.Y >= RootGrid.ActualHeight - OsdController.ProximityHeightDip;

        _composer.TopBar.SetPointerNearTop(nearTop);
        _composer.Osd.SetPointerNearBottom(nearBottom);
        _composer.Cursor.NotifyPointerActivity();
    }

    private void RootGrid_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _composer.TopBar.SetPointerNearTop(false);
        _composer.Osd.SetPointerNearBottom(false);
        _composer.Cursor.ForceVisible();
    }

    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e) =>
        _composer.Keyboard.HandleKeyDown(e);

    private void RootGrid_KeyUp(object sender, KeyRoutedEventArgs e) =>
        _composer.Keyboard.HandleKeyUp(e);

    private void OsdBar_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _composer.Osd.SetPointerInsideOsd(true);
        _composer.Cursor.ForceVisible();
    }

    private void OsdBar_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        Point pos = e.GetCurrentPoint(RootGrid).Position;
        _composer.Osd.SetPointerNearBottom(pos.Y >= RootGrid.ActualHeight - OsdController.ProximityHeightDip);
        _composer.Osd.SetPointerInsideOsd(false);
        _composer.Cursor.NotifyPointerActivity();
    }

    private void MiniCenterControls_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _composer.Osd.SetPointerInsideOsd(true);
        _composer.TopBar.SetPointerNearTop(true);
        _composer.Cursor.ForceVisible();
    }

    private void MiniCenterControls_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _composer.Osd.SetPointerInsideOsd(false);
        _composer.TopBar.SetPointerNearTop(false);
        _composer.Cursor.NotifyPointerActivity();
    }

    private void OsdTitleContainer_SizeChanged(object sender, SizeChangedEventArgs e) =>
        _composer.Osd.UpdateTitleClip();

    private void OsdTitleContainer_PointerEntered(object sender, PointerRoutedEventArgs e) =>
        _composer.Osd.StartMarquee();

    private void OsdTitleContainer_PointerExited(object sender, PointerRoutedEventArgs e) =>
        _composer.Osd.StopMarquee();

    private void AudioTrackFlyout_Opening(object sender, object e)
    {
        _composer.Keyboard.CancelSpaceHold();
        _composer.Osd.SetFlyoutOpen(true);
        _composer.Tracks.PopulateAudioFlyout(AudioTrackFlyout);
    }

    private void AudioDeviceFlyout_Opening(object sender, object e)
    {
        _composer.Keyboard.CancelSpaceHold();
        _composer.Osd.SetFlyoutOpen(true);
        PopulateAudioDeviceItems(AudioDeviceFlyout.Items);
    }

    private void PopulateAudioDeviceItems(IList<MenuFlyoutItemBase> target)
    {
        target.Clear();

        string selectedDevice = Program.PreferencesStore.Current.AudioDevice;
        IReadOnlyList<AudioDeviceItem> devices = _composer.Engine.GetAudioDevices();
        bool matched = false;

        foreach (AudioDeviceItem device in devices)
        {
            string targetName = device.Name;
            string targetDesc = device.Description;
            bool isSelected = string.Equals(device.Name, selectedDevice, StringComparison.OrdinalIgnoreCase);
            if (isSelected)
                matched = true;

            var item = new ToggleMenuFlyoutItem
            {
                Text = targetDesc,
                IsChecked = isSelected
            };
            item.Click += (_, _) =>
            {
                Program.PreferencesStore.Update(p => p with { AudioDevice = targetName });
                _composer.Toast.Show($"Audio device: {targetDesc}", icon: AppIconId.Audio);
            };
            target.Add(item);
        }

        if (!matched && !string.IsNullOrWhiteSpace(selectedDevice))
        {
            target.Add(new ToggleMenuFlyoutItem
            {
                Text = $"{selectedDevice} (not connected)",
                IsChecked = true,
                IsEnabled = false
            });
        }
    }

    private void SubtitleTrackFlyout_Opening(object sender, object e)
    {
        _composer.Keyboard.CancelSpaceHold();
        _composer.Osd.SetFlyoutOpen(true);
        _composer.Tracks.PopulateSubtitleFlyout(SubtitleTrackFlyout);
    }

    private void ChapterFlyout_Opening(object sender, object e)
    {
        _composer.Keyboard.CancelSpaceHold();
        _composer.Osd.SetFlyoutOpen(true);
        _composer.Tracks.PopulateChapterFlyout(ChapterFlyout);
    }

    private void Flyout_Closed(object sender, object e)
    {
        _composer.Osd.SetFlyoutOpen(false);
        _composer.Cursor.Refresh();
        RestoreKeyboardFocus();
    }

    private void ContextMenu_Closed(object sender, object e)
    {
        _composer.Osd.SetContextMenuOpen(false);
        _composer.Cursor.Refresh();
        RestoreKeyboardFocus();
    }

    private void TogglePlaylistFlyout()
    {
        if (!_composer.Session.HasMedia)
            return;

        if (PlaylistFlyout.IsOpen)
        {
            PlaylistFlyout.Hide();
            return;
        }

        WindowNativeMethods.ResetCursorToArrow();
        _composer.Chrome.ScheduleCursorRefresh();
        if (PlaylistButton.Visibility == Visibility.Visible)
            PlaylistFlyout.ShowAt(PlaylistButton);
        else
            PlaylistFlyout.ShowAt(PlayPauseButton);
    }

    private void StatsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_composer.Session.HasMedia)
            StatsOverlay.Toggle();
        RestoreKeyboardFocus();
    }

    private void PreviousTrackButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Playlist.PlayPrevious();
        RestoreKeyboardFocus();
    }

    private void SeekBackButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Transport.SeekRelative(-1);
        RestoreKeyboardFocus();
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Transport.TogglePlayPause();
        RestoreKeyboardFocus();
    }

    private void SeekForwardButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Transport.SeekRelative(1);
        RestoreKeyboardFocus();
    }

    private void NextTrackButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Playlist.PlayNext();
        RestoreKeyboardFocus();
    }

    private void MuteButton_Click(object sender, RoutedEventArgs e)
    {
        _composer.Volume.ToggleMute();
        RestoreKeyboardFocus();
    }

    private static readonly double[] PlaybackSpeeds = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 2.5, 3.0];

    private void SpeedFlyout_Opening(object sender, object e)
    {
        _composer.Keyboard.CancelSpaceHold();
        _composer.Osd.SetFlyoutOpen(true);
        PopulateSpeedItems(SpeedFlyout.Items);
    }

    private void PopulateSpeedItems(IList<MenuFlyoutItemBase> target)
    {
        target.Clear();
        foreach (double speed in PlaybackSpeeds)
        {
            double selected = speed;
            var item = new ToggleMenuFlyoutItem
            {
                Text = $"{speed:0.##}x",
                IsChecked = Math.Abs(_composer.Session.Speed - speed) < 0.01
            };
            item.Click += (_, _) =>
            {
                if (!_composer.Session.HasMedia)
                    return;

                _composer.Session.Speed = selected;
                _composer.Engine.SetSpeed(selected);
                UpdateOsdActiveIndicators();
                _composer.Toast.Show($"Speed {selected:0.##}x", icon: AppIconId.Speed);
            };
            target.Add(item);
        }
    }

    private void ScreenshotButton_Click(object sender, RoutedEventArgs e)
    {
        TakeScreenshot();
        RestoreKeyboardFocus();
    }

    private bool _isOpenFileDialogOpen;

    private void BrowseEmptyState_Click(Hyperlink sender, HyperlinkClickEventArgs args) => OpenFileDialog();

    private void OpenFileDialog() => _ = OpenFileDialogAsync();

    private async Task OpenFileDialogAsync()
    {
        if (await PickSingleFileAsync(MediaExtensions.Video) is string path)
            _composer.Playlist.LoadVideo(path);
    }

    private async Task LoadSubtitleFileAsync()
    {
        if (!_composer.Session.HasMedia)
            return;

        if (await PickSingleFileAsync(MediaExtensions.Subtitle) is string path && _composer.Session.HasMedia && !_isClosing)
        {
            _composer.Engine.AddSubtitle(path);
            _composer.Toast.Show($"Subtitle loaded: {Path.GetFileName(path)}", icon: AppIconId.Subtitles);
        }
    }

    private async Task LoadAudioFileAsync()
    {
        if (!_composer.Session.HasMedia)
            return;

        if (await PickSingleFileAsync(MediaExtensions.Audio) is string path && _composer.Session.HasMedia && !_isClosing)
        {
            _composer.Engine.AddAudio(path);
            _composer.Toast.Show($"Audio loaded: {Path.GetFileName(path)}", icon: AppIconId.Audio);
        }
    }

    private async Task<string?> PickSingleFileAsync(IReadOnlyList<string> extensions)
    {
        if (_isClosing || _isOpenFileDialogOpen)
            return null;

        _isOpenFileDialogOpen = true;
        try
        {
            var picker = new FileOpenPicker(AppWindow.Id);
            foreach (string ext in extensions)
                picker.FileTypeFilter.Add(ext);

            PickFileResult? file = await picker.PickSingleFileAsync();
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || _isClosing)
                return null;

            return file.Path;
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(MainWindow), "Open file dialog failed", ex);
            return null;
        }
        finally
        {
            _isOpenFileDialogOpen = false;
            if (!_isClosing)
                RestoreKeyboardFocus();
        }
    }

    private void ShadersFlyout_Opening(object sender, object e)
    {
        _composer.Keyboard.CancelSpaceHold();
        _composer.Osd.SetFlyoutOpen(true);
        _composer.Shaders.PopulateItems(ShadersFlyout.Items);
    }

    private void PlaylistFlyout_Opening(object sender, object e)
    {
        _composer.Keyboard.CancelSpaceHold();
        _composer.Osd.SetFlyoutOpen(true);
        PlaylistFlyoutBuilder.Populate(
            PlaylistListView,
            _composer.Playlist.CurrentPlaylist,
            isPaused: _composer.Session.IsPaused);
    }

    private void PlaylistFlyout_Opened(object sender, object e)
    {
        PlaylistFlyoutBuilder.ScrollToCenter(PlaylistListView, _composer.Playlist.CurrentPlaylist.CurrentIndex);
    }

    private void PlaylistListView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ListViewItem { Tag: int targetIndex })
        {
            PlaylistFlyout.Hide();
            _composer.Playlist.PlayAtIndex(targetIndex);
        }
        else if (e.ClickedItem is Border { Parent: ListViewItem { Tag: int parentIndex } })
        {
            PlaylistFlyout.Hide();
            _composer.Playlist.PlayAtIndex(parentIndex);
        }
    }

    private void PlayerContextMenu_Opening(object sender, object e)
    {
        _composer.Keyboard.CancelSpaceHold();
        _composer.Osd.SetContextMenuOpen(true);
        _composer.Cursor.ForceVisible();
        WindowNativeMethods.ResetCursorToArrow();
        _composer.Chrome.ScheduleCursorRefresh(includeSettle: true);
        var prefs = Program.PreferencesStore.Current;
        var state = new PlayerContextMenuState(
            HasMedia: _composer.Session.HasMedia,
            IsPaused: _composer.Session.IsPaused,
            HasPlaylistItems: _composer.Playlist.CurrentPlaylist.HasItems,
            HasAudioTracks: _composer.Session.AudioTracks.Count > 0,
            HasSubtitleTracks: _composer.Session.SubtitleTracks.Count > 0,
            HasChapters: _composer.Session.Chapters.Count > 0,
            HasShaders: prefs.ShaderPaths.Count > 0,
            IsAlwaysOnTop: _composer.Chrome.IsAlwaysOnTop,
            IsCompactOverlay: _composer.Chrome.IsCompactOverlay,
            IsFullscreen: _composer.Chrome.IsFullscreen);
        var actions = new PlayerContextMenuActions(
            TogglePlayPause: _composer.Transport.TogglePlayPause,
            SeekRelative: _composer.Transport.SeekRelative,
            TogglePlaylist: TogglePlaylistFlyout,
            PopulateAudioItems: _composer.Tracks.PopulateAudioItems,
            PopulateAudioDeviceItems: PopulateAudioDeviceItems,
            PopulateSubtitleItems: _composer.Tracks.PopulateSubtitleItems,
            PopulateChapterItems: _composer.Tracks.PopulateChapterItems,
            PopulateShaderItems: _composer.Shaders.PopulateItems,
            PopulateSpeedItems: PopulateSpeedItems,
            TakeScreenshot: TakeScreenshot,
            ToggleInfo: () =>
            {
                if (_composer.Session.HasMedia)
                    StatsOverlay.Toggle();
            },
            ToggleAlwaysOnTop: ToggleAlwaysOnTop,
            ToggleCompactOverlay: ToggleCompactOverlay,
            ToggleFullscreen: _composer.Chrome.ToggleFullscreen,
            ToggleShortcutsOverlay: ShortcutsOverlay.Toggle,
            OpenFile: OpenFileDialog,
            LoadSubtitleFile: () => _ = LoadSubtitleFileAsync(),
            LoadAudioFile: () => _ = LoadAudioFileAsync(),
            OpenSettings: () => OpenSettings(),
            CloseWindow: Close);

        PlayerContextMenuBuilder.Populate(PlayerContextMenu.Items, prefs, state, actions);
    }

}
