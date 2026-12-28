using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Cero.Core.Diagnostics;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Cero.Platform;
using Windows.System;

namespace Cero.App.Windows.Settings.Shortcuts;

/// <summary>Modal dialogs for rebinding shortcuts and managing custom shortcut cards/commands.</summary>
internal sealed class ShortcutDialogs
{
    private readonly SettingsPageContext _ctx;
    private readonly Action<string> _setStatus;
    private readonly Action _rebuildBoard;

    public bool IsDialogOpen { get; private set; }

    public ShortcutDialogs(SettingsPageContext ctx, Action<string> setStatus, Action rebuildBoard)
    {
        _ctx = ctx;
        _setStatus = setStatus;
        _rebuildBoard = rebuildBoard;
    }

    public async Task ShowRebindBuiltInAsync(ShortcutAction action, string? customCardId)
    {
        Preferences snapshot = _ctx.Store.Current;
        ShortcutKey? currentKey = snapshot.ResolveKey(action);
        ShortcutKey? defaultKey = SettingsPageHelpers.Defaults.ResolveKey(action);
        string label = SettingsPageHelpers.LabelFor(action);
        await ShowRebindAsync(
            title: label,
            subtitle: null,
            currentKey: currentKey,
            defaultKey: defaultKey,
            isSameTarget: t => t.IsBuiltIn && t.BuiltInAction == action,
            onBind: (key, swap) =>
            {
                _ctx.Store.Update(p => p.BindBuiltIn(key, action, swap));
                string msg = swap ? "Swapped shortcut for" : "Updated shortcut for";
                _setStatus($"{msg} {label}.");
            },
            onClear: () =>
            {
                _ctx.Store.Update(p => p.UnbindBuiltIn(action));
                _setStatus($"{label} is now unbound.");
            },
            onReset: defaultKey is null
                ? null
                : () =>
                {
                    _ctx.Store.Update(p => p.BindBuiltIn(defaultKey.Value, action, swap: false));
                    _setStatus($"{label} reset to default.");
                },
            extraActionLabel: customCardId is not null ? "Return to default card" : null,
            onExtraAction: customCardId is null
                ? null
                : () =>
                {
                    _ctx.Store.Update(p => p.ReturnBuiltInToDefaultCard(action));
                    _setStatus($"{label} returned to its default card.");
                });
    }

    public async Task ShowRebindCustomAsync(string cardId, string shortcutId)
    {
        Preferences snapshot = _ctx.Store.Current;
        ShortcutCard? card = snapshot.CustomShortcutCards.FirstOrDefault(c => string.Equals(c.Id, cardId, StringComparison.Ordinal));
        CustomShortcut? item = card?.CustomShortcuts.FirstOrDefault(s => string.Equals(s.Id, shortcutId, StringComparison.Ordinal));
        if (card is null || item is null)
            return;

        ShortcutKey? currentKey = snapshot.ResolveCustomKey(cardId, shortcutId);
        await ShowRebindAsync(
            title: item.Label,
            subtitle: item.Command,
            currentKey: currentKey,
            defaultKey: null,
            isSameTarget: t => !t.IsBuiltIn &&
                               string.Equals(t.CardId, cardId, StringComparison.Ordinal) &&
                               string.Equals(t.CustomShortcutId, shortcutId, StringComparison.Ordinal),
            onBind: (key, swap) =>
            {
                _ctx.Store.Update(p => p.BindCustom(key, cardId, shortcutId, swap));
                string msg = swap ? "Swapped shortcut for" : "Updated shortcut for";
                _setStatus($"{msg} {item.Label}.");
            },
            onClear: () =>
            {
                _ctx.Store.Update(p => p.UnbindCustom(cardId, shortcutId));
                _setStatus($"{item.Label} is now unbound.");
            },
            onReset: null,
            extraActionLabel: null,
            onExtraAction: null);
    }

    public async Task ShowCardTitleAsync(ShortcutCard? existing)
    {
        if (_ctx.IsClosed() || IsDialogOpen)
            return;

        IsDialogOpen = true;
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
                XamlRoot = _ctx.GetXamlRoot()
            };

            titleBox.TextChanged += (_, _) =>
                dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(titleBox.Text);

