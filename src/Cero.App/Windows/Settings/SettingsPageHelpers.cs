using System.Globalization;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace Cero.App.Windows.Settings;

internal readonly record struct BoolChipBinding(
    ToggleButton Chip,
    Func<Preferences, bool> Getter,
    Func<Preferences, bool, Preferences> Setter);

internal sealed record ResettableSetting(
    Button ResetButton,
    Func<Preferences, bool> IsDefault,
    Func<Preferences, Preferences> ResetTransform);

/// <summary>Shared host context passed by <see cref="SettingsWindow"/> to every tab page.</summary>
internal sealed class SettingsPageContext
{
    public required PreferencesStore Store { get; init; }
    public required ResumeStore ResumeStore { get; init; }
    public required Microsoft.UI.WindowId OwnerWindowId { get; init; }
    public required Microsoft.UI.Dispatching.DispatcherQueue Dispatcher { get; init; }
    public required Func<XamlRoot?> GetXamlRoot { get; init; }
    public required Func<bool> IsClosed { get; init; }
    public required Func<bool> HasRefreshedOnce { get; init; }
    public required Func<bool> IsLoading { get; init; }
    public required Action<bool> SetLoading { get; init; }
    public required Func<Func<Preferences, Preferences>, Preferences> UpdatePref { get; init; }
    public required Action<Preferences> RefreshAll { get; init; }
    public required Action<Preferences> UpdateResetButtons { get; init; }
    public required Action<UIElement, bool, bool> SetFadeVisible { get; init; }
    public required Action FocusNav { get; init; }
    public required Func<IReadOnlyList<AudioDeviceItem>> GetAudioDevices { get; init; }
    public required Action NotifyFontsChanged { get; init; }
    public required Action RebuildShortcuts { get; init; }
    public required Action<Preferences> RecordLocalSnapshot { get; init; }
    private bool _isDialogOpen;

    public bool TryBeginDialog()
    {
        if (_isDialogOpen)
            return false;

        _isDialogOpen = true;
        return true;
    }

    public void EndDialog() => _isDialogOpen = false;

    public void RunSuppressed(Action action)
    {
        bool prev = IsLoading();
        SetLoading(true);
        try
        {
            action();
        }
        finally
        {
            SetLoading(prev);
        }
    }
}

/// <summary>Per-page registration list for reset buttons and slider value labels.</summary>
internal sealed class SettingsPageControls
{
    private static readonly Preferences Defaults = new();
    private readonly List<ResettableSetting> _resettables = [];
    private readonly List<Action> _sliderLabels = [];

    public void WireSlider(
        SettingsPageContext ctx,
        Slider slider,
        TextBlock label,
        Func<double, string> format,
        Func<Preferences, double, Preferences> transform)
    {
        _sliderLabels.Add(() => label.Text = format(slider.Value));
        slider.ValueChanged += (_, _) =>
        {
            label.Text = format(slider.Value);
            ctx.UpdatePref(p => transform(p, slider.Value));
        };
    }

    public void AddSliderLabel(Action updateLabel) => _sliderLabels.Add(updateLabel);

    public void UpdateSliderLabels()
    {
        foreach (Action updateLabel in _sliderLabels)
            updateLabel();
    }

    public void TrackReset(
        Button resetButton,
        Func<Preferences, bool> isDefault,
        Func<Preferences, Preferences> resetTransform)
    {
        _resettables.Add(new ResettableSetting(resetButton, isDefault, resetTransform));
    }

    public void TrackResetChips(Button resetButton, BoolChipBinding[] bindings)
    {
        TrackReset(
            resetButton,
            p =>
            {
                foreach (BoolChipBinding binding in bindings)
                {
                    if (binding.Getter(p) != binding.Getter(Defaults))
                        return false;
                }
                return true;
            },
            p =>
            {
                Preferences updated = p;
                foreach (BoolChipBinding binding in bindings)
                    updated = binding.Setter(updated, binding.Getter(Defaults));
                return updated;
            });
    }

    public void UpdateResetButtons(Preferences p)
    {
        foreach (ResettableSetting setting in _resettables)
            setting.ResetButton.IsEnabled = !setting.IsDefault(p);
    }

