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

/// <summary>Populates a text-only playlist ListView that centers the active file on open and marquees only the hovered/focused row.</summary>
public static class PlaylistFlyoutBuilder
{
    private const double RowWidthDip = 320.0;
    private const double RowHeightDip = 20.0;

    public static void Populate(
        ListView listView,
        PlaylistState playlist,
        bool isPaused = false)
    {
        ArgumentNullException.ThrowIfNull(listView);
        ArgumentNullException.ThrowIfNull(playlist);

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

        ResourceDictionary? resources = Application.Current?.Resources;
        Brush? normalFg = resources?["MenuFlyoutItemForeground"] as Brush
            ?? resources?["TextFillColorPrimaryBrush"] as Brush;
        Brush? accentDotBrush = resources?["PlayerHwActiveFgBrush"] as Brush
            ?? resources?["PlayerAccentBrush"] as Brush
            ?? normalFg;
        Brush hoverBg = resources?["MenuFlyoutSubItemBackgroundPointerOver"] as Brush
            ?? resources?["SubtleFillColorSecondaryBrush"] as Brush
            ?? new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        Brush pressedBg = resources?["MenuFlyoutSubItemBackgroundPressed"] as Brush
            ?? resources?["SubtleFillColorTertiaryBrush"] as Brush
            ?? new SolidColorBrush(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));
        Brush transparentBg = new SolidColorBrush(Colors.Transparent);
        double fontSize = resources?["ControlContentThemeFontSize"] is double fs ? fs : 14.0;
        Thickness itemPadding = resources?["MenuFlyoutItemThemePadding"] is Thickness pad
            ? pad
            : new Thickness(11, 9, 11, 10);
        Thickness itemMargin = resources?["MenuFlyoutItemMargin"] is Thickness mar
            ? mar
            : new Thickness(4, 2, 4, 2);
        CornerRadius itemCornerRadius = resources?["ControlCornerRadius"] is CornerRadius cr
            ? cr
            : new CornerRadius(4);

        for (int i = 0; i < playlist.Count; i++)
        {
            int targetIndex = i;
            bool isCurrent = i == playlist.CurrentIndex;
            string name = Path.GetFileName(playlist.Items[i]);

            var transform = new TranslateTransform { X = 0 };
            var textBlock = new TextBlock
            {
                Text = name,
                FontSize = fontSize,
                FontWeight = FontWeights.Normal,
                Foreground = normalFg,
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
                MinHeight = RowHeightDip,
                VerticalAlignment = VerticalAlignment.Center,
                Clip = new RectangleGeometry { Rect = new Rect(0, 0, RowWidthDip, RowHeightDip * 2) }
            };
            textHost.SizeChanged += (_, e) =>
            {
                if (textHost.Clip is RectangleGeometry clip)
                    clip.Rect = new Rect(0, 0, Math.Max(0, e.NewSize.Width), Math.Max(0, e.NewSize.Height));
            };
            textHost.Children.Add(textTrack);

            // Width 12 + right margin 16 matches ToggleMenuFlyoutItem's CheckGlyph slot.
            var dotHost = new Grid
            {
                Width = 12,
                Margin = new Thickness(0, 0, 16, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            Storyboard? dotPulse = null;
            if (isCurrent)
            {
                var liveDot = new Microsoft.UI.Xaml.Shapes.Ellipse
                {
                    Width = 5,
                    Height = 5,
                    Fill = accentDotBrush,
                    Opacity = 1.0,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                };
                dotHost.Children.Add(liveDot);

                if (!isPaused)
                {
                    var pulseAnim = new DoubleAnimation
                    {
                        From = 1.0,
                        To = 0.35,
                        Duration = new Duration(TimeSpan.FromMilliseconds(900)),
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever,
                        EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                    };
                    Storyboard.SetTarget(pulseAnim, liveDot);
                    Storyboard.SetTargetProperty(pulseAnim, "Opacity");
                    dotPulse = new Storyboard();
                    dotPulse.Children.Add(pulseAnim);

                    liveDot.Loaded += (_, _) =>
                    {
                        dotPulse.Stop();
                        dotPulse.Begin();
                    };
                    liveDot.Unloaded += (_, _) =>
                    {
                        dotPulse.Stop();
                        liveDot.Opacity = 1.0;
                    };
                }
            }

            var rowGrid = new Grid { Padding = itemPadding };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RowWidthDip) });
            Grid.SetColumn(dotHost, 0);
            Grid.SetColumn(textHost, 1);
            rowGrid.Children.Add(dotHost);
            rowGrid.Children.Add(textHost);

