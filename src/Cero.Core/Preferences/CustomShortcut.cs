namespace Cero.Core.Preferences;

/// <summary>User-defined shortcut bound to a raw mpv command string (e.g., "cycle border" or "add contrast 5").</summary>
public sealed record CustomShortcut(
    string Id,
    string Label,
    string Command,
    string? Key = null,
    bool ShowToast = false,
    string? ToastMessage = null);

/// <summary>User-created shortcut card containing moved built-in actions and/or custom mpv commands.</summary>
public sealed record ShortcutCard(
    string Id,
    string Title,
    IReadOnlyList<ShortcutAction> BuiltInActions,
    IReadOnlyList<CustomShortcut> CustomShortcuts)
{
    public bool IsEmpty => BuiltInActions.Count == 0 && CustomShortcuts.Count == 0;
}

/// <summary>Identifies the owner of a bound shortcut key across built-in and custom shortcuts.</summary>
public sealed record ShortcutBindingTarget(
    bool IsBuiltIn,
    ShortcutAction? BuiltInAction = null,
    string? CardId = null,
    string? CustomShortcutId = null,
    string? Label = null)
{
    public static ShortcutBindingTarget ForBuiltIn(ShortcutAction action) =>
        new(IsBuiltIn: true, BuiltInAction: action);

    public static ShortcutBindingTarget ForCustom(string cardId, string shortcutId, string label) =>
        new(IsBuiltIn: false, CardId: cardId, CustomShortcutId: shortcutId, Label: label);
}

