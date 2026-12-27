namespace Cero.Core.Preferences;

/// <summary>Platform-agnostic shortcut key or modifier chord (e.g., "Space", "Ctrl+Z", "Shift+Left", "Alt+F").</summary>
public readonly record struct ShortcutKey
{
    public static readonly ShortcutKey Space = new("Space");
    public static readonly ShortcutKey Left = new("Left");
    public static readonly ShortcutKey Right = new("Right");
    public static readonly ShortcutKey Up = new("Up");
    public static readonly ShortcutKey Down = new("Down");
    public static readonly ShortcutKey OpenBracket = new("219");  // VK_OEM_4 '['
    public static readonly ShortcutKey CloseBracket = new("221"); // VK_OEM_6 ']'

    public string Name { get; }

    public ShortcutKey(string name)
    {
        if (!TryNormalize(name, out string normalized))
            throw new ArgumentException($"Invalid shortcut key or chord: '{name}'.", nameof(name));

        Name = normalized;
    }

    public static ShortcutKey Create(string keyName, bool ctrl = false, bool shift = false, bool alt = false)
    {
        if (!IsValidKeyToken(keyName))
            throw new ArgumentException($"Invalid shortcut key token: '{keyName}'.", nameof(keyName));

        return new ShortcutKey(Format(keyName.Trim(), ctrl, shift, alt));
    }

    public static bool TryParse(string? rawName, out ShortcutKey key)
    {
        if (TryNormalize(rawName, out string normalized))
        {
            key = new ShortcutKey(normalized);
            return true;
        }

        key = default;
        return false;
    }

    public (bool Ctrl, bool Shift, bool Alt, string KeyName) Decompose()
    {
        if (string.IsNullOrEmpty(Name))
            return (false, false, false, string.Empty);

        bool ctrl = false;
        bool shift = false;
        bool alt = false;

        string[] parts = Name.Split('+');
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i])
            {
                case "Ctrl": ctrl = true; break;
                case "Shift": shift = true; break;
                case "Alt": alt = true; break;
            }
        }

        return (ctrl, shift, alt, parts[^1]);
    }

    public override string ToString() => Name ?? string.Empty;

    private static string Format(string keyToken, bool ctrl, bool shift, bool alt)
    {
        if (!ctrl && !shift && !alt)
            return keyToken;

        var parts = new List<string>(4);
        if (ctrl) parts.Add("Ctrl");
        if (shift) parts.Add("Shift");
        if (alt) parts.Add("Alt");
        parts.Add(keyToken);
        return string.Join('+', parts);
    }

    private static bool TryNormalize(string? rawName, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawName))
            return false;

        string trimmed = rawName.Trim();
        if (trimmed.Length > 48)
            return false;

        string[] parts = trimmed.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Any(string.IsNullOrEmpty))
            return false;

        bool ctrl = false;
        bool shift = false;
        bool alt = false;

        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    ctrl = true;
                    break;
                case "SHIFT":
                    shift = true;
                    break;
                case "ALT":
                case "MENU":
                    alt = true;
                    break;
                default:
                    return false;
            }
        }

        string keyToken = parts[^1];
        if (!IsValidKeyToken(keyToken))
            return false;

        normalized = Format(keyToken, ctrl, shift, alt);
        return true;
    }

    private static bool IsValidKeyToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return false;

        string trimmed = token.Trim();
        if (trimmed.Length > 32)
            return false;

        foreach (char c in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_')
                return false;
        }

        return true;
    }
}
