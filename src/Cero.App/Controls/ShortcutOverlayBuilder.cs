using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Cero.Core.Preferences;
using Cero.Platform;
using Windows.UI;

namespace Cero.App.Controls;

/// <summary>Populates the in-player keyboard shortcuts reference overlay using StatsOverlay section cards.</summary>
public static class ShortcutOverlayBuilder
{
    public static void Populate(StackPanel leftColumn, StackPanel rightColumn, Preferences prefs)
    {
        ArgumentNullException.ThrowIfNull(leftColumn);
        ArgumentNullException.ThrowIfNull(rightColumn);
        ArgumentNullException.ThrowIfNull(prefs);

        leftColumn.Children.Clear();
        rightColumn.Children.Clear();

        IReadOnlyList<ShortcutOverlaySectionSpec> sections = ShortcutCatalog.OverlaySections;
        for (int i = 0; i < sections.Count; i++)
        {
            ShortcutOverlaySectionSpec section = sections[i];
            var items = new List<(string Label, string KeyLabel)>(section.Rows.Count);
            foreach (ShortcutOverlayRowSpec row in section.Rows)
            {
                ShortcutChord? chord = VirtualKeyMapper.ResolveChord(prefs, row.Action);
                items.Add((row.Label, chord is { } c ? FormatChordCompact(c) : "Unbound"));
            }

            StackPanel target = i == 0 ? leftColumn : rightColumn;
            target.Children.Add(BuildSectionCard(section.Title, section.Glyph, items));
        }

        // Include custom shortcut commands if any exist.
        var customItems = new List<(string Label, string KeyLabel)>();
        foreach (ShortcutCard card in prefs.CustomShortcutCards)
        {
            foreach (CustomShortcut custom in card.CustomShortcuts)
            {
                string keyLabel = ShortcutKey.TryParse(custom.Key, out ShortcutKey sk) &&
                                  VirtualKeyMapper.TryToChord(sk, out ShortcutChord chord)
                    ? FormatChordCompact(chord)
                    : "Unbound";
                customItems.Add((custom.Label, keyLabel));
            }
        }

        if (customItems.Count > 0)
            leftColumn.Children.Add(BuildSectionCard("Custom Commands", "\uE943", customItems));
    }

    private static string FormatChordCompact(ShortcutChord chord) =>
        string.Join('+', VirtualKeyMapper.FormatChordParts(chord));

    private static Border BuildSectionCard(string title, string iconGlyph, IReadOnlyList<(string Label, string KeyLabel)> rows)
    {
        var resources = Application.Current?.Resources;
        Style? sectionStyle = resources?["PlayerStatsSectionStyle"] as Style;
        Brush? accentBrush = resources?["PlayerHwActiveFgBrush"] as Brush;
        Brush? labelBrush = resources?["PlayerStatsLabelBrush"] as Brush;
        Brush? valueBrush = resources?["PlayerStatsValueBrush"] as Brush;
        Brush? pillBg = resources?["PlayerHwOffBgBrush"] as Brush ?? new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
        CornerRadius pillRadius = resources?["ControlCornerRadius"] is CornerRadius cr ? cr : new CornerRadius(4);

        var headerRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6
        };
        headerRow.Children.Add(new FontIcon
        {
            FontFamily = new FontFamily("Segoe Fluent Icons"),
            Glyph = iconGlyph,
            FontSize = 12,
            Foreground = accentBrush,
            IsHitTestVisible = false
        });
        headerRow.Children.Add(new TextBlock
        {
            Text = title.ToUpperInvariant(),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            CharacterSpacing = 80,
            Foreground = labelBrush,
            VerticalAlignment = VerticalAlignment.Center
        });

        var content = new StackPanel { Spacing = 5 };
        content.Children.Add(headerRow);

        var grid = new Grid { RowSpacing = 3, ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var (label, keyLabel) = rows[rowIndex];

            var nameBlock = new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = labelBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            bool unbound = string.Equals(keyLabel, "Unbound", StringComparison.Ordinal);
            var keyText = new TextBlock
            {
                Text = keyLabel,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = valueBrush,
                Opacity = unbound ? 0.4 : 1.0
            };
            var keyBadge = new Border
            {
                Background = pillBg,
                CornerRadius = pillRadius,
                Padding = new Thickness(6, 1, 6, 1),
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = keyText
            };

            Grid.SetRow(nameBlock, rowIndex);
            Grid.SetColumn(nameBlock, 0);
            Grid.SetRow(keyBadge, rowIndex);
            Grid.SetColumn(keyBadge, 1);
            grid.Children.Add(nameBlock);
            grid.Children.Add(keyBadge);
        }

        content.Children.Add(grid);

        var card = new Border { Child = content };
        if (sectionStyle is not null)
            card.Style = sectionStyle;
        return card;
    }
}
