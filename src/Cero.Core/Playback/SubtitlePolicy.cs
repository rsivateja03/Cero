namespace Cero.Core.Playback;

/// <summary>Evaluates whether subtitles should auto-enable based on default toggle and audio-language exceptions.</summary>
public static class SubtitlePolicy
{
    private static readonly Dictionary<string, string> IsoAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "eng", ["eng"] = "eng",
        ["ja"] = "jpn", ["jpn"] = "jpn",
        ["ko"] = "kor", ["kor"] = "kor",
        ["zh"] = "zho", ["zho"] = "zho", ["chi"] = "zho",
        ["fr"] = "fra", ["fra"] = "fra", ["fre"] = "fra",
        ["de"] = "deu", ["deu"] = "deu", ["ger"] = "deu",
        ["es"] = "spa", ["spa"] = "spa",
        ["it"] = "ita", ["ita"] = "ita",
        ["pt"] = "por", ["por"] = "por",
        ["ru"] = "rus", ["rus"] = "rus",
        ["hi"] = "hin", ["hin"] = "hin",
        ["te"] = "tel", ["tel"] = "tel",
        ["ta"] = "tam", ["tam"] = "tam",
        ["ml"] = "mal", ["mal"] = "mal",
        ["kn"] = "kan", ["kan"] = "kan",
        ["ar"] = "ara", ["ara"] = "ara",
        ["nl"] = "nld", ["nld"] = "nld", ["dut"] = "nld",
        ["pl"] = "pol", ["pol"] = "pol",
        ["sv"] = "swe", ["swe"] = "swe",
        ["tr"] = "tur", ["tur"] = "tur",
        ["vi"] = "vie", ["vie"] = "vie",
        ["th"] = "tha", ["tha"] = "tha",
        ["id"] = "ind", ["ind"] = "ind",
        ["uk"] = "ukr", ["ukr"] = "ukr"
    };

    public static bool ShouldEnableSubtitles(
        bool subsOnByDefault,
        string? exceptionLanguagesCsv,
        string? activeAudioLanguage)
    {
        if (string.IsNullOrWhiteSpace(exceptionLanguagesCsv) || string.IsNullOrWhiteSpace(activeAudioLanguage))
            return subsOnByDefault;

        string normalizedAudio = NormalizeLanguageCode(activeAudioLanguage);
        if (normalizedAudio.Length == 0)
            return subsOnByDefault;

        foreach (string rawToken in exceptionLanguagesCsv.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(NormalizeLanguageCode(rawToken), normalizedAudio, StringComparison.OrdinalIgnoreCase))
                return !subsOnByDefault;
        }

        return subsOnByDefault;
    }

    public static string NormalizeLanguageCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        string trimmed = raw.Trim();
        // Handle BCP-47 region tags such as "en-US" or "ja-JP".
        int dash = trimmed.IndexOfAny(['-', '_']);
        if (dash > 0)
            trimmed = trimmed[..dash];

        return IsoAliases.TryGetValue(trimmed, out string? canonical)
            ? canonical
            : trimmed.ToLowerInvariant();
    }
}

