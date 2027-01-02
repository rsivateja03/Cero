using System.Collections.ObjectModel;
using Cero.Core.Playback;

namespace Cero.Core.Preferences;

/// <summary>Immutable user preferences snapshot. Call <see cref="Normalize"/> to clamp and repair values.</summary>
public sealed record Preferences
{
    public const int CurrentShortcutsVersion = 10;
    public const string DefaultSubFont = "Segoe UI";
    public const string DefaultSubColor = "#FFFFFFFF";

    public static IReadOnlyList<int> SeekStepChoices { get; } = [5, 10, 15, 30];
    public static IReadOnlyList<int> VolumeStepChoices { get; } = [1, 2, 5, 10];
    public static IReadOnlyList<int> DelayStepMsChoices { get; } = [10, 25, 50, 100, 250, 500];

    // Playback
    public int SeekStepSeconds { get; init; } = 5;
    public SeekFeedbackMode SeekFeedback { get; init; } = SeekFeedbackMode.Controls;
    public bool ResumeLastPosition { get; init; } = false;
    public HrSeekMode HrSeek { get; init; } = HrSeekMode.Absolute;
    public bool KeepOsdOnPause { get; init; } = true;
    public EndOfPlaylistMode EndOfPlaylist { get; init; } = EndOfPlaylistMode.CloseWindow;
    public WheelGestureAction MouseWheelAction { get; init; } = WheelGestureAction.Volume;
    public WheelGestureAction ShiftWheelAction { get; init; } = WheelGestureAction.Seek;
    public WheelGestureAction HorizontalWheelAction { get; init; } = WheelGestureAction.Seek;
    public int GestureSensitivityPercent { get; init; } = 100;
    public ClickGestureAction RightClickAction { get; init; } = ClickGestureAction.ContextMenu;
    public ClickGestureAction MiddleClickAction { get; init; } = ClickGestureAction.PlayPause;
    public ClickGestureAction DoubleClickAction { get; init; } = ClickGestureAction.Fullscreen;

    // Video & HDR
    public VideoOutputMode VideoOutput { get; init; } = VideoOutputMode.GpuNext;
    public VideoProfileMode VideoProfile { get; init; } = VideoProfileMode.Default;
    public HwDecodeMode HwDecode { get; init; } = HwDecodeMode.AutoSafe;
    public DeinterlaceMode Deinterlace { get; init; } = DeinterlaceMode.Auto;
    public bool HdrPassthrough { get; init; } = false;
    public bool HdrComputePeak { get; init; } = true; // true = "auto" (mpv default), false = "no"
    public ToneMapping ToneMapping { get; init; } = ToneMapping.Auto;
    public bool BlurVideoEdges { get; init; } = false;
    public int EdgeBlurRadius { get; init; } = 20;
    public bool DisplayResample { get; init; } = false;
    public bool Interpolation { get; init; } = false;
    public InterpolationFilter InterpolationFilter { get; init; } = InterpolationFilter.Oversample;
    public IReadOnlyList<string> ShaderPaths { get; init; } = [];
    public IReadOnlyList<string> DefaultShaderPaths { get; init; } = [];

    // Audio
    public int DefaultVolume { get; init; } = 100;
    public int MaxVolume { get; init; } = 130;
    public int VolumeStepPercent { get; init; } = 5;
    public int AudioDelayStepMs { get; init; } = 100;
    public string PreferredAudioLanguages { get; init; } = string.Empty;
    public bool NormalizeVolume { get; init; } = false;
    public bool AudioPitchCorrection { get; init; } = true;
    public bool PauseOnAudioDisconnect { get; init; } = false;
    public string AudioDevice { get; init; } = "auto";

