using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Platform;

namespace Cero.App.Windows.Settings.Shortcuts;

internal sealed record ShortcutBoardCallbacks(
    Action<ShortcutAction, string?> RebindBuiltIn,
    Action<string, string> RebindCustom,
    Action<ShortcutAction> ReturnBuiltIn,
    Action<string> AddToCard,
    Action<ShortcutCard> RenameCard,
    Action<ShortcutCard> DeleteCard,
    Action<string, string> EditCustom);

/// <summary>Populates the two-column built-in and custom shortcut cards board.</summary>
internal static class ShortcutBoardBuilder
{
    public static void Populate(
        StackPanel leftColumn,
        StackPanel rightColumn,
        Preferences prefs,
        ShortcutBoardCallbacks callbacks)
    {
        leftColumn.Children.Clear();
        rightColumn.Children.Clear();

        var movedBuiltIns = new HashSet<ShortcutAction>();
        foreach (ShortcutCard card in prefs.CustomShortcutCards)
        {
            foreach (ShortcutAction action in card.BuiltInActions)
                movedBuiltIns.Add(action);
        }

        int leftWeight = 0;
        int rightWeight = 0;

        foreach (ShortcutCategorySpec category in ShortcutCatalog.BuiltInCategories)
        {
            List<FrameworkElement> rows = BuildBuiltInCategoryRows(prefs, category, movedBuiltIns, callbacks);
            if (rows.Count == 0)
                continue;

            Border cardElement = CreateCategoryCard(category.Title, category.Glyph, rows, customCard: null, callbacks);
            if (category.DefaultColumn == 0)
            {
                leftColumn.Children.Add(cardElement);
                leftWeight += rows.Count + 2;
            }
            else
            {
                rightColumn.Children.Add(cardElement);
                rightWeight += rows.Count + 2;
            }
        }

        foreach (ShortcutCard customCard in prefs.CustomShortcutCards)
        {
            List<FrameworkElement> rows = BuildCustomCardRows(prefs, customCard, callbacks);
            if (rows.Count == 0)
                rows.Add(CreateEmptyCustomCardRow());

            Border cardElement = CreateCategoryCard(customCard.Title, "\uE71D", rows, customCard, callbacks);
            if (leftWeight <= rightWeight)
            {
                leftColumn.Children.Add(cardElement);
                leftWeight += rows.Count + 2;
            }
            else
            {
                rightColumn.Children.Add(cardElement);
                rightWeight += rows.Count + 2;
            }
        }
    }

    public static UIElement BuildKeycapsVisual(ShortcutChord? chord, bool compact)
    {
        if (chord is null)
        {
            return new Border
            {
                Style = SettingsPageHelpers.GetStyle("ShortcutUnboundBorderStyle"),
                Padding = compact ? new Thickness(7, 2, 7, 2) : new Thickness(12, 5, 12, 5),
                Child = new TextBlock
                {
                    Text = "Unbound",
                    FontSize = compact ? 11 : 13,
                    FontStyle = global::Windows.UI.Text.FontStyle.Italic,
                    Opacity = 0.65
                }
            };
        }

        IReadOnlyList<string> parts = VirtualKeyMapper.FormatChordParts(chord.Value);
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = compact ? 3 : 5,
            VerticalAlignment = VerticalAlignment.Center
        };

        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "+",
                    FontSize = compact ? 10 : 12,
                    Opacity = 0.6,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            panel.Children.Add(new Border
            {
                Style = SettingsPageHelpers.GetStyle("ShortcutKeycapBorderStyle"),
                CornerRadius = new CornerRadius(compact ? 4 : 6),
                Padding = compact ? new Thickness(6, 1.5, 6, 1.5) : new Thickness(11, 5, 11, 5),
                MinWidth = compact ? 22 : 34,
                Child = new TextBlock
                {
                    Text = parts[i],
                    FontSize = compact ? 11 : 14,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            });
        }