            var rowBorder = new Border
            {
                CornerRadius = itemCornerRadius,
                Margin = itemMargin,
                Background = transparentBg,
                Child = rowGrid
            };

            var item = new ListViewItem
            {
                Padding = new Thickness(0),
                Margin = new Thickness(0),
                MinHeight = 0,
                UseSystemFocusVisuals = false,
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
                rowBorder.Background = hoverBg;
                StartRowMarquee();
            };
            item.PointerExited += (_, _) =>
            {
                bool stillFocused = item.FocusState != FocusState.Unfocused;
                rowBorder.Background = stillFocused ? hoverBg : transparentBg;
                if (!stillFocused)
                    StopRowMarquee();
            };
            item.PointerPressed += (_, _) => rowBorder.Background = pressedBg;
            item.PointerReleased += (_, _) => rowBorder.Background = hoverBg;
            item.GotFocus += (_, _) =>
            {
                rowBorder.Background = hoverBg;
                StartRowMarquee();
            };
            item.LostFocus += (_, _) =>
            {
                rowBorder.Background = transparentBg;
                StopRowMarquee();
            };
            item.Unloaded += (_, _) =>
            {
                StopRowMarquee();
                dotPulse?.Stop();
            };

            listView.Items.Add(item);
        }
    }

    /// <summary>Centers the active playlist row vertically after the flyout has opened and laid out.</summary>
    public static void ScrollToCenter(ListView listView, int currentIndex)
    {
        ArgumentNullException.ThrowIfNull(listView);

        if (currentIndex < 0 || currentIndex >= listView.Items.Count ||
            listView.Items[currentIndex] is not ListViewItem target)
        {
            return;
        }

        try
        {
            listView.UpdateLayout();
            ScrollViewer? scrollViewer = FindDescendant<ScrollViewer>(listView);
            if (scrollViewer is null || scrollViewer.ViewportHeight <= 0)
            {
                listView.DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    () =>
                    {
                        if (listView.IsLoaded)
                            CenterItem(listView, target);
                    });
                return;
            }

            CenterItem(listView, target, scrollViewer);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            Cero.Core.Diagnostics.AppLog.Debug(nameof(PlaylistFlyoutBuilder), "ScrollToCenter skipped during flyout transition", ex);
        }
    }

    private static void CenterItem(ListView listView, ListViewItem target, ScrollViewer? scrollViewer = null)
    {
        try
        {
            if (!listView.Items.Contains(target))
                return;

            listView.UpdateLayout();
            scrollViewer ??= FindDescendant<ScrollViewer>(listView);
            if (scrollViewer is not null && scrollViewer.ViewportHeight > 0 && scrollViewer.ScrollableHeight > 0)
            {
                if (target.ActualHeight <= 0)
                {
                    listView.ScrollIntoView(target, ScrollIntoViewAlignment.Default);
                    listView.UpdateLayout();
                }

                if (target.ActualHeight > 0)
                {
                    Point originInViewer = target.TransformToVisual(scrollViewer).TransformPoint(new Point(0, 0));
                    double itemTop = originInViewer.Y + scrollViewer.VerticalOffset;
                    double centeredOffset = Math.Clamp(
                        itemTop + (target.ActualHeight / 2.0) - (scrollViewer.ViewportHeight / 2.0),
                        0.0,
                        scrollViewer.ScrollableHeight);

                    _ = scrollViewer.ChangeView(
                        horizontalOffset: null,
                        verticalOffset: centeredOffset,
                        zoomFactor: null,
                        disableAnimation: true);
                }
            }

            _ = target.Focus(FocusState.Programmatic);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            Cero.Core.Diagnostics.AppLog.Debug(nameof(PlaylistFlyoutBuilder), "CenterItem skipped during flyout transition", ex);
        }
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                return match;

            if (FindDescendant<T>(child) is T nested)
                return nested;
        }

        return null;
    }
}

