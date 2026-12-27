using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cero.Core.Preferences;

/// <summary>Sanitizes user-defined toast text into a single safe plain-text line capped at <see cref="MaxToastLength"/> chars.</summary>
public static partial class ToastTextSanitizer
{
    public const int MaxToastLength = 64;

    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.CultureInvariant)]
    private static partial Regex AnsiEscapeRegex();

    public static string Sanitize(string? raw, int maxLength = MaxToastLength)
    {
        if (string.IsNullOrWhiteSpace(raw) || maxLength <= 0)
            return string.Empty;

        string stripped = AnsiEscapeRegex().Replace(raw, string.Empty);
        var sb = new StringBuilder(Math.Min(stripped.Length, maxLength));
        bool pendingSpace = false;

        foreach (char c in stripped)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);

            // Drop control chars, bidi overrides, and zero-width format chars.
            if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                if (c is '\r' or '\n' or '\t')
                    pendingSpace = sb.Length > 0;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (sb.Length > 0)
                    pendingSpace = true;
                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(c);
        }

        string result = sb.ToString().Trim();
        if (result.Length <= maxLength)
            return result;

        if (maxLength == 1)
            return "…";

        return string.Concat(result.AsSpan(0, maxLength - 1).TrimEnd(), "…");
    }
}