    public void HandleResetClick(object sender, SettingsPageContext ctx)
    {
        ResettableSetting? setting = _resettables.FirstOrDefault(s => ReferenceEquals(s.ResetButton, sender));
        if (setting is null)
            return;

        Preferences next = ctx.Store.Update(setting.ResetTransform);
        ctx.RefreshAll(next);
    }
}

/// <summary>Shared stateless helpers for Settings pages, shortcut board builders, and dialogs.</summary>
internal static class SettingsPageHelpers
{
    public static Preferences Defaults { get; } = new();

    public static void WireChips(SettingsPageContext ctx, BoolChipBinding[] bindings)
    {
        foreach (BoolChipBinding binding in bindings)
        {
            BoolChipBinding current = binding;
            current.Chip.Click += (_, _) => ctx.UpdatePref(p => current.Setter(p, current.Chip.IsChecked == true));
        }
    }

    public static void WireLanguageTextBox(
        SettingsPageContext ctx,
        TextBox box,
        Button applyButton,
        FontIcon errorGlyph,
        Func<Preferences, string> getSaved,
        Func<Preferences, string, Preferences> withValue,
        Action<Preferences>? onCommitted = null)
    {
        void Commit()
        {
            IsoLanguageValidationResult result = IsoLanguageValidator.ValidateList(box.Text);
            if (!result.IsValid)
            {
                ShowLangErrorGlyph(errorGlyph, result);
                applyButton.IsEnabled = true;
                box.Focus(FocusState.Programmatic);
                return;
            }

            errorGlyph.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(errorGlyph, null);
            Preferences updated = ctx.UpdatePref(p => withValue(p, result.NormalizedValue));
            onCommitted?.Invoke(updated);

            ctx.RunSuppressed(() => box.Text = result.NormalizedValue);
            applyButton.IsEnabled = false;
            ctx.FocusNav();
        }

        box.TextChanged += (_, _) =>
        {
            if (ctx.IsLoading())
                return;

            string saved = getSaved(ctx.Store.Current);
            bool isDirty = !string.Equals(box.Text.Trim(), saved, StringComparison.Ordinal);
            applyButton.IsEnabled = isDirty;
            errorGlyph.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(errorGlyph, null);
        };

        applyButton.Click += (_, _) => Commit();

        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                Commit();
            }
            else if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                ctx.RunSuppressed(() => box.Text = getSaved(ctx.Store.Current));
                errorGlyph.Visibility = Visibility.Collapsed;
                ToolTipService.SetToolTip(errorGlyph, null);
                applyButton.IsEnabled = false;
                ctx.FocusNav();
            }
        };
    }

    public static void ShowLangErrorGlyph(FontIcon glyph, IsoLanguageValidationResult result)
    {
        glyph.Glyph = "\uE7BA";
        glyph.Foreground = Application.Current?.Resources?["SystemFillColorCriticalBrush"] as Brush
            ?? new SolidColorBrush(Color.FromArgb(0xFF, 0xC4, 0x2B, 0x1C));
        ToolTipService.SetToolTip(glyph, $"Invalid ISO code(s): {string.Join(", ", result.InvalidTokens)}");
        glyph.Visibility = Visibility.Visible;
    }

    public static string LabelFor(ShortcutAction action) => ShortcutCatalog.GetActionLabel(action);

    public static bool IsModifierKey(VirtualKey key) =>
        key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
            or VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
            or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
            or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    public static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    public static void SelectTag(ComboBox combo, string tag) =>
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase));

    public static bool TryGetString(ComboBox combo, out string value)
    {
        value = string.Empty;
        if (combo.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            value = tag;
            return true;
        }

        return false;
    }

    public static bool TryGetInt(ComboBox combo, out int value)
    {
        value = 0;
        return TryGetString(combo, out string tag) &&
               int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    public static bool TryGetEnum<T>(ComboBox combo, out T value) where T : struct, Enum
    {
        value = default;
        return TryGetString(combo, out string tag) && Enum.TryParse(tag, out value);
    }

    public static Style? GetStyle(string key) =>
        Application.Current?.Resources is ResourceDictionary resources &&
        resources.TryGetValue(key, out object value) &&
        value is Style style
            ? style
            : null;
}

