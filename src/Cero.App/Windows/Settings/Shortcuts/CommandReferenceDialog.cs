using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Cero.Core.Playback;

namespace Cero.App.Windows.Settings.Shortcuts;

/// <summary>Builds the allowed/blocked mpv command reference dialog and inline expander.</summary>
internal static class CommandReferenceDialog
{
    public static async Task ShowAsync(XamlRoot? xamlRoot)
    {
        var dialog = new ContentDialog
        {
            Title = "Allowed mpv commands",
            Content = new ScrollViewer
            {
                MaxHeight = 460,
                Content = BuildContent()
            },
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = xamlRoot
        };
        await dialog.ShowAsync();
    }

    public static Expander BuildExpander() => new()
    {
        Header = "Allowed & blocked commands",
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Content = new ScrollViewer
        {
            MaxHeight = 200,
            Content = BuildContent()
        }
    };

    private static StackPanel BuildContent()
    {
        var mono = new FontFamily("Cascadia Mono, Consolas, Courier New");
        var root = new StackPanel { Spacing = 8, MaxWidth = 500 };

        void AddSection(string title, string items)
        {
            root.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold
            });
            root.Children.Add(new TextBlock
            {
                Text = items,
                FontSize = 11.5,
                FontFamily = mono,
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.85
            });
        }

        AddSection("Standalone commands", string.Join(", ", MpvCommandValidator.StandaloneCommands));
        AddSection("Property verbs", string.Join(", ", MpvCommandValidator.PropertyVerbs) + " (plus change-list for " + string.Join(", ", MpvCommandValidator.ChangeListProperties) + ")");
        AddSection("Playback properties", string.Join(", ", MpvCommandValidator.PlaybackProperties));
        AddSection("Audio properties", string.Join(", ", MpvCommandValidator.AudioProperties));
        AddSection("Subtitle properties", string.Join(", ", MpvCommandValidator.SubtitleProperties));
        AddSection("Video & rendering properties", string.Join(", ", MpvCommandValidator.VideoProperties));
        AddSection("Not allowed (UI & lifecycle)", "fullscreen, maximized, minimized, ontop, geometry, autofit, title, window-*, osd-*, input-*, show-text, show-progress, print-text, cursor-autohide, quit, quit-watch-later, stop, loadfile, loadlist, run, script-binding, script-message, keypress, mouse, screenshot-to-file, delete-current-file, write-watch-later-config");
        root.Children.Add(new TextBlock
        {
            Text = "Note: Custom mpv commands are still in progress.",
            FontSize = 11.5,
            FontStyle = global::Windows.UI.Text.FontStyle.Italic,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap
        });

        return root;
    }
}

