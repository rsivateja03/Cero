namespace Cero.Core.Playback;

/// <summary>Strict allowlist ensuring custom shortcuts only control playback, tracks, audio, subtitles, and rendering.</summary>
public static class MpvCommandValidator
{
    public static IReadOnlyList<string> StandaloneCommands { get; } =
    [
        "seek",
        "revert-seek",
        "frame-step",
        "frame-back-step",
        "ab-loop",
        "playlist-next",
        "playlist-prev",
        "sub-seek",
        "sub-step",
        "sub-reload",
        "screenshot"
    ];

    public static IReadOnlyList<string> PropertyVerbs { get; } =
    [
        "set",
        "add",
        "multiply",
        "cycle",
        "cycle-values"
    ];

    public static IReadOnlyList<string> ChangeListProperties { get; } =
    [
        "glsl-shaders",
        "vf",
        "af"
    ];

    public static IReadOnlyList<string> PlaybackProperties { get; } =
    [
        "pause", "speed", "chapter", "edition", "loop-file", "loop-playlist",
        "ab-loop-a", "ab-loop-b", "aid", "sid", "secondary-sid", "vid"
    ];

    public static IReadOnlyList<string> AudioProperties { get; } =
    [
        "volume", "mute", "audio-delay", "audio-pitch-correction",
        "audio-channels", "audio-normalize-downmix", "af", "alang"
    ];

    public static IReadOnlyList<string> SubtitleProperties { get; } =
    [
        "sub-delay", "sub-scale", "sub-pos", "sub-visibility",
        "secondary-sub-visibility", "secondary-sub-pos", "sub-font-size",
        "sub-border-size", "sub-blur", "sub-shadow-offset", "sub-color",
        "sub-ass-override", "sub-ass-scale-with-window", "sub-use-margins", "slang"
    ];

    public static IReadOnlyList<string> VideoProperties { get; } =
    [
        "brightness", "contrast", "saturation", "gamma", "hue",
        "deband", "deband-iterations", "deband-threshold", "deband-range", "deband-grain",
        "deinterlace", "video-rotate", "video-zoom", "video-pan-x", "video-pan-y",
        "video-align-x", "video-align-y", "video-unscaled", "video-aspect-override", "panscan",
        "video-sync", "interpolation", "tscale", "hwdec", "tone-mapping", "tone-mapping-param",
        "target-colorspace-hint", "hdr-compute-peak", "gamut-mapping-mode", "target-peak",
        "correct-downscaling", "linear-downscaling", "sigmoid-upscaling",
        "scale", "cscale", "dscale", "scale-antiring", "cscale-antiring", "dscale-antiring",
        "dither-depth", "temporal-dither", "border-background", "background-blur-radius",
        "glsl-shaders", "vf"
    ];

    private static readonly HashSet<string> StandaloneSet = new(StandaloneCommands, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> PropertyVerbSet = new(PropertyVerbs, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ChangeListPropertySet = new(ChangeListProperties, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> AllowedPropertySet = new(
        PlaybackProperties.Concat(AudioProperties).Concat(SubtitleProperties).Concat(VideoProperties),
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> UiOwnedTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "border", "fullscreen", "window-maximized", "window-minimized", "maximized", "minimized",
        "ontop", "geometry", "autofit", "autofit-larger", "autofit-smaller", "title",
        "show-text", "show-progress", "print-text", "cursor-autohide"
    };

    public static bool Validate(string? rawCommand, out string error)
    {
        IReadOnlyList<string[]> commands = MpvCommandParser.SplitCommands(rawCommand);
        if (commands.Count == 0)
        {
            error = "Enter a valid mpv command.";
            return false;
        }

        foreach (string[] args in commands)
        {
            if (!ValidateArgs(args, out error))
                return false;
        }

        error = string.Empty;
        return true;
    }

    public static bool ValidateArgs(string[] args, out string error)
    {
        if (args.Length == 0 || string.IsNullOrWhiteSpace(args[0]))
        {
            error = "Command is empty.";
            return false;
        }

        string verb = args[0].Trim();
        if (StandaloneSet.Contains(verb))
        {
            error = string.Empty;
            return true;
        }

        if (PropertyVerbSet.Contains(verb))
        {
            if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
            {
                error = $"\"{verb}\" requires a property name.";
                return false;
            }

            string prop = args[1].Trim();
            if (!AllowedPropertySet.Contains(prop))
            {
                error = IsUiOwned(prop)
                    ? $"\"{prop}\" is controlled by Cero UI and cannot be changed via custom command."
                    : $"Property \"{prop}\" is not allowed.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        if (string.Equals(verb, "change-list", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
            {
                error = "\"change-list\" requires a property name (glsl-shaders, vf, or af).";
                return false;
            }

            string prop = args[1].Trim();
            if (!ChangeListPropertySet.Contains(prop))
            {
                error = $"\"change-list\" only allows glsl-shaders, vf, or af (not \"{prop}\").";
                return false;
            }

            error = string.Empty;
            return true;
        }

        error = IsUiOwned(verb)
            ? $"\"{verb}\" is controlled by Cero UI and is not allowed."
            : $"Command \"{verb}\" is not allowed. Only playback, audio, subtitle, and rendering commands are permitted.";
        return false;
    }

    private static bool IsUiOwned(string token) =>
        UiOwnedTokens.Contains(token) ||
        token.StartsWith("window-", StringComparison.OrdinalIgnoreCase) ||
        token.StartsWith("osd-", StringComparison.OrdinalIgnoreCase) ||
        token.StartsWith("input-", StringComparison.OrdinalIgnoreCase);
}

