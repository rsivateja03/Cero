using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Cero.Core.Diagnostics;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Platform;
using Windows.System;

namespace Cero.App.Windows;

public sealed partial class SettingsWindow
{
    private void BuildShortcutRows()
    {
        ShortcutsLeftColumn.Children.Clear();
        ShortcutsRightColumn.Children.Clear();

        Preferences prefs = _store.Current;

        var movedBuiltIns = new HashSet<ShortcutAction>();
        foreach (ShortcutCard card in prefs.CustomShortcutCards)
        {
            foreach (ShortcutAction action in card.BuiltInActions)
                movedBuiltIns.Add(action);
        }

        int leftWeight = 0;
        int rightWeight = 0;

        // Built-in fixed 2x2 category cards
        foreach (ShortcutCategorySpec category in ShortcutCatalog.BuiltInCategories)
        {
            var rows = BuildBuiltInCategoryRows(prefs, category, movedBuiltIns);
            if (rows.Count == 0)
                continue;

            Border cardElement = CreateCategoryCard(category.Title, category.Glyph, rows, customCard: null);
            if (category.DefaultColumn == 0)
            {
                ShortcutsLeftColumn.Children.Add(cardElement);
                leftWeight += rows.Count + 2;
            }
            else
            {
                ShortcutsRightColumn.Children.Add(cardElement);
                rightWeight += rows.Count + 2;
            }
        }

        // User-created custom cards balanced beneath the 4 built-in cards
        foreach (ShortcutCard customCard in prefs.CustomShortcutCards)
        {
            var rows = BuildCustomCardRows(prefs, customCard);
            if (rows.Count == 0)
                rows.Add(CreateEmptyCustomCardRow(customCard));

            Border cardElement = CreateCategoryCard(customCard.Title, "\uE71D", rows, customCard);
            if (leftWeight <= rightWeight)
            {
                ShortcutsLeftColumn.Children.Add(cardElement);
                leftWeight += rows.Count + 2;
            }
            else
            {
                ShortcutsRightColumn.Children.Add(cardElement);
                rightWeight += rows.Count + 2;
            }
        }
    }

