using System.Collections.Frozen;
using System.Globalization;

namespace Cero.Core.Playback;

public readonly record struct IsoLanguageValidationResult(
    bool IsValid,
    string NormalizedValue,
    IReadOnlyList<string> InvalidTokens);

/// <summary>Validates comma-separated ISO 639-1 (2-letter) and ISO 639-2/B/T (3-letter) language codes.</summary>
public static class IsoLanguageValidator
{
    private static readonly FrozenSet<string> ValidCodes = BuildValidCodes();

    public static IsoLanguageValidationResult ValidateList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new IsoLanguageValidationResult(true, string.Empty, []);

        string[] parts = raw.Split(',', StringSplitOptions.TrimEntries);
        var normalized = new List<string>(parts.Length);
        var invalid = new List<string>();

        foreach (string part in parts)
        {
            if (string.IsNullOrEmpty(part))
                continue;

            string lower = part.ToLowerInvariant();
            if (IsValidCode(lower))
                normalized.Add(lower);
            else
                invalid.Add(part);
        }

        return new IsoLanguageValidationResult(
            invalid.Count == 0,
            string.Join(",", normalized),
            invalid);
    }

    public static bool IsValidCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return false;

        string lower = code.Trim().ToLowerInvariant();
        if (lower.Length is not (2 or 3))
            return false;

        foreach (char c in lower)
        {
            if (c is < 'a' or > 'z')
                return false;
        }

        return ValidCodes.Contains(lower);
    }

    private static FrozenSet<string> BuildValidCodes()
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);

        foreach (CultureInfo culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
        {
            string two = culture.TwoLetterISOLanguageName;
            if (!string.IsNullOrEmpty(two) && two.Length == 2 && !string.Equals(two, "iv", StringComparison.OrdinalIgnoreCase))
                codes.Add(two.ToLowerInvariant());

            string three = culture.ThreeLetterISOLanguageName;
            if (!string.IsNullOrEmpty(three) && three.Length == 3 && !string.Equals(three, "ivl", StringComparison.OrdinalIgnoreCase))
                codes.Add(three.ToLowerInvariant());
        }

        // ISO 639-2/B bibliographic aliases (widely used in MKV/MP4 headers) and special mpv codes.
        string[] extraAliases =
        [
            "alb", "arm", "baq", "bur", "chi", "cze", "dut", "fre", "geo", "ger",
            "gre", "ice", "mac", "mao", "may", "per", "rum", "slo", "tib", "wel",
            "eng", "jpn", "kor", "hin", "tel", "tam", "mal", "kan", "ben", "mar",
            "guj", "pan", "urd", "und", "mul", "zxx"
        ];
        foreach (string code in extraAliases)
            codes.Add(code);

        return codes.ToFrozenSet(StringComparer.Ordinal);
    }
}