    // Subtitles (SubPos uses canonical mpv convention: 0 = top, 100 = bottom)
    public bool SubsOnByDefault { get; init; } = true;
    public string SubLangExceptions { get; init; } = string.Empty;
    public bool UpdateSubsOnAudioChange { get; init; } = false;
    public int SubDelayStepMs { get; init; } = 100;
    public string SubFont { get; init; } = DefaultSubFont;
    public int SubFontSize { get; init; } = 44;
    public string SubColor { get; init; } = DefaultSubColor;
    public double SubBorderSize { get; init; } = 2.5;
    public double SubBlur { get; init; } = 0.0;
    public double SubShadowOffset { get; init; } = 0.0;
    public int SubPos { get; init; } = 95;

    // Window, UI and OSD
    public OsdLayoutMode OsdLayout { get; init; } = OsdLayoutMode.EdgeGradient;
    public int EdgeGradientOpacityPercent { get; init; } = 80;
    public int PanelSurfaceOpacityPercent { get; init; } = 80;
    public int FloatingPillLengthPercent { get; init; } = 100;
    public IconStyleMode IconStyle { get; init; } = IconStyleMode.Solid;
    public double OsdHideDelaySeconds { get; init; } = 2.5;
    public double CursorHideDelaySeconds { get; init; } = 2.0;
    public double ToastHideDelaySeconds { get; init; } = 1.4;
    public StatsDisplayMode StatsDisplayMode { get; init; } = StatsDisplayMode.Toggle;
    public double StatsHideDelaySeconds { get; init; } = 5.0;
    public bool ShowChapterInTitleBar { get; init; } = true;
    public bool ShowSeekThumbnails { get; init; } = false;
    public bool FitWindowToVideo { get; init; } = false;
    public bool RememberWindowPosition { get; init; } = false;
    public int? SavedWindowX { get; init; }
    public int? SavedWindowY { get; init; }
    public int? SavedWindowWidth { get; init; }
    public int? SavedWindowHeight { get; init; }

    // Screenshots
    public ScreenshotFormat ScreenshotFormat { get; init; } = ScreenshotFormat.Png;
    public string ScreenshotDirectory { get; init; } = string.Empty;
    public bool ScreenshotIncludeSubtitles { get; init; } = true;
    public int ScreenshotQuality { get; init; } = 90;

    // OSD button visibility (Play/Pause, Previous, Next, and Settings are always shown)
    public bool ShowSeekButtons { get; init; } = false;
    public bool ShowAudioButton { get; init; } = true;
    public bool ShowAudioDeviceButton { get; init; } = false;
    public bool ShowSubtitleButton { get; init; } = true;
    public bool ShowChapterButton { get; init; } = false;
    public bool ShowStatsButton { get; init; } = true;
    public bool ShowVolumeControls { get; init; } = true;
    public bool ShowSpeedButton { get; init; } = false;
    public bool ShowLoopButton { get; init; } = false;
    public bool ShowScreenshotButton { get; init; } = false;
    public bool ShowShadersButton { get; init; } = false;
    public bool ShowPlaylistButton { get; init; } = true;
    public bool ShowAlwaysOnTopButton { get; init; } = false;
    public bool ShowMiniPlayerButton { get; init; } = false;
    public bool ShowFullscreenButton { get; init; } = true;

    // Right-click context menu item visibility (Open, Settings, and Close are always shown)
    public bool ShowCtxPlayPause { get; init; } = true;
    public bool ShowCtxSeek { get; init; } = false;
    public bool ShowCtxPlaylist { get; init; } = false;
    public bool ShowCtxAudio { get; init; } = true;
    public bool ShowCtxAudioDevice { get; init; } = false;
    public bool ShowCtxSubtitles { get; init; } = true;
    public bool ShowCtxChapters { get; init; } = true;
    public bool ShowCtxShaders { get; init; } = false;
    public bool ShowCtxSpeed { get; init; } = false;
    public bool ShowCtxScreenshot { get; init; } = false;
    public bool ShowCtxInfo { get; init; } = true;
    public bool ShowCtxAlwaysOnTop { get; init; } = false;
    public bool ShowCtxMiniPlayer { get; init; } = true;
    public bool ShowCtxFullscreen { get; init; } = true;
    public bool ShowCtxShortcuts { get; init; } = false;