    private List<FrameworkElement> BuildBuiltInCategoryRows(
        Preferences prefs,
        ShortcutCategorySpec category,
        HashSet<ShortcutAction> movedBuiltIns)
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
                rows.Add(CreatePairedBuiltInRow(prefs, spec.DisplayLabel, spec.Primary, secondaryAction));
            }
            else
            {
                ShortcutAction single = hasPrimary ? spec.Primary : spec.Secondary!.Value;
                rows.Add(CreateSingleBuiltInRow(prefs, LabelFor(single), single, customCardId: null));
            }
        }

        return rows;
    }

    private List<FrameworkElement> BuildCustomCardRows(Preferences prefs, ShortcutCard card)
    {
        var rows = new List<FrameworkElement>();

        foreach (ShortcutAction action in card.BuiltInActions)
            rows.Add(CreateSingleBuiltInRow(prefs, LabelFor(action), action, card.Id));

        foreach (CustomShortcut item in card.CustomShortcuts)
            rows.Add(CreateCustomShortcutRow(prefs, card.Id, item));

        return rows;
    }

    private Border CreateCategoryCard(
        string title,
        string glyph,
        List<FrameworkElement> rows,
        ShortcutCard? customCard)
    {
        var outer = new Border
        {
            Style = GetStyle("ShortcutCardBorderStyle")
        };

        var stack = new StackPanel();

        // Card header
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
        titleStack.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontSize = 13
        });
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
            addBtn.Click += async (_, _) => await ShowAddToCardDialogAsync(customCard.Id);

            Button renameBtn = CreateCardIconButton("\uE70F", "Rename card");
            renameBtn.Click += async (_, _) => await ShowCardTitleDialogAsync(customCard);

            Button deleteBtn = CreateCardIconButton("\uE74D", "Delete card");
            deleteBtn.Click += async (_, _) => await ShowDeleteCardDialogAsync(customCard);

            actions.Children.Add(addBtn);
            actions.Children.Add(renameBtn);
            actions.Children.Add(deleteBtn);
            Grid.SetColumn(actions, 1);
            headerGrid.Children.Add(actions);
        }

        stack.Children.Add(headerGrid);

        foreach (FrameworkElement row in rows)
        {
            stack.Children.Add(new Border { Style = GetStyle("ShortcutDividerStyle") });
            stack.Children.Add(row);
        }

        outer.Child = stack;
        return outer;
    }

    private FrameworkElement CreatePairedBuiltInRow(
        Preferences prefs,
        string groupLabel,
        ShortcutAction first,
        ShortcutAction second)
    {
        var grid = new Grid
        {
            MinHeight = 38,
            Padding = new Thickness(14, 5, 10, 5),
            ColumnSpacing = 8
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Text = groupLabel,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        grid.Children.Add(label);

        var pair = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        pair.Children.Add(CreateBuiltInKeycapButton(prefs, first, customCardId: null));
        pair.Children.Add(CreateBuiltInKeycapButton(prefs, second, customCardId: null));

        Grid.SetColumn(pair, 1);
        grid.Children.Add(pair);
        return grid;
    }

    private FrameworkElement CreateSingleBuiltInRow(
        Preferences prefs,
        string labelText,
        ShortcutAction action,
        string? customCardId)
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
        right.Children.Add(CreateBuiltInKeycapButton(prefs, action, customCardId));
        if (customCardId is not null)
        {
            Button returnBtn = CreateCardIconButton("\uE72B", "Return to default card");
            returnBtn.Click += (_, _) =>
            {
                _store.Update(p => p.ReturnBuiltInToDefaultCard(action));
                SetShortcutStatus($"{LabelFor(action)} returned to its default card.");
                BuildShortcutRows();
            };
            right.Children.Add(returnBtn);
        }

        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private FrameworkElement CreateCustomShortcutRow(Preferences prefs, string cardId, CustomShortcut item)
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
        keyButton.Click += async (_, _) => await ShowRebindCustomDialogAsync(cardId, item.Id);
        right.Children.Add(keyButton);

        Button editBtn = CreateCardIconButton("\uE70F", "Edit or delete command");
        editBtn.Click += async (_, _) => await ShowEditCustomShortcutDialogAsync(cardId, item.Id);
        right.Children.Add(editBtn);

        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private FrameworkElement CreateEmptyCustomCardRow(ShortcutCard card)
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

    private Button CreateBuiltInKeycapButton(Preferences prefs, ShortcutAction action, string? customCardId)
    {
        ShortcutChord? chord = VirtualKeyMapper.ResolveChord(prefs, action);
        ShortcutKey? defaultKey = Defaults.ResolveKey(action);
        ShortcutKey? currentKey = prefs.ResolveKey(action);
        bool isModified = !Nullable.Equals(currentKey, defaultKey);

        string currentText = chord is { } c ? VirtualKeyMapper.FormatChord(c) : "Unbound";
        string defaultText = defaultKey is { } dk && VirtualKeyMapper.TryToChord(dk, out ShortcutChord dc)
            ? VirtualKeyMapper.FormatChord(dc)
            : "Unbound";

        string tooltip = isModified
            ? $"{LabelFor(action)}: {currentText} (Default: {defaultText})\nClick to rebind"
            : $"{LabelFor(action)}: {currentText}\nClick to rebind";

        Button btn = CreateKeycapButton(chord, isModified, tooltip);
        btn.Click += async (_, _) => await ShowRebindBuiltInDialogAsync(action, customCardId);
        return btn;
    }

    private Button CreateKeycapButton(ShortcutChord? chord, bool isModified, string tooltip)
    {
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (isModified)
        {
            content.Children.Add(new Ellipse { Style = GetStyle("ShortcutModifiedDotStyle") });
        }

        content.Children.Add(BuildKeycapsVisual(chord, compact: true));

        var button = new Button
        {
            Content = content,
            Style = GetStyle("ShortcutKeycapButtonStyle")
        };
        ToolTipService.SetToolTip(button, tooltip);
        return button;
    }

    private UIElement BuildKeycapsVisual(ShortcutChord? chord, bool compact)
    {
        if (chord is null)
        {
            return new Border
            {
                Style = GetStyle("ShortcutUnboundBorderStyle"),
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
                Style = GetStyle("ShortcutKeycapBorderStyle"),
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

    private Button CreateCardIconButton(string glyph, string tooltip)
    {
        var btn = new Button
        {
            Style = GetStyle("ShortcutCardIconButtonStyle"),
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

    private async Task ShowRebindBuiltInDialogAsync(ShortcutAction action, string? customCardId)
    {
        Preferences snapshot = _store.Current;
        ShortcutKey? currentKey = snapshot.ResolveKey(action);
        ShortcutKey? defaultKey = Defaults.ResolveKey(action);
        await ShowRebindDialogAsync(
            title: LabelFor(action),
            subtitle: null,
            currentKey: currentKey,
            defaultKey: defaultKey,
            isSameTarget: t => t.IsBuiltIn && t.BuiltInAction == action,
            onBind: (key, swap) =>
            {
                _store.Update(p => p.BindBuiltIn(key, action, swap));
                string msg = swap ? "Swapped shortcut for" : "Updated shortcut for";
                SetShortcutStatus($"{msg} {LabelFor(action)}.");
            },
            onClear: () =>
            {
                _store.Update(p => p.UnbindBuiltIn(action));
                SetShortcutStatus($"{LabelFor(action)} is now unbound.");
            },
            onReset: defaultKey is null
                ? null
                : () =>
                {
                    _store.Update(p => p.BindBuiltIn(defaultKey.Value, action, swap: false));
                    SetShortcutStatus($"{LabelFor(action)} reset to default.");
                },
            extraActionLabel: customCardId is not null ? "Return to default card" : null,
            onExtraAction: customCardId is null
                ? null
                : () =>
                {
                    _store.Update(p => p.ReturnBuiltInToDefaultCard(action));
                    SetShortcutStatus($"{LabelFor(action)} returned to its default card.");
                });
    }

    private async Task ShowRebindCustomDialogAsync(string cardId, string shortcutId)
    {
        Preferences snapshot = _store.Current;
        ShortcutCard? card = snapshot.CustomShortcutCards.FirstOrDefault(c => string.Equals(c.Id, cardId, StringComparison.Ordinal));
        CustomShortcut? item = card?.CustomShortcuts.FirstOrDefault(s => string.Equals(s.Id, shortcutId, StringComparison.Ordinal));
        if (card is null || item is null)
            return;

        ShortcutKey? currentKey = snapshot.ResolveCustomKey(cardId, shortcutId);
        await ShowRebindDialogAsync(
            title: item.Label,
            subtitle: item.Command,
            currentKey: currentKey,
            defaultKey: null,
            isSameTarget: t => !t.IsBuiltIn &&
                               string.Equals(t.CardId, cardId, StringComparison.Ordinal) &&
                               string.Equals(t.CustomShortcutId, shortcutId, StringComparison.Ordinal),
            onBind: (key, swap) =>
            {
                _store.Update(p => p.BindCustom(key, cardId, shortcutId, swap));
                string msg = swap ? "Swapped shortcut for" : "Updated shortcut for";
                SetShortcutStatus($"{msg} {item.Label}.");
            },
            onClear: () =>
            {
                _store.Update(p => p.UnbindCustom(cardId, shortcutId));
                SetShortcutStatus($"{item.Label} is now unbound.");
            },
            onReset: null,
            extraActionLabel: null,
            onExtraAction: null);
    }

    private async Task ShowRebindDialogAsync(
        string title,
        string? subtitle,
        ShortcutKey? currentKey,
        ShortcutKey? defaultKey,
        Func<ShortcutBindingTarget, bool> isSameTarget,
        Action<ShortcutKey, bool> onBind,
        Action onClear,
        Action? onReset,
        string? extraActionLabel,
        Action? onExtraAction)
    {
        if (_isClosed || _shortcutDialogOpen)
            return;

        _shortcutDialogOpen = true;
        try
        {
            ShortcutKey? capturedKey = null;
            ShortcutBindingTarget? conflict = null;
            bool quickActionHandled = false;

            var body = new StackPanel { Spacing = 10, MinWidth = 360 };
            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                body.Children.Add(new TextBlock
                {
                    Text = subtitle,
                    FontSize = 12,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"),
                    Opacity = 0.75,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            var keyPreviewHost = new ContentControl
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            keyPreviewHost.Content = currentKey is { } ck && VirtualKeyMapper.TryToChord(ck, out ShortcutChord cc)
                ? BuildKeycapsVisual(cc, compact: false)
                : new TextBlock
                {
                    Text = "Press a key or Ctrl/Shift/Alt chord...",
                    FontSize = 13,
                    Opacity = 0.75
                };

            var captureBox = new Border
            {
                Style = GetStyle("ShortcutCaptureBoxStyle"),
                Child = keyPreviewHost
            };
            body.Children.Add(captureBox);

            var conflictText = new TextBlock
            {
                Style = GetStyle("ShortcutConflictTextStyle"),
                Visibility = Visibility.Collapsed
            };
            body.Children.Add(conflictText);

            var hintText = new TextBlock
            {
                Text = "Press any key combination (Del to unbind, Esc to cancel).",
                FontSize = 11.5,
                Opacity = 0.65
            };
            body.Children.Add(hintText);

            var quickRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var dialog = new ContentDialog
            {
                Title = title,
                Content = body,
                PrimaryButtonText = "Save",
                IsPrimaryButtonEnabled = false,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.None,
                XamlRoot = Content.XamlRoot
            };

            if (currentKey is not null)
            {
                var clearBtn = new Button { Content = "Clear binding" };
                clearBtn.Click += (_, _) =>
                {
                    quickActionHandled = true;
                    onClear();
                    dialog.Hide();
                };
                quickRow.Children.Add(clearBtn);
            }

            if (onReset is not null && !Nullable.Equals(currentKey, defaultKey))
            {
                var resetBtn = new Button { Content = "Reset to default" };
                resetBtn.Click += (_, _) =>
                {
                    quickActionHandled = true;
                    onReset();
                    dialog.Hide();
                };
                quickRow.Children.Add(resetBtn);
            }

            if (!string.IsNullOrEmpty(extraActionLabel) && onExtraAction is not null)
            {
                var extraBtn = new Button { Content = extraActionLabel };
                extraBtn.Click += (_, _) =>
                {
                    quickActionHandled = true;
                    onExtraAction();
                    dialog.Hide();
                };
                quickRow.Children.Add(extraBtn);
            }

            if (quickRow.Children.Count > 0)
                body.Children.Add(quickRow);

            KeyEventHandler previewHandler = (_, e) =>
            {
                bool ctrl = IsDown(VirtualKey.Control);
                bool shift = IsDown(VirtualKey.Shift);
                bool alt = IsDown(VirtualKey.Menu);

                if (e.Key == VirtualKey.Escape && !ctrl && !shift && !alt)
                {
                    e.Handled = true;
                    dialog.Hide();
                    return;
                }

                if (e.Key == VirtualKey.Delete && !ctrl && !shift && !alt)
                {
                    e.Handled = true;
                    quickActionHandled = true;
                    onClear();
                    dialog.Hide();
                    return;
                }

                if (IsModifierKey(e.Key))
                {
                    var held = new List<string>(3);
                    if (ctrl) held.Add("Ctrl");
                    if (shift) held.Add("Shift");
                    if (alt) held.Add("Alt");
                    keyPreviewHost.Content = new TextBlock
                    {
                        Text = held.Count > 0 ? $"{string.Join(" + ", held)} + ..." : "Press a key or Ctrl/Shift/Alt chord...",
                        FontSize = 13
                    };
                    e.Handled = true;
                    return;
                }

                e.Handled = true;
                ShortcutKey pressed = VirtualKeyMapper.ToShortcutKey(e.Key, ctrl, shift, alt);
                capturedKey = pressed;
                keyPreviewHost.Content = BuildKeycapsVisual(new ShortcutChord(ctrl, shift, alt, e.Key), compact: false);

                ShortcutBindingTarget? owner = _store.Current.FindKeyOwner(pressed);
                if (owner is not null && !isSameTarget(owner))
                {
                    conflict = owner;
                    string ownerName = owner.IsBuiltIn && owner.BuiltInAction is { } a ? LabelFor(a) : owner.Label ?? "another shortcut";
                    bool canSwap = currentKey is not null;
                    conflictText.Text = canSwap
                        ? $"Already used by {ownerName}. Replace to unbind it, or Swap both keys."
                        : $"Already used by {ownerName}. Replace will unbind {ownerName}.";
                    conflictText.Visibility = Visibility.Visible;
                    dialog.PrimaryButtonText = "Replace";
                    dialog.SecondaryButtonText = canSwap ? "Swap" : string.Empty;
                    dialog.IsSecondaryButtonEnabled = canSwap;
                    dialog.IsPrimaryButtonEnabled = true;
                }
                else
                {
                    conflict = null;
                    conflictText.Visibility = Visibility.Collapsed;
                    dialog.PrimaryButtonText = "Save";
                    dialog.SecondaryButtonText = string.Empty;
                    dialog.IsSecondaryButtonEnabled = false;
                    dialog.IsPrimaryButtonEnabled = true;
                }
            };

            dialog.PreviewKeyDown += previewHandler;
            ContentDialogResult result;
            try
            {
                result = await dialog.ShowAsync();
            }
            finally
            {
                dialog.PreviewKeyDown -= previewHandler;
            }

            if (_isClosed || quickActionHandled || capturedKey is not { } chosen)
                return;

            if (result == ContentDialogResult.Primary)
                onBind(chosen, false);
            else if (result == ContentDialogResult.Secondary && conflict is not null && currentKey is not null)
                onBind(chosen, true);
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Shortcut rebind dialog failed", ex);
        }
        finally
        {
            _shortcutDialogOpen = false;
            if (!_isClosed)
                BuildShortcutRows();
        }
    }

    private async void NewShortcutCard_Click(object sender, RoutedEventArgs e) => await ShowCardTitleDialogAsync(existing: null);

    private async Task ShowCardTitleDialogAsync(ShortcutCard? existing)
    {
        if (_isClosed || _shortcutDialogOpen)
            return;

        _shortcutDialogOpen = true;
        try
        {
            var titleBox = new TextBox
            {
                Header = "Card name",
                PlaceholderText = "e.g. Color & Image, Anime Tweaks",
                Text = existing?.Title ?? string.Empty,
                MaxLength = 40,
                MinWidth = 320
            };

            var dialog = new ContentDialog
            {
                Title = existing is null ? "New shortcut card" : "Rename shortcut card",
                Content = titleBox,
                PrimaryButtonText = existing is null ? "Create" : "Save",
                IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(titleBox.Text),
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot
            };

            titleBox.TextChanged += (_, _) =>
                dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(titleBox.Text);

            ContentDialogResult result = await dialog.ShowAsync();
            if (_isClosed || result != ContentDialogResult.Primary)
                return;

            string title = titleBox.Text.Trim();
            if (existing is null)
            {
                string id = Guid.NewGuid().ToString("N")[..8];
                _store.Update(p => p with
                {
                    CustomShortcutCards = (ShortcutCard[])[.. p.CustomShortcutCards, new ShortcutCard(id, title, Array.Empty<ShortcutAction>(), Array.Empty<CustomShortcut>())]
                });
                SetShortcutStatus($"Created card \"{title}\". Click + on the card to add shortcuts.");
            }
            else
            {
                _store.Update(p => p with
                {
                    CustomShortcutCards = p.CustomShortcutCards
                        .Select(c => string.Equals(c.Id, existing.Id, StringComparison.Ordinal) ? c with { Title = title } : c)
                        .ToList()
                });
                SetShortcutStatus($"Renamed card to \"{title}\".");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Shortcut card title dialog failed", ex);
        }
        finally
        {
            _shortcutDialogOpen = false;
            if (!_isClosed)
                BuildShortcutRows();
        }
    }

    private async Task ShowAddToCardDialogAsync(string cardId)
    {
        if (_isClosed || _shortcutDialogOpen)
            return;

        string? pendingBindShortcutId = null;
        _shortcutDialogOpen = true;
        try
        {
            Preferences prefs = _store.Current;
            ShortcutCard? card = prefs.CustomShortcutCards.FirstOrDefault(c => string.Equals(c.Id, cardId, StringComparison.Ordinal));
            if (card is null)
                return;

            var modeRadios = new RadioButtons
            {
                MaxColumns = 2,
                SelectedIndex = 0
            };
            modeRadios.Items.Add(new RadioButton { Content = "Custom mpv command" });
            modeRadios.Items.Add(new RadioButton { Content = "Move built-in action" });

            var labelBox = new TextBox
            {
                Header = "Label",
                PlaceholderText = "e.g. Toggle border",
                MaxLength = 48
            };
            var commandBox = new TextBox
            {
                Header = "mpv command",
                PlaceholderText = "e.g. add contrast 5  or  cycle deband",
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New")
            };
            var showToastCheck = new CheckBox
            {
                Content = "Show toast notification",
                IsChecked = false
            };
            var toastMessageBox = new TextBox
            {
                Header = $"Toast message (optional, max {ToastTextSanitizer.MaxToastLength} chars)",
                PlaceholderText = "Uses label if left blank",
                MaxLength = ToastTextSanitizer.MaxToastLength,
                IsEnabled = false
            };
            showToastCheck.Checked += (_, _) => toastMessageBox.IsEnabled = true;
            showToastCheck.Unchecked += (_, _) => toastMessageBox.IsEnabled = false;

            var bindAfterCheck = new CheckBox
            {
                Content = "Bind a key right after adding",
                IsChecked = true
            };
            var commandErrorText = new TextBlock
            {
                Style = GetStyle("ShortcutConflictTextStyle"),
                Visibility = Visibility.Collapsed
            };
            var customPanel = new StackPanel { Spacing = 8 };
            customPanel.Children.Add(labelBox);
            customPanel.Children.Add(commandBox);
            customPanel.Children.Add(commandErrorText);
            customPanel.Children.Add(new TextBlock
            {
                Text = "Supports quotes and semicolon-chained playback/rendering commands (e.g. add contrast 5; cycle deband).",
                FontSize = 11.5,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap
            });
            customPanel.Children.Add(BuildCommandReferenceExpander());
            customPanel.Children.Add(showToastCheck);
            customPanel.Children.Add(toastMessageBox);
            customPanel.Children.Add(bindAfterCheck);

            var actionCombo = new ComboBox
            {
                Header = "Built-in action to move here",
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            foreach (var (action, actionLabel) in ShortcutCatalog.AllActions)
            {
                if (card.BuiltInActions.Contains(action))
                    continue;

                actionCombo.Items.Add(new ComboBoxItem { Content = actionLabel, Tag = action });
            }
            if (actionCombo.Items.Count > 0)
                actionCombo.SelectedIndex = 0;

            var movePanel = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
            movePanel.Children.Add(actionCombo);
            movePanel.Children.Add(new TextBlock
            {
                Text = "The shortcut keeps its current key and returns to its default card if this card is deleted.",
                FontSize = 11.5,
                Opacity = 0.65,
                TextWrapping = TextWrapping.Wrap
            });

            var body = new StackPanel { Spacing = 12, MinWidth = 380 };
            body.Children.Add(modeRadios);
            body.Children.Add(customPanel);
            body.Children.Add(movePanel);

            var dialog = new ContentDialog
            {
                Title = $"Add to \"{card.Title}\"",
                Content = body,
                PrimaryButtonText = "Add",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                IsPrimaryButtonEnabled = false,
                XamlRoot = Content.XamlRoot
            };

            void UpdatePrimaryState()
            {
                commandErrorText.Visibility = Visibility.Collapsed;
                if (modeRadios.SelectedIndex == 0)
                {
                    dialog.IsPrimaryButtonEnabled =
                        !string.IsNullOrWhiteSpace(labelBox.Text) &&
                        !string.IsNullOrWhiteSpace(commandBox.Text);
                }
                else
                {
                    dialog.IsPrimaryButtonEnabled = actionCombo.SelectedItem is ComboBoxItem;
                }
            }

            dialog.PrimaryButtonClick += (_, args) =>
            {
                if (modeRadios.SelectedIndex != 0)
                    return;

                if (!MpvCommandValidator.Validate(commandBox.Text, out string error))
                {
                    args.Cancel = true;
                    ShowValidation(commandErrorText, error);
                }
            };

            modeRadios.SelectionChanged += (_, _) =>
            {
                bool isCustom = modeRadios.SelectedIndex == 0;
                customPanel.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
                movePanel.Visibility = isCustom ? Visibility.Collapsed : Visibility.Visible;
                UpdatePrimaryState();
            };
            labelBox.TextChanged += (_, _) => UpdatePrimaryState();
            commandBox.TextChanged += (_, _) => UpdatePrimaryState();
            actionCombo.SelectionChanged += (_, _) => UpdatePrimaryState();

            ContentDialogResult result = await dialog.ShowAsync();
            if (_isClosed || result != ContentDialogResult.Primary)
                return;

            if (modeRadios.SelectedIndex == 0)
            {
                string label = labelBox.Text.Trim();
                string command = commandBox.Text.Trim();
                bool showToast = showToastCheck.IsChecked == true;
                string sanitizedToast = ToastTextSanitizer.Sanitize(toastMessageBox.Text);
                string? toastMessage = string.IsNullOrEmpty(sanitizedToast) ? null : sanitizedToast;
                string shortcutId = Guid.NewGuid().ToString("N")[..8];
                var added = new CustomShortcut(shortcutId, label, command, Key: null, showToast, toastMessage);

                _store.Update(p => p with
                {
                    CustomShortcutCards = p.CustomShortcutCards
                        .Select(c => string.Equals(c.Id, cardId, StringComparison.Ordinal)
                            ? c with { CustomShortcuts = (CustomShortcut[])[.. c.CustomShortcuts, added] }
                            : c)
                        .ToList()
                });
                SetShortcutStatus($"Added \"{label}\" to {card.Title}.");

                if (bindAfterCheck.IsChecked == true)
                    pendingBindShortcutId = shortcutId;
            }
            else if (actionCombo.SelectedItem is ComboBoxItem { Tag: ShortcutAction chosenAction })
            {
                _store.Update(p => p.MoveBuiltInToCard(chosenAction, cardId));
                SetShortcutStatus($"Moved {LabelFor(chosenAction)} to {card.Title}.");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Add shortcut dialog failed", ex);
        }
        finally
        {
            _shortcutDialogOpen = false;
            if (!_isClosed)
                BuildShortcutRows();
        }

        if (!_isClosed && pendingBindShortcutId is not null)
            await ShowRebindCustomDialogAsync(cardId, pendingBindShortcutId);
    }

    private async Task ShowEditCustomShortcutDialogAsync(string cardId, string shortcutId)
    {
        if (_isClosed || _shortcutDialogOpen)
            return;

        _shortcutDialogOpen = true;
        try
        {
            ShortcutCard? card = _store.Current.CustomShortcutCards.FirstOrDefault(c => string.Equals(c.Id, cardId, StringComparison.Ordinal));
            CustomShortcut? item = card?.CustomShortcuts.FirstOrDefault(s => string.Equals(s.Id, shortcutId, StringComparison.Ordinal));
            if (card is null || item is null)
                return;

            var labelBox = new TextBox { Header = "Label", Text = item.Label, MaxLength = 48 };
            var commandBox = new TextBox
            {
                Header = "mpv command",
                Text = item.Command,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New")
            };
            var showToastCheck = new CheckBox
            {
                Content = "Show toast notification",
                IsChecked = item.ShowToast
            };
            var toastMessageBox = new TextBox
            {
                Header = $"Toast message (optional, max {ToastTextSanitizer.MaxToastLength} chars)",
                PlaceholderText = "Uses label if left blank",
                Text = item.ToastMessage ?? string.Empty,
                MaxLength = ToastTextSanitizer.MaxToastLength,
                IsEnabled = item.ShowToast
            };
            showToastCheck.Checked += (_, _) => toastMessageBox.IsEnabled = true;
            showToastCheck.Unchecked += (_, _) => toastMessageBox.IsEnabled = false;

            var commandErrorText = new TextBlock
            {
                Style = GetStyle("ShortcutConflictTextStyle"),
                Visibility = Visibility.Collapsed
            };
            var body = new StackPanel { Spacing = 10, MinWidth = 360 };
            body.Children.Add(labelBox);
            body.Children.Add(commandBox);
            body.Children.Add(commandErrorText);
            body.Children.Add(BuildCommandReferenceExpander());
            body.Children.Add(showToastCheck);
            body.Children.Add(toastMessageBox);

            var dialog = new ContentDialog
            {
                Title = "Edit custom shortcut",
                Content = body,
                PrimaryButtonText = "Save",
                SecondaryButtonText = "Delete",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot
            };

            void UpdateSaveState()
            {
                commandErrorText.Visibility = Visibility.Collapsed;
                dialog.IsPrimaryButtonEnabled =
                    !string.IsNullOrWhiteSpace(labelBox.Text) &&
                    !string.IsNullOrWhiteSpace(commandBox.Text);
            }

            dialog.PrimaryButtonClick += (_, args) =>
            {
                if (!MpvCommandValidator.Validate(commandBox.Text, out string error))
                {
                    args.Cancel = true;
                    ShowValidation(commandErrorText, error);
                }
            };

            labelBox.TextChanged += (_, _) => UpdateSaveState();
            commandBox.TextChanged += (_, _) => UpdateSaveState();
            UpdateSaveState();

            ContentDialogResult result = await dialog.ShowAsync();
            if (_isClosed)
                return;

            if (result == ContentDialogResult.Primary)
            {
                string nextLabel = labelBox.Text.Trim();
                string nextCommand = commandBox.Text.Trim();
                bool showToast = showToastCheck.IsChecked == true;
                string sanitizedToast = ToastTextSanitizer.Sanitize(toastMessageBox.Text);
                string? toastMessage = string.IsNullOrEmpty(sanitizedToast) ? null : sanitizedToast;
                _store.Update(p => p with
                {
                    CustomShortcutCards = p.CustomShortcutCards
                        .Select(c => string.Equals(c.Id, cardId, StringComparison.Ordinal)
                            ? c with
                            {
                                CustomShortcuts = c.CustomShortcuts
                                    .Select(s => string.Equals(s.Id, shortcutId, StringComparison.Ordinal)
                                        ? s with { Label = nextLabel, Command = nextCommand, ShowToast = showToast, ToastMessage = toastMessage }
                                        : s)
                                    .ToList()
                            }
                            : c)
                        .ToList()
                });
                SetShortcutStatus($"Updated \"{nextLabel}\".");
            }
            else if (result == ContentDialogResult.Secondary)
            {
                _store.Update(p => p with
                {
                    CustomShortcutCards = p.CustomShortcutCards
                        .Select(c => string.Equals(c.Id, cardId, StringComparison.Ordinal)
                            ? c with
                            {
                                CustomShortcuts = c.CustomShortcuts
                                    .Where(s => !string.Equals(s.Id, shortcutId, StringComparison.Ordinal))
                                    .ToList()
                            }
                            : c)
                        .ToList()
                });
                SetShortcutStatus($"Deleted \"{item.Label}\".");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Edit custom shortcut dialog failed", ex);
        }
        finally
        {
            _shortcutDialogOpen = false;
            if (!_isClosed)
                BuildShortcutRows();
        }
    }

    private async Task ShowDeleteCardDialogAsync(ShortcutCard card)
    {
        if (_isClosed || _shortcutDialogOpen)
            return;

        _shortcutDialogOpen = true;
        try
        {
            string message;
            if (card.CustomShortcuts.Count > 0 && card.BuiltInActions.Count > 0)
                message = $"This will delete {card.CustomShortcuts.Count} custom shortcut(s) and return {card.BuiltInActions.Count} built-in action(s) to their default cards.";
            else if (card.CustomShortcuts.Count > 0)
                message = $"This will delete {card.CustomShortcuts.Count} custom shortcut(s) in \"{card.Title}\".";
            else if (card.BuiltInActions.Count > 0)
                message = $"{card.BuiltInActions.Count} built-in action(s) will return to their default cards.";
            else
                message = $"Remove empty card \"{card.Title}\"?";

            var dialog = new ContentDialog
            {
                Title = $"Delete \"{card.Title}\"?",
                Content = message,
                PrimaryButtonText = "Delete",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot
            };

            ContentDialogResult result = await dialog.ShowAsync();
            if (_isClosed || result != ContentDialogResult.Primary)
                return;

            _store.Update(p => p with
            {
                CustomShortcutCards = p.CustomShortcutCards
                    .Where(c => !string.Equals(c.Id, card.Id, StringComparison.Ordinal))
                    .ToList()
            });
            SetShortcutStatus($"Deleted card \"{card.Title}\".");
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Delete card dialog failed", ex);
        }
        finally
        {
            _shortcutDialogOpen = false;
            if (!_isClosed)
                BuildShortcutRows();
        }
    }

    private async void CommandRef_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _shortcutDialogOpen)
            return;

        _shortcutDialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = "Allowed mpv commands",
                Content = new ScrollViewer
                {
                    MaxHeight = 460,
                    Content = BuildCommandReferenceContent()
                },
                CloseButtonText = "Close",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Command reference dialog failed", ex);
        }
        finally
        {
            _shortcutDialogOpen = false;
        }
    }

    private static Expander BuildCommandReferenceExpander() => new()
    {
        Header = "Allowed & blocked commands",
        HorizontalAlignment = HorizontalAlignment.Stretch,
        Content = new ScrollViewer
        {
            MaxHeight = 200,
            Content = BuildCommandReferenceContent()
        }
    };

    private static StackPanel BuildCommandReferenceContent()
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

    private static void ShowValidation(TextBlock errorText, string message)
    {
        errorText.Text = message;
        errorText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ResetShortcuts_Click(object sender, RoutedEventArgs e)
    {
        int beforeBoundCustom = _store.Current.CustomShortcutCards
            .Sum(c => c.CustomShortcuts.Count(s => !string.IsNullOrEmpty(s.Key)));

        Preferences updated = _store.Update(p => p with { Shortcuts = Preferences.DefaultShortcuts() });

        int afterBoundCustom = updated.CustomShortcutCards
            .Sum(c => c.CustomShortcuts.Count(s => !string.IsNullOrEmpty(s.Key)));
        int clearedCount = Math.Max(0, beforeBoundCustom - afterBoundCustom);

        SetShortcutStatus(clearedCount > 0
            ? $"Built-in shortcuts reset to defaults ({clearedCount} conflicting custom key(s) cleared)."
            : "Built-in shortcuts reset to defaults (custom cards kept).");
        BuildShortcutRows();
    }

    private void SetShortcutStatus(string message)
    {
        ShortcutStatusText.Text = message;
        ShortcutStatusText.Visibility = string.IsNullOrWhiteSpace(message)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private Style? GetStyle(string key) =>
        Content is FrameworkElement root &&
        root.Resources.TryGetValue(key, out object value) &&
        value is Style style
            ? style
            : null;

    private static int CountRunningInstances() => ReloadGate.CountRunningInstances();
}