        return panel;
    }

    private static List<FrameworkElement> BuildBuiltInCategoryRows(
        Preferences prefs,
        ShortcutCategorySpec category,
        HashSet<ShortcutAction> movedBuiltIns,
        ShortcutBoardCallbacks callbacks)
    {
        var rows = new List<FrameworkElement>();

        foreach (ShortcutRowSpec spec in category.Rows)
        {
            bool hasPrimary = !movedBuiltIns.Contains(spec.Primary);
            bool hasSecondary = spec.Secondary is { } sec && !movedBuiltIns.Contains(sec);

            if (!hasPrimary && !hasSecondary)
                continue;

            if (hasPrimary && hasSecondary && spec.Secondary is { } secondaryAction)
            {
                rows.Add(CreatePairedBuiltInRow(prefs, spec.DisplayLabel, spec.Primary, secondaryAction, callbacks));
            }
            else
            {
                ShortcutAction single = hasPrimary ? spec.Primary : spec.Secondary!.Value;
                rows.Add(CreateSingleBuiltInRow(prefs, SettingsPageHelpers.LabelFor(single), single, customCardId: null, callbacks));
            }
        }

        return rows;
    }

    private static List<FrameworkElement> BuildCustomCardRows(
        Preferences prefs,
        ShortcutCard card,
        ShortcutBoardCallbacks callbacks)
    {
        var rows = new List<FrameworkElement>();

        foreach (ShortcutAction action in card.BuiltInActions)
            rows.Add(CreateSingleBuiltInRow(prefs, SettingsPageHelpers.LabelFor(action), action, card.Id, callbacks));

        foreach (CustomShortcut item in card.CustomShortcuts)
            rows.Add(CreateCustomShortcutRow(card.Id, item, callbacks));

        return rows;
    }

    private static Border CreateCategoryCard(
        string title,
        string glyph,
        List<FrameworkElement> rows,
        ShortcutCard? customCard,
        ShortcutBoardCallbacks callbacks)
    {
        var outer = new Border
        {
            Style = SettingsPageHelpers.GetStyle("ShortcutCardBorderStyle")
        };

        var stack = new StackPanel();
        var headerGrid = new Grid
        {
            Padding = new Thickness(14, 9, customCard is null ? 14 : 8, 8)
        };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (customCard is not null)
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleStack.Children.Add(new FontIcon { Glyph = glyph, FontSize = 13 });
        titleStack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        headerGrid.Children.Add(titleStack);

        if (customCard is not null)
        {
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center
            };

            Button addBtn = CreateCardIconButton("\uE710", "Add shortcut or move built-in action");
            addBtn.Click += (_, _) => callbacks.AddToCard(customCard.Id);

            Button renameBtn = CreateCardIconButton("\uE70F", "Rename card");
            renameBtn.Click += (_, _) => callbacks.RenameCard(customCard);

            Button deleteBtn = CreateCardIconButton("\uE74D", "Delete card");
            deleteBtn.Click += (_, _) => callbacks.DeleteCard(customCard);

            actions.Children.Add(addBtn);
            actions.Children.Add(renameBtn);
            actions.Children.Add(deleteBtn);
            Grid.SetColumn(actions, 1);
            headerGrid.Children.Add(actions);
        }

        stack.Children.Add(headerGrid);

        foreach (FrameworkElement row in rows)
        {
            stack.Children.Add(new Border { Style = SettingsPageHelpers.GetStyle("ShortcutDividerStyle") });
            stack.Children.Add(row);
        }

        outer.Child = stack;
        return outer;
    }

    private static FrameworkElement CreatePairedBuiltInRow(
        Preferences prefs,
        string groupLabel,
        ShortcutAction first,
        ShortcutAction second,
        ShortcutBoardCallbacks callbacks)
    {
        var grid = new Grid
        {
            MinHeight = 38,
            Padding = new Thickness(14, 5, 10, 5),
            ColumnSpacing = 8
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock
        {
            Text = groupLabel,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var pair = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        pair.Children.Add(CreateBuiltInKeycapButton(prefs, first, customCardId: null, callbacks));
        pair.Children.Add(CreateBuiltInKeycapButton(prefs, second, customCardId: null, callbacks));

        Grid.SetColumn(pair, 1);
        grid.Children.Add(pair);
        return grid;
    }

    private static FrameworkElement CreateSingleBuiltInRow(
        Preferences prefs,
        string labelText,
        ShortcutAction action,
        string? customCardId,
        ShortcutBoardCallbacks callbacks)
    {
        var grid = new Grid
        {
            MinHeight = 38,
            Padding = new Thickness(14, 5, 10, 5),
            ColumnSpacing = 8
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labelPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        labelPanel.Children.Add(new TextBlock
        {
            Text = labelText,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (customCardId is not null)
        {
            labelPanel.Children.Add(new TextBlock
            {
                Text = "Built-in",
                FontSize = 11,
                Opacity = 0.65
            });
        }

        grid.Children.Add(labelPanel);

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        right.Children.Add(CreateBuiltInKeycapButton(prefs, action, customCardId, callbacks));
        if (customCardId is not null)
        {
            Button returnBtn = CreateCardIconButton("\uE72B", "Return to default card");
            returnBtn.Click += (_, _) => callbacks.ReturnBuiltIn(action);
            right.Children.Add(returnBtn);
        }

        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private static FrameworkElement CreateCustomShortcutRow(
        string cardId,
        CustomShortcut item,
        ShortcutBoardCallbacks callbacks)
    {
        var grid = new Grid
        {
            MinHeight = 40,
            Padding = new Thickness(14, 5, 10, 5),
            ColumnSpacing = 8
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var labelPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        titleRow.Children.Add(new TextBlock
        {
            Text = item.Label,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (item.ShowToast)
        {
            string toastPreview = ToastTextSanitizer.Sanitize(string.IsNullOrWhiteSpace(item.ToastMessage) ? item.Label : item.ToastMessage);
            var toastBadge = new FontIcon
            {
                Glyph = "\uE91C",
                FontSize = 11,
                Opacity = 0.65,
                VerticalAlignment = VerticalAlignment.Center
            };
            ToolTipService.SetToolTip(toastBadge, $"Toast: {toastPreview}");
            titleRow.Children.Add(toastBadge);
        }

        labelPanel.Children.Add(titleRow);
        labelPanel.Children.Add(new TextBlock
        {
            Text = item.Command,
            FontSize = 11,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"),
            Opacity = 0.65,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        ToolTipService.SetToolTip(labelPanel, item.Command);
        grid.Children.Add(labelPanel);

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };

        ShortcutChord? chord = ShortcutKey.TryParse(item.Key, out ShortcutKey parsed) &&
                               VirtualKeyMapper.TryToChord(parsed, out ShortcutChord mapped)
            ? mapped
            : null;
        string tooltip = chord is { } c
            ? $"{item.Label}: {VirtualKeyMapper.FormatChord(c)}\nCommand: {item.Command}\nClick to rebind"
            : $"{item.Label}: Unbound\nCommand: {item.Command}\nClick to bind";

        Button keyButton = CreateKeycapButton(chord, isModified: false, tooltip);
        keyButton.Click += (_, _) => callbacks.RebindCustom(cardId, item.Id);
        right.Children.Add(keyButton);

        Button editBtn = CreateCardIconButton("\uE70F", "Edit or delete command");
        editBtn.Click += (_, _) => callbacks.EditCustom(cardId, item.Id);
        right.Children.Add(editBtn);

        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private static FrameworkElement CreateEmptyCustomCardRow()
    {
        var row = new Grid
        {
            MinHeight = 42,
            Padding = new Thickness(14, 6, 14, 6)
        };
        row.Children.Add(new TextBlock
        {
            Text = "No shortcuts yet. Click + to add an mpv command or move a built-in action here.",
            FontSize = 12,
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });
        return row;
    }

    private static Button CreateBuiltInKeycapButton(
        Preferences prefs,
        ShortcutAction action,
        string? customCardId,
        ShortcutBoardCallbacks callbacks)
    {
        ShortcutChord? chord = VirtualKeyMapper.ResolveChord(prefs, action);
        ShortcutKey? defaultKey = SettingsPageHelpers.Defaults.ResolveKey(action);
        ShortcutKey? currentKey = prefs.ResolveKey(action);
        bool isModified = !Nullable.Equals(currentKey, defaultKey);

        string label = SettingsPageHelpers.LabelFor(action);
        string currentText = chord is { } c ? VirtualKeyMapper.FormatChord(c) : "Unbound";
        string defaultText = defaultKey is { } dk && VirtualKeyMapper.TryToChord(dk, out ShortcutChord dc)
            ? VirtualKeyMapper.FormatChord(dc)
            : "Unbound";

        string tooltip = isModified
            ? $"{label}: {currentText} (Default: {defaultText})\nClick to rebind"
            : $"{label}: {currentText}\nClick to rebind";

        Button btn = CreateKeycapButton(chord, isModified, tooltip);
        btn.Click += (_, _) => callbacks.RebindBuiltIn(action, customCardId);
        return btn;
    }

    private static Button CreateKeycapButton(ShortcutChord? chord, bool isModified, string tooltip)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (isModified)
            content.Children.Add(new Ellipse { Style = SettingsPageHelpers.GetStyle("ShortcutModifiedDotStyle") });

        content.Children.Add(BuildKeycapsVisual(chord, compact: true));

        var button = new Button
        {
            Content = content,
            Style = SettingsPageHelpers.GetStyle("ShortcutKeycapButtonStyle")
        };
        ToolTipService.SetToolTip(button, tooltip);
        return button;
    }

    private static Button CreateCardIconButton(string glyph, string tooltip)
    {
        var btn = new Button
        {
            Style = SettingsPageHelpers.GetStyle("ShortcutCardIconButtonStyle"),
            Content = new FontIcon
            {
                Glyph = glyph,
                FontSize = 12,
                Opacity = 0.85
            }
        };
        ToolTipService.SetToolTip(btn, tooltip);
        return btn;
    }
}