    // General
    public bool SingleInstance { get; init; } = false;

    // Shortcuts: canonical key name -> action (one key per action), plus optional user-created shortcut cards.
    public int ShortcutsVersion { get; init; } = CurrentShortcutsVersion;
    public IReadOnlyDictionary<string, ShortcutAction> Shortcuts { get; init; } = DefaultShortcuts();
    public IReadOnlyList<ShortcutCard> CustomShortcutCards { get; init; } = [];

    public static IReadOnlyDictionary<string, ShortcutAction> DefaultShortcuts() =>
        new ReadOnlyDictionary<string, ShortcutAction>(new Dictionary<string, ShortcutAction>(StringComparer.Ordinal)
        {
            ["Space"] = ShortcutAction.PlayPause,
            ["Left"] = ShortcutAction.SeekBack,
            ["Right"] = ShortcutAction.SeekForward,
            ["188"] = ShortcutAction.FrameBack,     // VK_OEM_COMMA ','
            ["190"] = ShortcutAction.FrameForward,  // VK_OEM_PERIOD '.'
            ["Up"] = ShortcutAction.VolumeUp,
            ["Down"] = ShortcutAction.VolumeDown,
            ["S"] = ShortcutAction.CycleSub,
            ["A"] = ShortcutAction.CycleAudio,
            ["G"] = ShortcutAction.CycleShaders,
            ["M"] = ShortcutAction.Mute,
            ["F"] = ShortcutAction.Fullscreen,
            ["Z"] = ShortcutAction.SubDelayDown,
            ["X"] = ShortcutAction.SubDelayUp,
            ["219"] = ShortcutAction.SpeedDown,   // VK_OEM_4 '['
            ["221"] = ShortcutAction.SpeedUp,     // VK_OEM_6 ']'
            ["Ctrl+Z"] = ShortcutAction.AudioDelayDown,
            ["Ctrl+X"] = ShortcutAction.AudioDelayUp,
            ["Ctrl+Down"] = ShortcutAction.PreviousChapter,
            ["Ctrl+Up"] = ShortcutAction.NextChapter,
            ["Shift+Left"] = ShortcutAction.PreviousFile,
            ["Shift+Right"] = ShortcutAction.NextFile,
            ["P"] = ShortcutAction.TogglePlaylist,
            ["L"] = ShortcutAction.ToggleLoopFile,
            ["Ctrl+S"] = ShortcutAction.Screenshot,
            ["Ctrl+O"] = ShortcutAction.OpenFile,
            ["Ctrl+I"] = ShortcutAction.OpenSettings,
            ["I"] = ShortcutAction.ToggleStats,
            ["T"] = ShortcutAction.ToggleAlwaysOnTop,
            ["C"] = ShortcutAction.ToggleCompactOverlay,
            ["Shift+191"] = ShortcutAction.ToggleShortcutsOverlay,
            ["Ctrl+W"] = ShortcutAction.CloseWindow
        });

