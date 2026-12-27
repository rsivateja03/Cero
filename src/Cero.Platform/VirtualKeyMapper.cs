using Cero.Core.Preferences;
using Windows.System;

namespace Cero.Platform;

public readonly record struct ShortcutChord(bool Ctrl, bool Shift, bool Alt, VirtualKey Key);

/// <summary>Maps WinRT <see cref="VirtualKey"/> chords to and from platform-agnostic <see cref="ShortcutKey"/> values.</summary>
public static class VirtualKeyMapper
{
    public static ShortcutKey ToShortcutKey(VirtualKey key, bool ctrl = false, bool shift = false, bool alt = false) =>
        ShortcutKey.Create(key.ToString(), ctrl, shift, alt);

    public static bool TryToChord(ShortcutKey key, out ShortcutChord chord)
    {
        var (ctrl, shift, alt, keyName) = key.Decompose();
        if (Enum.TryParse(keyName, ignoreCase: true, out VirtualKey virtualKey))
        {
            chord = new ShortcutChord(ctrl, shift, alt, virtualKey);
            return true;
        }

        chord = default;
        return false;
    }

    public static ShortcutChord? ResolveChord(Preferences preferences, ShortcutAction action)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        ShortcutKey? shortcutKey = preferences.ResolveKey(action);
        return shortcutKey is { } key && TryToChord(key, out ShortcutChord chord)
            ? chord
            : null;
    }

    public static IReadOnlyDictionary<ShortcutChord, ShortcutAction> ResolveAllChords(Preferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        var result = new Dictionary<ShortcutChord, ShortcutAction>();
        foreach (var (key, action) in preferences.ResolvedShortcuts())
        {
            if (TryToChord(key, out ShortcutChord chord))
                result[chord] = action;
        }

        return result;
    }

    public static IReadOnlyDictionary<ShortcutChord, CustomShortcut> ResolveAllCustomChords(Preferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        var result = new Dictionary<ShortcutChord, CustomShortcut>();
        foreach (var (key, item) in preferences.ResolvedCustomShortcuts())
        {
            if (TryToChord(key, out ShortcutChord chord))
                result[chord] = item;
        }

        return result;
    }

    public static IReadOnlyList<string> FormatChordParts(ShortcutChord chord)
    {
        if (chord.Shift && !chord.Ctrl && !chord.Alt && (int)chord.Key == 191)
            return ["?"];

        var parts = new List<string>(4);
        if (chord.Ctrl) parts.Add("Ctrl");
        if (chord.Shift) parts.Add("Shift");
        if (chord.Alt) parts.Add("Alt");
        parts.Add(FormatKeyCap(chord.Key));
        return parts;
    }

    public static string FormatChord(ShortcutChord chord) => string.Join('+', FormatChordParts(chord));

    private static string FormatKeyCap(VirtualKey key) => (int)key switch
    {
        219 => "[",
        221 => "]",
        186 => ";",
        187 => "=",
        188 => ",",
        189 => "−",
        190 => ".",
        191 => "/",
        192 => "`",
        220 => "\\",
        222 => "'",
        _ => key switch
        {
            VirtualKey.Left => "←",
            VirtualKey.Right => "→",
            VirtualKey.Up => "↑",
            VirtualKey.Down => "↓",
            VirtualKey.Enter => "Enter",
            VirtualKey.Escape => "Esc",
            VirtualKey.PageUp => "PgUp",
            VirtualKey.PageDown => "PgDn",
            VirtualKey.Back => "Backspace",
            VirtualKey.Delete => "Del",
            VirtualKey.Insert => "Ins",
            VirtualKey.Number0 => "0",
            VirtualKey.Number1 => "1",
            VirtualKey.Number2 => "2",
            VirtualKey.Number3 => "3",
            VirtualKey.Number4 => "4",
            VirtualKey.Number5 => "5",
            VirtualKey.Number6 => "6",
            VirtualKey.Number7 => "7",
            VirtualKey.Number8 => "8",
            VirtualKey.Number9 => "9",
            _ => key.ToString()
        }
    };
}
