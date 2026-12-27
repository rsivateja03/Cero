using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Cero.Core.Playback;
using Windows.Foundation;
using Windows.UI;

namespace Cero.App.Controls;

/// <summary>Populates a text-only playlist ListView that scrolls the active file into view and marquees only the hovered/focused row.</summary>
public static class PlaylistFlyoutBuilder
{
    private const double RowWidthDip = 320.0;
    private const double RowHeightDip = 22.0;

    public static void Populate(
        ListView listView,
        PlaylistState playlist,
        Action<int> onSelectIndex,
        Action onDismissFlyout)
    {
        ArgumentNullException.ThrowIfNull(listView);
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(onSelectIndex);
        ArgumentNullException.ThrowIfNull(onDismissFlyout);

        listView.Items.Clear();

        if (!playlist.HasItems)
        {
            listView.Items.Add(new TextBlock
            {
                Text = "No files in playlist",
                FontSize = 13,
                Opacity = 0.6,
                Margin = new Thickness(8, 6, 8, 6),
                IsHitTestVisible = false
            });
            return;
        }

        Brush? accentBg = Application.Current?.Resources?["PlayerHwActiveBgBrush"] as Brush;
        Brush? accentFg = Application.Current?.Resources?["PlayerHwActiveFgBrush"] as Brush;
        Brush? normalFg = Application.Current?.Resources?["PlayerToastTextBrush"] as Brush;
        Brush hoverBg = Application.Current?.Resources?["PlayerFlyoutHoverBrush"] as Brush
            ?? new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
        Brush pressedBg = Application.Current?.Resources?["PlayerFlyoutPressedBrush"] as Brush
            ?? new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        Brush? transparentBg = null;
        Brush? fallbackAccentBg = null;

        ListViewItem? currentContainer = null;

        for (int i = 0; i < playlist.Count; i++)
        {
            int targetIndex = i;
            bool isCurrent = i == playlist.CurrentIndex;
            string name = Path.GetFileName(playlist.Items[i]);

            var transform = new TranslateTransform { X = 0 };
            var textBlock = new TextBlock
            {
                Text = name,
                FontSize = 13,
                FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isCurrent ? accentFg : normalFg,
                TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = transform
            };

            // Wrap the TextBlock in a horizontal StackPanel inside a clipped Grid so Arrange grants
            // full text width (preventing marquee cutoff) while preserving exact vertical centering.
            var textTrack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            textTrack.Children.Add(textBlock);

            var textHost = new Grid
            {
                Width = RowWidthDip,
                Height = RowHeightDip,
                VerticalAlignment = VerticalAlignment.Center,
                Clip = new RectangleGeometry { Rect = new Rect(0, 0, RowWidthDip, RowHeightDip) }
            };
            textHost.Children.Add(textTrack);

            var indexText = new TextBlock
            {
                Text = $"{i + 1}.",
                Width = 28,
                FontSize = 12,
                Opacity = isCurrent ? 0.9 : 0.55,
                Foreground = isCurrent ? accentFg : normalFg,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Right
            };
            Typography.SetNumeralAlignment(indexText, FontNumeralAlignment.Tabular);

            var rowGrid = new Grid { ColumnSpacing = 8, Padding = new Thickness(8, 5, 8, 5) };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RowWidthDip) });
            Grid.SetColumn(indexText, 0);
            Grid.SetColumn(textHost, 1);
            rowGrid.Children.Add(indexText);
            rowGrid.Children.Add(textHost);

            Brush restingBg = isCurrent
                ? (accentBg ?? (fallbackAccentBg ??= new SolidColorBrush(Color.FromArgb(0x38, 0x60, 0xA5, 0xFA))))
                : (transparentBg ??= new SolidColorBrush(Colors.Transparent));

            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(4),
                Background = restingBg,
                Child = rowGrid,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            var rowScale = new ScaleTransform { ScaleX = 1.0, ScaleY = 1.0 };
            rowBorder.RenderTransform = rowScale;

            var item = new ListViewItem
            {
                Padding = new Thickness(0),
                Margin = new Thickness(0, 1, 0, 1),
                MinHeight = 32,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = rowBorder,
                Tag = targetIndex
            };

            Storyboard? marquee = null;
            void StartRowMarquee()
            {
                marquee?.Stop();
                marquee = null;
                transform.X = 0;

                textBlock.Measure(new Size(double.PositiveInfinity, RowHeightDip));
                double overflow = textBlock.DesiredSize.Width - RowWidthDip;
                if (overflow <= 4)
                    return;

                var anim = new DoubleAnimation
                {
                    From = 0,
                    To = -overflow - 16,
                    Duration = new Duration(TimeSpan.FromSeconds(Math.Clamp(overflow / 42.0, 2.0, 10.0))),
                    BeginTime = TimeSpan.FromMilliseconds(200),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                Storyboard.SetTarget(anim, transform);
                Storyboard.SetTargetProperty(anim, "X");
                marquee = new Storyboard();
                marquee.Children.Add(anim);
                marquee.Begin();
            }

            void StopRowMarquee()
            {
                marquee?.Stop();
                marquee = null;
                transform.X = 0;
            }

            item.PointerEntered += (_, _) =>
            {
                if (!isCurrent) rowBorder.Background = hoverBg;
                StartRowMarquee();
            };
            item.PointerExited += (_, _) =>
            {
                rowBorder.Background = restingBg;
                rowScale.ScaleX = 1.0;
                rowScale.ScaleY = 1.0;
                StopRowMarquee();
            };
            item.PointerPressed += (_, _) =>
            {
                rowBorder.Background = pressedBg;
                rowScale.ScaleX = 0.985;
                rowScale.ScaleY = 0.985;
            };
            item.PointerReleased += (_, _) =>
            {
                rowBorder.Background = isCurrent ? restingBg : hoverBg;
                rowScale.ScaleX = 1.0;
                rowScale.ScaleY = 1.0;
            };
            item.GotFocus += (_, _) => StartRowMarquee();
            item.LostFocus += (_, _) => StopRowMarquee();
            item.Unloaded += (_, _) => StopRowMarquee();

            item.Tapped += (_, _) =>
            {
                StopRowMarquee();
                onDismissFlyout();
                onSelectIndex(targetIndex);
            };

            listView.Items.Add(item);
            if (isCurrent)
                currentContainer = item;
        }

        if (currentContainer is not null)
        {
            listView.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    listView.ScrollIntoView(currentContainer, ScrollIntoViewAlignment.Leading);
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
                {
                    Cero.Core.Diagnostics.AppLog.Debug(nameof(PlaylistFlyoutBuilder), "ScrollIntoView skipped during flyout transition", ex);
                }
            });
        }
    }
}