    /// <summary>Returns a normalized immutable copy with clamped ranges and repaired shortcut bindings.</summary>
    public Preferences Normalize()
    {
        int seekStep = SeekStepChoices.Contains(SeekStepSeconds) ? SeekStepSeconds : 5;
        int maxVolume = Math.Clamp(MaxVolume, 100, 150);
        int defaultVolume = Math.Clamp(DefaultVolume, 0, maxVolume);
        int volumeStep = VolumeStepChoices.Contains(VolumeStepPercent) ? VolumeStepPercent : 5;
        int audioDelayStepMs = DelayStepMsChoices.Contains(AudioDelayStepMs) ? AudioDelayStepMs : 100;
        int subDelayStepMs = DelayStepMsChoices.Contains(SubDelayStepMs) ? SubDelayStepMs : 100;
        string audioDevice = string.IsNullOrWhiteSpace(AudioDevice) ? "auto" : AudioDevice.Trim();
        string[] normalizedShaders = (ShaderPaths ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var shaderSet = new HashSet<string>(normalizedShaders, StringComparer.OrdinalIgnoreCase);
        string[] normalizedDefaultShaders = (DefaultShaderPaths ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Where(shaderSet.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        string subFont = string.IsNullOrWhiteSpace(SubFont) ? DefaultSubFont : SubFont.Trim();
        string subColor = NormalizeHexColor(SubColor, DefaultSubColor);
        int subFontSize = Math.Clamp(SubFontSize, 20, 80);
        double subBorderSize = FiniteClamp(SubBorderSize, 0, 6, 2.5);
        double subBlur = FiniteClamp(SubBlur, 0, 10, 0.0);
        double subShadowOffset = FiniteClamp(SubShadowOffset, 0, 6, 0.0);
        int subPos = Math.Clamp(SubPos, 0, 100);
        int edgeBlurRadius = Math.Clamp(EdgeBlurRadius, 5, 50);
        int edgeGradientOpacity = Math.Clamp(EdgeGradientOpacityPercent, 40, 90);
        int panelSurfaceOpacity = Math.Clamp(PanelSurfaceOpacityPercent, 50, 92);
        int floatingPillLength = Math.Clamp(FloatingPillLengthPercent, 50, 100);

        double osdHide = FiniteClamp(OsdHideDelaySeconds, 1, 8, 2.5);
        double cursorHide = FiniteClamp(CursorHideDelaySeconds, 0.5, 8, 2.0);
        double toastHide = FiniteClamp(ToastHideDelaySeconds, 0.5, 5.0, 1.4);
        double statsHide = FiniteClamp(StatsHideDelaySeconds, 3, 30, 5.0);
        int? savedWidth = SavedWindowWidth is int sw && sw > 0 ? sw : null;
        int? savedHeight = SavedWindowHeight is int sh && sh > 0 ? sh : null;

        var cleanedShortcuts = new Dictionary<string, ShortcutAction>(StringComparer.Ordinal);
        if (Shortcuts is not null)
        {
            foreach (var (name, action) in Shortcuts)
            {
                if (ShortcutKey.TryParse(name, out ShortcutKey parsedKey))
                    cleanedShortcuts[parsedKey.Name] = action;
            }
        }

        if (cleanedShortcuts.Count == 0)
        {
            foreach (var (name, action) in DefaultShortcuts())
                cleanedShortcuts[name] = action;
        }
        else if (ShortcutsVersion < CurrentShortcutsVersion)
        {
            // Backfill newly introduced default actions once per version.
            foreach (var (name, action) in DefaultShortcuts())
            {
                if (!cleanedShortcuts.ContainsKey(name) && !cleanedShortcuts.ContainsValue(action))
                    cleanedShortcuts[name] = action;
            }
        }

        return this with
        {
            SeekStepSeconds = seekStep,
            SeekFeedback = Enum.IsDefined(SeekFeedback) ? SeekFeedback : SeekFeedbackMode.Controls,
            HrSeek = Enum.IsDefined(HrSeek) ? HrSeek : HrSeekMode.Absolute,
            EndOfPlaylist = Enum.IsDefined(EndOfPlaylist) ? EndOfPlaylist : EndOfPlaylistMode.CloseWindow,
            MouseWheelAction = Enum.IsDefined(MouseWheelAction) ? MouseWheelAction : WheelGestureAction.Volume,
            ShiftWheelAction = Enum.IsDefined(ShiftWheelAction) ? ShiftWheelAction : WheelGestureAction.Seek,
            HorizontalWheelAction = Enum.IsDefined(HorizontalWheelAction) ? HorizontalWheelAction : WheelGestureAction.Seek,
            GestureSensitivityPercent = Math.Clamp(
                GestureSensitivityPercent,
                GestureStepAccumulator.MinSensitivityPercent,
                GestureStepAccumulator.MaxSensitivityPercent),
            RightClickAction = Enum.IsDefined(RightClickAction) ? RightClickAction : ClickGestureAction.ContextMenu,
            MiddleClickAction = Enum.IsDefined(MiddleClickAction) && MiddleClickAction != ClickGestureAction.ContextMenu
                ? MiddleClickAction
                : ClickGestureAction.PlayPause,
            DoubleClickAction = Enum.IsDefined(DoubleClickAction) && DoubleClickAction != ClickGestureAction.ContextMenu
                ? DoubleClickAction
                : ClickGestureAction.Fullscreen,
            VideoOutput = Enum.IsDefined(VideoOutput) ? VideoOutput : VideoOutputMode.GpuNext,
            VideoProfile = Enum.IsDefined(VideoProfile) ? VideoProfile : VideoProfileMode.Default,
            HwDecode = Enum.IsDefined(HwDecode) ? HwDecode : HwDecodeMode.AutoSafe,
            Deinterlace = Enum.IsDefined(Deinterlace) ? Deinterlace : DeinterlaceMode.Auto,
            ToneMapping = Enum.IsDefined(ToneMapping) ? ToneMapping : ToneMapping.Auto,
            InterpolationFilter = Enum.IsDefined(InterpolationFilter) ? InterpolationFilter : InterpolationFilter.Oversample,
            StatsDisplayMode = Enum.IsDefined(StatsDisplayMode) ? StatsDisplayMode : StatsDisplayMode.Toggle,
            OsdLayout = Enum.IsDefined(OsdLayout) ? OsdLayout : OsdLayoutMode.EdgeGradient,
            IconStyle = Enum.IsDefined(IconStyle) ? IconStyle : IconStyleMode.Solid,
            ScreenshotFormat = Enum.IsDefined(ScreenshotFormat) ? ScreenshotFormat : ScreenshotFormat.Png,
            ScreenshotDirectory = (ScreenshotDirectory ?? string.Empty).Trim(),
            ScreenshotQuality = Math.Clamp(ScreenshotQuality, 10, 100),
            ShaderPaths = normalizedShaders,
            DefaultShaderPaths = normalizedDefaultShaders,
            MaxVolume = maxVolume,
            DefaultVolume = defaultVolume,
            VolumeStepPercent = volumeStep,
            AudioDelayStepMs = audioDelayStepMs,
            PreferredAudioLanguages = (PreferredAudioLanguages ?? string.Empty).Trim(),
            AudioDevice = audioDevice,
            SubFont = subFont,
            SubLangExceptions = (SubLangExceptions ?? string.Empty).Trim(),
            SubDelayStepMs = subDelayStepMs,
            SubColor = subColor,
            SubFontSize = subFontSize,
            SubBorderSize = subBorderSize,
            SubBlur = subBlur,
            SubShadowOffset = subShadowOffset,
            SubPos = subPos,
            EdgeBlurRadius = edgeBlurRadius,
            EdgeGradientOpacityPercent = edgeGradientOpacity,
            PanelSurfaceOpacityPercent = panelSurfaceOpacity,
            FloatingPillLengthPercent = floatingPillLength,
            OsdHideDelaySeconds = osdHide,
            CursorHideDelaySeconds = cursorHide,
            ToastHideDelaySeconds = toastHide,
            StatsHideDelaySeconds = statsHide,
            SavedWindowWidth = savedWidth,
            SavedWindowHeight = savedHeight,
            ShortcutsVersion = CurrentShortcutsVersion,
            Shortcuts = new ReadOnlyDictionary<string, ShortcutAction>(cleanedShortcuts),
            CustomShortcutCards = NormalizeCustomShortcutCards(CustomShortcutCards, cleanedShortcuts)
        };
    }

    private static IReadOnlyList<ShortcutCard> NormalizeCustomShortcutCards(
        IReadOnlyList<ShortcutCard>? rawCards,
        IReadOnlyDictionary<string, ShortcutAction> builtInBindings)
    {
        if (rawCards is null || rawCards.Count == 0)
            return [];

        var usedCardIds = new HashSet<string>(StringComparer.Ordinal);
        var usedShortcutIds = new HashSet<string>(StringComparer.Ordinal);
        var claimedBuiltIns = new HashSet<ShortcutAction>();
        var claimedKeys = new HashSet<string>(builtInBindings.Keys, StringComparer.Ordinal);
        var normalized = new List<ShortcutCard>(rawCards.Count);

        foreach (ShortcutCard? card in rawCards)
        {
            if (card is null)
                continue;

            string cardId = string.IsNullOrWhiteSpace(card.Id) ? Guid.NewGuid().ToString("N")[..8] : card.Id.Trim();
            while (!usedCardIds.Add(cardId))
                cardId = Guid.NewGuid().ToString("N")[..8];

            string title = string.IsNullOrWhiteSpace(card.Title) ? "Custom" : card.Title.Trim();
            if (title.Length > 40)
                title = title[..40].TrimEnd();

            var builtIns = new List<ShortcutAction>();
            if (card.BuiltInActions is not null)
            {
                foreach (ShortcutAction action in card.BuiltInActions)
                {
                    if (Enum.IsDefined(action) && claimedBuiltIns.Add(action))
                        builtIns.Add(action);
                }
            }

            var customList = new List<CustomShortcut>();
            if (card.CustomShortcuts is not null)
            {
                foreach (CustomShortcut? item in card.CustomShortcuts)
                {
                    if (item is null)
                        continue;

                    string command = (item.Command ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(command))
                        continue;

                    string shortcutId = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N")[..8] : item.Id.Trim();
                    while (!usedShortcutIds.Add(shortcutId))
                        shortcutId = Guid.NewGuid().ToString("N")[..8];

                    string label = string.IsNullOrWhiteSpace(item.Label) ? command : item.Label.Trim();
                    if (label.Length > 48)
                        label = label[..48].TrimEnd();

                    string? normalizedKey = null;
                    if (ShortcutKey.TryParse(item.Key, out ShortcutKey parsed) && claimedKeys.Add(parsed.Name))
                        normalizedKey = parsed.Name;

                    string? toastMessage = string.IsNullOrWhiteSpace(item.ToastMessage)
                        ? null
                        : ToastTextSanitizer.Sanitize(item.ToastMessage);
                    if (string.IsNullOrEmpty(toastMessage))
                        toastMessage = null;

                    customList.Add(new CustomShortcut(shortcutId, label, command, normalizedKey, item.ShowToast, toastMessage));
                }
            }

            normalized.Add(new ShortcutCard(cardId, title, builtIns, customList));
        }

        return normalized;
    }

    public ShortcutKey? ResolveKey(ShortcutAction action)
    {
        foreach (var (name, boundAction) in Shortcuts)
        {
            if (boundAction == action && ShortcutKey.TryParse(name, out ShortcutKey key))
                return key;
        }

        return null;
    }

    /// <summary>Returns a copy with <paramref name="key"/> bound to <paramref name="action"/>,
    /// removing any previous binding for the action and reporting any displaced action.</summary>
    public (Preferences Updated, ShortcutAction? Displaced) Bind(ShortcutKey key, ShortcutAction action)
    {
        var updated = new Dictionary<string, ShortcutAction>(Shortcuts, StringComparer.Ordinal);
        ShortcutAction? displaced = updated.TryGetValue(key.Name, out ShortcutAction existing) && existing != action
            ? existing
            : null;

        foreach (string oldKey in updated.Where(kv => kv.Value == action).Select(kv => kv.Key).ToList())
            updated.Remove(oldKey);

        updated[key.Name] = action;

        return (this with { Shortcuts = new ReadOnlyDictionary<string, ShortcutAction>(updated) }, displaced);
    }

    public ShortcutBindingTarget? FindKeyOwner(ShortcutKey key)
    {
        if (Shortcuts.TryGetValue(key.Name, out ShortcutAction builtIn))
            return ShortcutBindingTarget.ForBuiltIn(builtIn);

        foreach (ShortcutCard card in CustomShortcutCards)
        {
            foreach (CustomShortcut item in card.CustomShortcuts)
            {
                if (ShortcutKey.TryParse(item.Key, out ShortcutKey existing) &&
                    string.Equals(existing.Name, key.Name, StringComparison.Ordinal))
                {
                    return ShortcutBindingTarget.ForCustom(card.Id, item.Id, item.Label);
                }
            }
        }

        return null;
    }

    public ShortcutKey? ResolveCustomKey(string cardId, string shortcutId)
    {
        ShortcutCard? card = CustomShortcutCards.FirstOrDefault(c => string.Equals(c.Id, cardId, StringComparison.Ordinal));
        CustomShortcut? item = card?.CustomShortcuts.FirstOrDefault(s => string.Equals(s.Id, shortcutId, StringComparison.Ordinal));
        return item is not null && ShortcutKey.TryParse(item.Key, out ShortcutKey parsed) ? parsed : null;
    }

    public Preferences BindBuiltIn(ShortcutKey key, ShortcutAction action, bool swap = false)
    {
        ShortcutKey? previousKey = ResolveKey(action);
        ShortcutBindingTarget? conflict = FindKeyOwner(key);
        if (conflict is { IsBuiltIn: true } c && c.BuiltInAction == action)
            return this;

        var builtIns = new Dictionary<string, ShortcutAction>(Shortcuts, StringComparer.Ordinal);
        foreach (string oldKey in builtIns.Where(kv => kv.Value == action).Select(kv => kv.Key).ToList())
            builtIns.Remove(oldKey);

        var cards = CustomShortcutCards.ToList();

        if (conflict is not null)
        {
            if (conflict.IsBuiltIn && conflict.BuiltInAction is { } otherAction)
            {
                builtIns.Remove(key.Name);
                if (swap && previousKey is { } swapKey)
                    builtIns[swapKey.Name] = otherAction;
            }
            else if (conflict.CardId is { } cId && conflict.CustomShortcutId is { } sId)
            {
                string? swapName = swap && previousKey is { } sk ? sk.Name : null;
                cards = ReplaceCustomShortcutKey(cards, cId, sId, swapName);
            }
        }

        builtIns[key.Name] = action;
        return this with
        {
            Shortcuts = new ReadOnlyDictionary<string, ShortcutAction>(builtIns),
            CustomShortcutCards = cards
        };
    }

    public Preferences UnbindBuiltIn(ShortcutAction action)
    {
        var builtIns = new Dictionary<string, ShortcutAction>(Shortcuts, StringComparer.Ordinal);
        foreach (string oldKey in builtIns.Where(kv => kv.Value == action).Select(kv => kv.Key).ToList())
            builtIns.Remove(oldKey);

        return this with { Shortcuts = new ReadOnlyDictionary<string, ShortcutAction>(builtIns) };
    }

    public Preferences BindCustom(ShortcutKey key, string cardId, string shortcutId, bool swap = false)
    {
        ShortcutKey? previousKey = ResolveCustomKey(cardId, shortcutId);
        ShortcutBindingTarget? conflict = FindKeyOwner(key);
        if (conflict is { IsBuiltIn: false } c &&
            string.Equals(c.CardId, cardId, StringComparison.Ordinal) &&
            string.Equals(c.CustomShortcutId, shortcutId, StringComparison.Ordinal))
        {
            return this;
        }

        var builtIns = new Dictionary<string, ShortcutAction>(Shortcuts, StringComparer.Ordinal);
        var cards = CustomShortcutCards.ToList();

        if (conflict is not null)
        {
            if (conflict.IsBuiltIn && conflict.BuiltInAction is { } otherAction)
            {
                builtIns.Remove(key.Name);
                if (swap && previousKey is { } swapKey)
                    builtIns[swapKey.Name] = otherAction;
            }
            else if (conflict.CardId is { } cId && conflict.CustomShortcutId is { } sId)
            {
                string? swapName = swap && previousKey is { } sk ? sk.Name : null;
                cards = ReplaceCustomShortcutKey(cards, cId, sId, swapName);
            }
        }

        cards = ReplaceCustomShortcutKey(cards, cardId, shortcutId, key.Name);
        return this with
        {
            Shortcuts = new ReadOnlyDictionary<string, ShortcutAction>(builtIns),
            CustomShortcutCards = cards
        };
    }

    public Preferences UnbindCustom(string cardId, string shortcutId) =>
        this with { CustomShortcutCards = ReplaceCustomShortcutKey(CustomShortcutCards.ToList(), cardId, shortcutId, null) };

    public Preferences MoveBuiltInToCard(ShortcutAction action, string cardId)
    {
        var cards = CustomShortcutCards.Select(c =>
        {
            var filtered = c.BuiltInActions.Where(a => a != action).ToList();
            if (string.Equals(c.Id, cardId, StringComparison.Ordinal))
                filtered.Add(action);
            return c with { BuiltInActions = filtered };
        }).ToList();

        return this with { CustomShortcutCards = cards };
    }

    public Preferences ReturnBuiltInToDefaultCard(ShortcutAction action)
    {
        var cards = CustomShortcutCards
            .Select(c => c.BuiltInActions.Contains(action)
                ? c with { BuiltInActions = c.BuiltInActions.Where(a => a != action).ToList() }
                : c)
            .ToList();

        return this with { CustomShortcutCards = cards };
    }

    public IReadOnlyDictionary<ShortcutKey, CustomShortcut> ResolvedCustomShortcuts()
    {
        var result = new Dictionary<ShortcutKey, CustomShortcut>();
        foreach (ShortcutCard card in CustomShortcutCards)
        {
            foreach (CustomShortcut item in card.CustomShortcuts)
            {
                if (ShortcutKey.TryParse(item.Key, out ShortcutKey key))
                    result[key] = item;
            }
        }

        return result;
    }

    private static List<ShortcutCard> ReplaceCustomShortcutKey(
        List<ShortcutCard> cards,
        string cardId,
        string shortcutId,
        string? newKey)
    {
        for (int i = 0; i < cards.Count; i++)
        {
            if (!string.Equals(cards[i].Id, cardId, StringComparison.Ordinal))
                continue;

            var items = cards[i].CustomShortcuts.ToList();
            for (int j = 0; j < items.Count; j++)
            {
                if (string.Equals(items[j].Id, shortcutId, StringComparison.Ordinal))
                {
                    items[j] = items[j] with { Key = newKey };
                    cards[i] = cards[i] with { CustomShortcuts = items };
                    return cards;
                }
            }
        }

        return cards;
    }

    public IReadOnlyDictionary<ShortcutKey, ShortcutAction> ResolvedShortcuts()
    {
        var result = new Dictionary<ShortcutKey, ShortcutAction>();
        foreach (var (name, action) in Shortcuts)
        {
            if (ShortcutKey.TryParse(name, out ShortcutKey key))
                result[key] = action;
        }

        return result;
    }

    private static double FiniteClamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static string NormalizeHexColor(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        string trimmed = raw.Trim();
        if (trimmed.StartsWith('#'))
            trimmed = trimmed[1..];

        if (trimmed.Length == 6 && IsAsciiHex(trimmed))
            return $"#FF{trimmed.ToUpperInvariant()}";

        if (trimmed.Length == 8 && IsAsciiHex(trimmed))
            return $"#{trimmed.ToUpperInvariant()}";

        return fallback;
    }

    private static bool IsAsciiHex(string value)
    {
        foreach (char c in value)
        {
            if (!Uri.IsHexDigit(c))
                return false;
        }

        return true;
    }
}

