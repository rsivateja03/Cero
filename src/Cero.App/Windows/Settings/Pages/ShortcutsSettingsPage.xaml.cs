using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cero.App.Windows.Settings.Shortcuts;
using Cero.Core.Preferences;

namespace Cero.App.Windows.Settings.Pages;

public sealed partial class ShortcutsSettingsPage : UserControl, ISettingsPage
{
    private SettingsPageContext? _ctx;
    private ShortcutDialogs? _dialogs;
    private ShortcutBoardCallbacks? _callbacks;

    public bool IsDialogOpen => _dialogs?.IsDialogOpen == true;

    public ShortcutsSettingsPage()
    {
        InitializeComponent();
    }

    internal void Initialize(SettingsPageContext ctx)
    {
        _ctx = ctx;
        _dialogs = new ShortcutDialogs(ctx, SetShortcutStatus, BuildBoard);
        _callbacks = new ShortcutBoardCallbacks(
            RebindBuiltIn: (action, customCardId) => _ = _dialogs.ShowRebindBuiltInAsync(action, customCardId),
            RebindCustom: (cardId, shortcutId) => _ = _dialogs.ShowRebindCustomAsync(cardId, shortcutId),
            ReturnBuiltIn: action =>
            {
                ctx.Store.Update(p => p.ReturnBuiltInToDefaultCard(action));
                SetShortcutStatus($"{SettingsPageHelpers.LabelFor(action)} returned to its default card.");
                BuildBoard();
            },
            AddToCard: cardId => _ = _dialogs.ShowAddToCardAsync(cardId),
            RenameCard: card => _ = _dialogs.ShowCardTitleAsync(card),
            DeleteCard: card => _ = _dialogs.ShowDeleteCardAsync(card),
            EditCustom: (cardId, shortcutId) => _ = _dialogs.ShowEditCustomAsync(cardId, shortcutId));
    }

    public void Refresh(Preferences p) { }
    public void UpdateResetButtons(Preferences p) { }
    public void UpdateConditionalCards(Preferences p, bool animate) { }
    public void UpdateSliderLabels() { }

    public void BuildBoard()
    {
        if (_ctx is null || _callbacks is null)
            return;

        ShortcutBoardBuilder.Populate(ShortcutsLeftColumn, ShortcutsRightColumn, _ctx.Store.Current, _callbacks);
    }

    private async void CommandRef_Click(object sender, RoutedEventArgs e)
    {
        if (_dialogs is not null)
            await _dialogs.ShowCommandReferenceAsync();
    }

    private async void NewShortcutCard_Click(object sender, RoutedEventArgs e)
    {
        if (_dialogs is not null)
            await _dialogs.ShowCardTitleAsync(existing: null);
    }

    private void ResetShortcuts_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not { } ctx)
            return;

        int beforeBoundCustom = ctx.Store.Current.CustomShortcutCards
            .Sum(c => c.CustomShortcuts.Count(s => !string.IsNullOrEmpty(s.Key)));

        Preferences updated = ctx.Store.Update(p => p with { Shortcuts = Preferences.DefaultShortcuts() });

        int afterBoundCustom = updated.CustomShortcutCards
            .Sum(c => c.CustomShortcuts.Count(s => !string.IsNullOrEmpty(s.Key)));
        int clearedCount = Math.Max(0, beforeBoundCustom - afterBoundCustom);

        SetShortcutStatus(clearedCount > 0
            ? $"Built-in shortcuts reset to defaults ({clearedCount} conflicting custom key(s) cleared)."
            : "Built-in shortcuts reset to defaults (custom cards kept).");
        BuildBoard();
    }

    private void SetShortcutStatus(string message)
    {
        ShortcutStatusText.Text = message;
        ShortcutStatusText.Visibility = string.IsNullOrWhiteSpace(message)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }
}