            ContentDialogResult result = await dialog.ShowAsync();
            if (_ctx.IsClosed() || result != ContentDialogResult.Primary)
                return;

            string title = titleBox.Text.Trim();
            if (existing is null)
            {
                string id = Guid.NewGuid().ToString("N")[..8];
                _ctx.Store.Update(p => p with
                {
                    CustomShortcutCards = (ShortcutCard[])[.. p.CustomShortcutCards, new ShortcutCard(id, title, Array.Empty<ShortcutAction>(), Array.Empty<CustomShortcut>())]
                });
                _setStatus($"Created card \"{title}\". Click + on the card to add shortcuts.");
            }
            else
            {
                _ctx.Store.Update(p => p with
                {
                    CustomShortcutCards = p.CustomShortcutCards
                        .Select(c => string.Equals(c.Id, existing.Id, StringComparison.Ordinal) ? c with { Title = title } : c)
                        .ToList()
                });
                _setStatus($"Renamed card to \"{title}\".");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Shortcut card title dialog failed", ex);
        }
        finally
        {
            IsDialogOpen = false;
            if (!_ctx.IsClosed())
                _rebuildBoard();
        }
    }

    public async Task ShowAddToCardAsync(string cardId)
    {
        if (_ctx.IsClosed() || IsDialogOpen)
            return;

        string? pendingBindShortcutId = null;
        IsDialogOpen = true;
        try
        {
            Preferences prefs = _ctx.Store.Current;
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
                Style = SettingsPageHelpers.GetStyle("ShortcutConflictTextStyle"),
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
            customPanel.Children.Add(CommandReferenceDialog.BuildExpander());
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
                XamlRoot = _ctx.GetXamlRoot()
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
            if (_ctx.IsClosed() || result != ContentDialogResult.Primary)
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

                _ctx.Store.Update(p => p with
                {
                    CustomShortcutCards = p.CustomShortcutCards
                        .Select(c => string.Equals(c.Id, cardId, StringComparison.Ordinal)
                            ? c with { CustomShortcuts = (CustomShortcut[])[.. c.CustomShortcuts, added] }
                            : c)
                        .ToList()
                });
                _setStatus($"Added \"{label}\" to {card.Title}.");

                if (bindAfterCheck.IsChecked == true)
                    pendingBindShortcutId = shortcutId;
            }
            else if (actionCombo.SelectedItem is ComboBoxItem { Tag: ShortcutAction chosenAction })
            {
                _ctx.Store.Update(p => p.MoveBuiltInToCard(chosenAction, cardId));
                _setStatus($"Moved {SettingsPageHelpers.LabelFor(chosenAction)} to {card.Title}.");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Add shortcut dialog failed", ex);
        }
        finally
        {
            IsDialogOpen = false;
            if (!_ctx.IsClosed())
                _rebuildBoard();
        }

        if (!_ctx.IsClosed() && pendingBindShortcutId is not null)
            await ShowRebindCustomAsync(cardId, pendingBindShortcutId);
    }

    public async Task ShowEditCustomAsync(string cardId, string shortcutId)
    {
        if (_ctx.IsClosed() || IsDialogOpen)
            return;

        IsDialogOpen = true;
        try
        {
            ShortcutCard? card = _ctx.Store.Current.CustomShortcutCards.FirstOrDefault(c => string.Equals(c.Id, cardId, StringComparison.Ordinal));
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
                Style = SettingsPageHelpers.GetStyle("ShortcutConflictTextStyle"),
                Visibility = Visibility.Collapsed
            };
            var body = new StackPanel { Spacing = 10, MinWidth = 360 };
            body.Children.Add(labelBox);
            body.Children.Add(commandBox);
            body.Children.Add(commandErrorText);
            body.Children.Add(CommandReferenceDialog.BuildExpander());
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
                XamlRoot = _ctx.GetXamlRoot()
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
            if (_ctx.IsClosed())
                return;

            if (result == ContentDialogResult.Primary)
            {
                string nextLabel = labelBox.Text.Trim();
                string nextCommand = commandBox.Text.Trim();
                bool showToast = showToastCheck.IsChecked == true;
                string sanitizedToast = ToastTextSanitizer.Sanitize(toastMessageBox.Text);
                string? toastMessage = string.IsNullOrEmpty(sanitizedToast) ? null : sanitizedToast;
                _ctx.Store.Update(p => p with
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
                _setStatus($"Updated \"{nextLabel}\".");
            }
            else if (result == ContentDialogResult.Secondary)
            {
                _ctx.Store.Update(p => p with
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
                _setStatus($"Deleted \"{item.Label}\".");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Edit custom shortcut dialog failed", ex);
        }
        finally
        {
            IsDialogOpen = false;
            if (!_ctx.IsClosed())
                _rebuildBoard();
        }
    }

    public async Task ShowDeleteCardAsync(ShortcutCard card)
    {
        if (_ctx.IsClosed() || IsDialogOpen)
            return;

        IsDialogOpen = true;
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
                XamlRoot = _ctx.GetXamlRoot()
            };

            ContentDialogResult result = await dialog.ShowAsync();
            if (_ctx.IsClosed() || result != ContentDialogResult.Primary)
                return;

            _ctx.Store.Update(p => p with
            {
                CustomShortcutCards = p.CustomShortcutCards
                    .Where(c => !string.Equals(c.Id, card.Id, StringComparison.Ordinal))
                    .ToList()
            });
            _setStatus($"Deleted card \"{card.Title}\".");
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Delete card dialog failed", ex);
        }
        finally
        {
            IsDialogOpen = false;
            if (!_ctx.IsClosed())
                _rebuildBoard();
        }
    }

    public async Task ShowCommandReferenceAsync()
    {
        if (_ctx.IsClosed() || IsDialogOpen)
            return;

        IsDialogOpen = true;
        try
        {
            await CommandReferenceDialog.ShowAsync(_ctx.GetXamlRoot());
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Command reference dialog failed", ex);
        }
        finally
        {
            IsDialogOpen = false;
        }
    }

    private async Task ShowRebindAsync(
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
        if (_ctx.IsClosed() || IsDialogOpen)
            return;

        IsDialogOpen = true;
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
                ? ShortcutBoardBuilder.BuildKeycapsVisual(cc, compact: false)
                : new TextBlock
                {
                    Text = "Press a key or Ctrl/Shift/Alt chord...",
                    FontSize = 13,
                    Opacity = 0.75
                };

            var captureBox = new Border
            {
                Style = SettingsPageHelpers.GetStyle("ShortcutCaptureBoxStyle"),
                Child = keyPreviewHost
            };
            body.Children.Add(captureBox);

            var conflictText = new TextBlock
            {
                Style = SettingsPageHelpers.GetStyle("ShortcutConflictTextStyle"),
                Visibility = Visibility.Collapsed
            };
            body.Children.Add(conflictText);

            body.Children.Add(new TextBlock
            {
                Text = "Press any key combination (Del to unbind, Esc to cancel).",
                FontSize = 11.5,
                Opacity = 0.65
            });

            var quickRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var dialog = new ContentDialog
            {
                Title = title,
                Content = body,
                PrimaryButtonText = "Save",
                IsPrimaryButtonEnabled = false,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.None,
                XamlRoot = _ctx.GetXamlRoot()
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
                bool ctrl = SettingsPageHelpers.IsDown(VirtualKey.Control);
                bool shift = SettingsPageHelpers.IsDown(VirtualKey.Shift);
                bool alt = SettingsPageHelpers.IsDown(VirtualKey.Menu);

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

                if (SettingsPageHelpers.IsModifierKey(e.Key))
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
                keyPreviewHost.Content = ShortcutBoardBuilder.BuildKeycapsVisual(new ShortcutChord(ctrl, shift, alt, e.Key), compact: false);

                ShortcutBindingTarget? owner = _ctx.Store.Current.FindKeyOwner(pressed);
                if (owner is not null && !isSameTarget(owner))
                {
                    conflict = owner;
                    string ownerName = owner.IsBuiltIn && owner.BuiltInAction is { } a
                        ? SettingsPageHelpers.LabelFor(a)
                        : owner.Label ?? "another shortcut";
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

            if (_ctx.IsClosed() || quickActionHandled || capturedKey is not { } chosen)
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
            IsDialogOpen = false;
            if (!_ctx.IsClosed())
                _rebuildBoard();
        }
    }

    private static void ShowValidation(TextBlock errorText, string message)
    {
        errorText.Text = message;
        errorText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }
}

