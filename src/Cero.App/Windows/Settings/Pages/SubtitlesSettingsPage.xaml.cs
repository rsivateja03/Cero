using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Windows.UI;

namespace Cero.App.Windows.Settings.Pages;

public sealed partial class SubtitlesSettingsPage : UserControl, ISettingsPage
{
    private readonly SettingsPageControls _controls = new();
    private readonly Dictionary<string, string> _importedFontPaths = new(StringComparer.OrdinalIgnoreCase);
    private SettingsPageContext? _ctx;

    public SubtitlesSettingsPage()
    {
        InitializeComponent();
    }

    internal void Initialize(SettingsPageContext ctx)
    {
        _ctx = ctx;

        SubsOnToggle.Toggled += (_, _) =>
        {
            Preferences updated = ctx.UpdatePref(p => p with { SubsOnByDefault = SubsOnToggle.IsOn });
            UpdateSubLangExceptionsHint(updated.SubsOnByDefault);
        };
        SettingsPageHelpers.WireLanguageTextBox(
            ctx,
            SubLangExceptionsBox,
            SubLangApplyButton,
            SubLangStatusGlyph,
            p => p.SubLangExceptions,
            (p, normalized) => p with { SubLangExceptions = normalized },
            p => UpdateConditionalCards(p, ctx.HasRefreshedOnce()));
        UpdateSubsOnAudioChangeToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { UpdateSubsOnAudioChange = UpdateSubsOnAudioChangeToggle.IsOn });
        SubDelayStepCombo.SelectionChanged += (_, _) =>
        {
            if (SettingsPageHelpers.TryGetInt(SubDelayStepCombo, out int ms))
                ctx.UpdatePref(p => p with { SubDelayStepMs = ms });
        };
        SubFontCombo.SelectionChanged += (_, _) =>
        {
            if (SubFontCombo.SelectedItem is ComboBoxItem { Content: string name } && !string.IsNullOrWhiteSpace(name))
            {
                string trimmed = name.Trim();
                UpdateRemoveSubFontButton(trimmed);
                ctx.UpdatePref(p => p with { SubFont = trimmed });
            }
        };
        SubFontCombo.Loaded += (_, _) => SyncSubFontCombo(ctx.Store.Current.SubFont);

        _controls.WireSlider(ctx, SubSizeSlider, SubSizeValue, v => ((int)v).ToString(CultureInfo.InvariantCulture),
            (p, v) => p with { SubFontSize = (int)v });
        _controls.WireSlider(ctx, SubBorderSlider, SubBorderValue, v => v.ToString("0.0", CultureInfo.InvariantCulture),
            (p, v) => p with { SubBorderSize = v });
        _controls.WireSlider(ctx, SubBlurSlider, SubBlurValue, v => v.ToString("0.0", CultureInfo.InvariantCulture),
            (p, v) => p with { SubBlur = v });
        _controls.WireSlider(ctx, SubShadowSlider, SubShadowValue, v => v.ToString("0.0", CultureInfo.InvariantCulture),
            (p, v) => p with { SubShadowOffset = v });
        // Slider UI runs 0 (Bottom) -> 100 (Top); stored Preferences.SubPos stays canonical mpv (0 = top, 100 = bottom).
        SubPosSlider.ValueChanged += (_, _) =>
            ctx.UpdatePref(p => p with { SubPos = 100 - (int)Math.Round(SubPosSlider.Value) });

        Preferences defaults = SettingsPageHelpers.Defaults;
        _controls.TrackReset(SubsOnReset, p => p.SubsOnByDefault == defaults.SubsOnByDefault,
            p => p with { SubsOnByDefault = defaults.SubsOnByDefault });
        _controls.TrackReset(SubLangExceptionsReset, p => string.Equals(p.SubLangExceptions, defaults.SubLangExceptions, StringComparison.OrdinalIgnoreCase),
            p => p with { SubLangExceptions = defaults.SubLangExceptions });
        _controls.TrackReset(UpdateSubsOnAudioChangeReset, p => p.UpdateSubsOnAudioChange == defaults.UpdateSubsOnAudioChange,
            p => p with { UpdateSubsOnAudioChange = defaults.UpdateSubsOnAudioChange });
        _controls.TrackReset(SubDelayStepReset, p => p.SubDelayStepMs == defaults.SubDelayStepMs,
            p => p with { SubDelayStepMs = defaults.SubDelayStepMs });
        _controls.TrackReset(SubFontReset, p => string.Equals(p.SubFont, defaults.SubFont, StringComparison.OrdinalIgnoreCase),
            p => p with { SubFont = defaults.SubFont });
        _controls.TrackReset(SubColorReset, p => string.Equals(p.SubColor, defaults.SubColor, StringComparison.OrdinalIgnoreCase),
            p => p with { SubColor = defaults.SubColor });
        _controls.TrackReset(SubSizeReset, p => p.SubFontSize == defaults.SubFontSize,
            p => p with { SubFontSize = defaults.SubFontSize });
        _controls.TrackReset(SubBorderReset, p => Math.Abs(p.SubBorderSize - defaults.SubBorderSize) < 0.001,
            p => p with { SubBorderSize = defaults.SubBorderSize });
        _controls.TrackReset(SubBlurReset, p => Math.Abs(p.SubBlur - defaults.SubBlur) < 0.001,
            p => p with { SubBlur = defaults.SubBlur });
        _controls.TrackReset(SubShadowReset, p => Math.Abs(p.SubShadowOffset - defaults.SubShadowOffset) < 0.001,
            p => p with { SubShadowOffset = defaults.SubShadowOffset });
        _controls.TrackReset(SubPosReset, p => p.SubPos == defaults.SubPos,
            p => p with { SubPos = defaults.SubPos });
    }

    public void Refresh(Preferences p)
    {
        SubsOnToggle.IsOn = p.SubsOnByDefault;
        SubLangExceptionsBox.Text = p.SubLangExceptions;
        SubLangApplyButton.IsEnabled = false;
        SubLangStatusGlyph.Visibility = Visibility.Collapsed;
        ToolTipService.SetToolTip(SubLangStatusGlyph, null);
        UpdateSubsOnAudioChangeToggle.IsOn = p.UpdateSubsOnAudioChange;
        SettingsPageHelpers.SelectTag(SubDelayStepCombo, p.SubDelayStepMs.ToString(CultureInfo.InvariantCulture));
        UpdateSubLangExceptionsHint(p.SubsOnByDefault);
        SyncSubFontCombo(p.SubFont);
        SyncSubColorUi(p.SubColor);
        SubSizeSlider.Value = p.SubFontSize;
        SubBorderSlider.Value = p.SubBorderSize;
        SubBlurSlider.Value = p.SubBlur;
        SubShadowSlider.Value = p.SubShadowOffset;
        SubPosSlider.Value = 100 - p.SubPos;
    }

    public void UpdateResetButtons(Preferences p) => _controls.UpdateResetButtons(p);

    public void UpdateConditionalCards(Preferences p, bool animate)
    {
        if (_ctx is null)
            return;

        _ctx.SetFadeVisible(UpdateSubsOnAudioChangeCard, !string.IsNullOrWhiteSpace(p.SubLangExceptions), animate);
    }

    public void UpdateSliderLabels() => _controls.UpdateSliderLabels();

    public void SetRestartBadge(bool fontDirty, bool animate)
    {
        if (_ctx is not null)
            _ctx.SetFadeVisible(SubFontRestartBadge, fontDirty, animate);
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not null)
            _controls.HandleResetClick(sender, _ctx);
    }

    private void UpdateSubLangExceptionsHint(bool subsOnByDefault)
    {
        SubLangExceptionsCard.Description = subsOnByDefault
            ? "Disable subtitles automatically when audio matches these ISO codes (e.g. eng, fr)."
            : "Enable subtitles automatically when audio matches these ISO codes (e.g. jpn, kor).";
    }

    private async void BrowseSubFont_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not { } ctx)
            return;

        try
        {
            var picker = new FileOpenPicker(ctx.OwnerWindowId);
            picker.FileTypeFilter.Add(".ttf");
            picker.FileTypeFilter.Add(".otf");
            picker.FileTypeFilter.Add(".ttc");

            PickFileResult? file = await picker.PickSingleFileAsync();
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || ctx.IsClosed() || !TrueTypeFontReader.IsSupportedFontFile(file.Path))
                return;

            Directory.CreateDirectory(AppPaths.FontsDirectory);
            string destPath = Path.Combine(AppPaths.FontsDirectory, Path.GetFileName(file.Path));
            if (!string.Equals(Path.GetFullPath(file.Path), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
                File.Copy(file.Path, destPath, overwrite: true);

            string family = TrueTypeFontReader.TryGetFamilyName(destPath)
                ?? Path.GetFileNameWithoutExtension(destPath);

            SetSubFontStatus(string.Empty);
            Preferences next = ctx.UpdatePref(p => p with { SubFont = family });
            SyncSubFontCombo(next.SubFont);
            ctx.NotifyFontsChanged();
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Failed to import custom subtitle font", ex);
        }
    }

    private void RemoveSubFont_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not { } ctx || SubFontCombo.SelectedItem is not ComboBoxItem { Content: string name })
            return;

        if (!_importedFontPaths.TryGetValue(name, out string? fontPath))
            return;

        try
        {
            string fullPath = Path.GetFullPath(fontPath);
            string fontsDir = Path.GetFullPath(AppPaths.FontsDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(fontsDir, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
                File.Delete(fullPath);

            SetSubFontStatus($"Removed \"{name}\". Reload the player to refresh loaded fonts.");
            Preferences next = ctx.UpdatePref(p => p with { SubFont = SettingsPageHelpers.Defaults.SubFont });
            SyncSubFontCombo(next.SubFont);
            ctx.NotifyFontsChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn(nameof(SettingsWindow), $"Could not remove custom font '{fontPath}'", ex);
            SetSubFontStatus($"\"{name}\" is currently in use. Reload or close Cero to remove it.");
        }
    }

    private void SetSubFontStatus(string message)
    {
        SubFontStatusText.Text = message;
        SubFontStatusText.Visibility = string.IsNullOrWhiteSpace(message)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void UpdateRemoveSubFontButton(string fontName) =>
        RemoveSubFontButton.IsEnabled = !string.IsNullOrWhiteSpace(fontName) && _importedFontPaths.ContainsKey(fontName);

    private void SubColorPreset_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not { } ctx || sender is not Button { Tag: string hex })
            return;

        Preferences next = ctx.UpdatePref(p => p with { SubColor = hex });
        ctx.RunSuppressed(() => SyncSubColorUi(next.SubColor));
    }

    private void SubColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_ctx is not { } ctx || ctx.IsLoading())
            return;

        Color c = args.NewColor;
        string hex = $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        ctx.UpdatePref(p => p with { SubColor = hex });
        UpdateSubColorDisplay(c, hex);
    }

    private void SyncSubColorUi(string hex)
    {
        Color color = ParseHexColor(hex);
        SubColorPicker.Color = color;
        UpdateSubColorDisplay(color, $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}");
    }

    private void UpdateSubColorDisplay(Color color, string argbHex)
    {
        SubColorSwatch.Background = new SolidColorBrush(color);
        SubColorLabel.Text = argbHex.ToUpperInvariant() switch
        {
            "#FFFFFFFF" => "White",
            "#FFFFE066" => "Warm yellow",
            "#FF80E5FF" => "Soft cyan",
            "#FFCCCCCC" => "Light gray",
            _ when color.A == 0xFF => $"#{color.R:X2}{color.G:X2}{color.B:X2}",
            _ => argbHex.ToUpperInvariant()
        };
    }

    private static Color ParseHexColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            string s = hex.Trim().TrimStart('#');
            if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
                return Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

            if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                return Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        return Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
    }

    private void SyncSubFontCombo(string font)
    {
        if (_ctx is not { } ctx)
            return;

        ctx.RunSuppressed(() =>
        {
            _importedFontPaths.Clear();
            // Remove previously injected items that no longer exist on disk (keep 4 built-in presets).
            string[] builtIns = ["Segoe UI", "Arial", "Calibri", "Consolas"];
            SubFontCombo.Items.Clear();
            foreach (string name in builtIns)
                SubFontCombo.Items.Add(new ComboBoxItem { Content = name });

            if (Directory.Exists(AppPaths.FontsDirectory))
            {
                foreach (string fontPath in Directory.EnumerateFiles(AppPaths.FontsDirectory))
                {
                    if (!TrueTypeFontReader.IsSupportedFontFile(fontPath))
                        continue;

                    string? customFamily = TrueTypeFontReader.TryGetFamilyName(fontPath);
                    if (string.IsNullOrWhiteSpace(customFamily))
                        continue;

                    _importedFontPaths[customFamily] = fontPath;
                    bool exists = SubFontCombo.Items.OfType<ComboBoxItem>()
                        .Any(i => string.Equals(i.Content as string, customFamily, StringComparison.OrdinalIgnoreCase));
                    if (!exists)
                        SubFontCombo.Items.Add(new ComboBoxItem { Content = customFamily });
                }
            }

            ComboBoxItem? match = SubFontCombo.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => string.Equals(i.Content as string, font, StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                match = new ComboBoxItem { Content = font };
                SubFontCombo.Items.Add(match);
            }

            SubFontCombo.SelectedItem = match;
            UpdateRemoveSubFontButton(match.Content as string ?? font);
        });
    }
}

