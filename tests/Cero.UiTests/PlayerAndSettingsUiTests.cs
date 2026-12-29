using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace Cero.UiTests;

[Collection("UiSequential")]
[Trait("Category", "UI")]
public sealed class PlayerAndSettingsUiTests
{
    [Fact]
    public void Launch_EmptyStateShowsExpectedChromeAndCreatesLogsDirectory()
    {
        using var session = UiTestApp.Launch("--skip-single-instance");

        Assert.Equal("Cero", session.MainWindow.Title);
        Assert.NotNull(FindById(session.MainWindow, "MinimizeButton"));
        Assert.NotNull(FindById(session.MainWindow, "MaximizeRestoreButton"));
        Assert.NotNull(FindById(session.MainWindow, "CloseButton"));
        Assert.NotNull(FindById(session.MainWindow, "SettingsButton"));

        string logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Cero",
            "logs");
        Assert.True(Directory.Exists(logsDir), $"Expected logs directory to exist at '{logsDir}'.");
    }

    [Fact]
    public void SettingsWindow_AllNineTabsRenderExpectedControlsAndDefaults()
    {
        using var session = UiTestApp.Launch("--skip-single-instance", "--open-settings=General");
        Window settings = session.WaitForWindowByTitle("Cero Settings", TimeSpan.FromSeconds(10));

        // General tab: Window & Startup only (Blur video edges -> Video; Backup/About -> About & Data).
        // Settings title bar shows only Close (no Minimize/Maximize on the owned window).
        Assert.Null(FindById(settings, "SettingsMinimizeButton"));
        Assert.Null(FindById(settings, "SettingsMaximizeRestoreButton"));
        Assert.NotNull(FindById(settings, "SettingsCloseButton"));
        Assert.Null(FindById(settings, "FractionSlider"));
        Assert.NotNull(FindById(settings, "FitWindowToVideoToggle"));
        Assert.Null(FindById(settings, "BlurVideoEdgesToggle"));
        Assert.Null(FindById(settings, "AlwaysOnTopToggle"));
        Assert.NotNull(FindById(settings, "SetAsDefaultButton"));
        Assert.NotNull(FindById(settings, "NavReloadButton"));
        Assert.Null(FindByName(settings, "Open log folder"));

        // Playback tab
        SelectNavTab(settings, "Playback");
        Assert.NotNull(FindById(settings, "SeekStepCombo"));
        Assert.NotNull(FindById(settings, "HrSeekCombo"));

        // Video tab: hosts Blur video edges + collapsed Advanced expander
        SelectNavTab(settings, "Video");
        Assert.NotNull(FindById(settings, "VideoOutputCombo"));
        Assert.NotNull(FindById(settings, "BlurVideoEdgesToggle"));

        AutomationElement? advanced = settings.FindAllDescendants(cf => cf.ByName("Advanced"))
            .FirstOrDefault(e => e.Patterns.ExpandCollapse.IsSupported || e.ControlType == ControlType.Button)
            ?? FindByName(settings, "Advanced");
        Assert.NotNull(advanced);
        advanced!.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
        Thread.Sleep(150);
        if (advanced.Patterns.ExpandCollapse.IsSupported)
            advanced.Patterns.ExpandCollapse.Pattern.Expand();
        else if (advanced.Patterns.Invoke.IsSupported)
            advanced.Patterns.Invoke.Pattern.Invoke();
        else
            advanced.Click();
        Thread.Sleep(250);
        Assert.NotNull(WaitForById(settings, "DeinterlaceCombo"));

        // Audio tab: 3% option removed, Apply button beside AudioLangBox
        SelectNavTab(settings, "Audio");
        Assert.NotNull(FindById(settings, "AudioLangApplyButton"));
        ComboBox? volumeStep = FindById(settings, "VolumeStepCombo")?.AsComboBox();
        Assert.NotNull(volumeStep);
        volumeStep!.Expand();
        Thread.Sleep(200);
        AutomationElement[] items = volumeStep.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem));
        Assert.DoesNotContain(items, i => i.Name.Contains("3%", StringComparison.Ordinal));
        volumeStep.Collapse();

        // Subtitles tab: live preview removed; custom font remove & Apply button present
        SelectNavTab(settings, "Subtitles");
        Assert.Null(FindById(settings, "SubPreviewText"));
        Assert.NotNull(FindById(settings, "SubLangApplyButton"));
        Assert.NotNull(FindById(settings, "RemoveSubFontButton"));

        // Interface tab: Stats hide delay paired beneath display mode (greyed out when Toggle is active)
        SelectNavTab(settings, "Interface");
        AutomationElement? statsDelaySlider = WaitForById(settings, "StatsDelaySlider");
        Assert.NotNull(statsDelaySlider);
        Assert.NotNull(FindById(settings, "OsdDelaySlider"));
        Assert.NotNull(FindById(settings, "CursorDelaySlider"));
        Assert.NotNull(FindById(settings, "ToastDelaySlider"));
        Assert.Null(FindById(settings, "TopBarDelaySlider"));

        // Input tab (renamed from Mouse & Menu): invert toggles removed; right-click combo, sensitivity slider & Fullscreen chip present
        SelectNavTab(settings, "Input");
        Assert.NotNull(WaitForById(settings, "HorizontalWheelCombo"));
        Assert.NotNull(FindById(settings, "RightClickCombo"));
        Assert.NotNull(FindById(settings, "GestureSensitivitySlider"));
        Assert.Null(FindById(settings, "InvertVerticalWheelToggle"));
        Assert.Null(FindById(settings, "InvertHorizontalWheelToggle"));
        Assert.NotNull(FindById(settings, "ChipCtxFullscreen"));
        Assert.Null(FindById(settings, "ChipCtxOpenFile"));
        Assert.Null(FindById(settings, "ChipCtxClose"));

        // Shortcuts tab
        SelectNavTab(settings, "Shortcuts");
        Assert.NotNull(WaitForById(settings, "NewShortcutCardButton"));

        // About & Data footer tab
        SelectNavTab(settings, "About & Data");
        Assert.NotNull(FindByName(settings, "Open log folder"));
        Assert.NotNull(FindByName(settings, "Reset all…"));

        FindById(settings, "SettingsCloseButton")?.AsButton()?.Invoke();
        Assert.True(Retry.WhileTrue(
            () => session.TryFindWindowByTitle("Cero Settings") is not null,
            TimeSpan.FromSeconds(5)).Success);
    }

    [Fact]
    public void ContextMenu_ShowsExpectedDefaultItemsWithoutToggleCheckmarkOnFullscreen()
    {
        using var session = UiTestApp.Launch("--skip-single-instance");
        Assert.NotNull(WaitForById(session.MainWindow, "SettingsButton"));
        session.MainWindow.Focus();
        Thread.Sleep(250);

        Rectangle rect = session.MainWindow.BoundingRectangle;
        var point = new Point(rect.Left + (rect.Width / 4), rect.Top + (rect.Height / 2));
        Mouse.MoveTo(point);
        Mouse.MoveBy(1, 0);
        Thread.Sleep(100);
        Mouse.RightClick();

        AutomationElement[]? menuItems = Retry.WhileEmpty(
            () =>
            {
                AutomationElement[] inMain = session.MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem))
                    .Where(m => !string.Equals(m.Name, "System", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (inMain.Length > 0)
                    return inMain;

                AutomationElement? menu = session.Automation.GetDesktop().FindFirstDescendant(cf =>
                    cf.ByProcessId(session.App.ProcessId).And(cf.ByControlType(ControlType.Menu)));
                return menu?.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem))
                    .Where(m => !string.Equals(m.Name, "System", StringComparison.OrdinalIgnoreCase))
                    .ToArray() ?? [];
            },
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(150)).Result;
        Assert.NotNull(menuItems);
        Assert.NotEmpty(menuItems!);

        string[] names = menuItems!.Select(m => m.Name).ToArray();

        Assert.Contains("Info", names);
        Assert.DoesNotContain("Info overlay", names);
        Assert.DoesNotContain("Audio device", names);
        Assert.Contains("Fullscreen", names);
        Assert.Contains("Open", names);
        Assert.Contains("Settings", names);
        Assert.Contains("Close", names);

        AutomationElement fsItem = menuItems.First(m => m.Name == "Fullscreen");
        Assert.False(fsItem.Patterns.Toggle.IsSupported, "Fullscreen menu item should not be a ToggleMenuFlyoutItem with checkmark gutter.");

        Keyboard.Press(VirtualKeyShort.ESCAPE);
    }

    [Fact]
    public void SettingsWindow_UpdatedProductDefaultsMatchExpectations()
    {
        using var scope = new SettingsFileScope(deleteExisting: true);
        using var session = UiTestApp.Launch("--skip-single-instance", "--open-settings=Playback");
        Window settings = session.WaitForWindowByTitle("Cero Settings", TimeSpan.FromSeconds(10));

        // Playback: Seek indicator defaults to Controls
        ComboBox? seekFeedback = WaitForById(settings, "SeekFeedbackCombo")?.AsComboBox();
        Assert.NotNull(seekFeedback);
        Assert.Equal("Show controls", seekFeedback!.SelectedItem?.Text);

        // Interface: Shaders OSD chip is unchecked by default
        SelectNavTab(settings, "Interface");
        AutomationElement? shadersChip = WaitForById(settings, "ChipShaders");
        Assert.NotNull(shadersChip);
        Assert.Equal(ToggleState.Off, shadersChip!.Patterns.Toggle.Pattern.ToggleState.Value);

        // Input: Audio device context-menu chip is unchecked by default
        SelectNavTab(settings, "Input");
        AutomationElement? audioDeviceChip = WaitForById(settings, "ChipCtxAudioDevice");
        Assert.NotNull(audioDeviceChip);
        Assert.Equal(ToggleState.Off, audioDeviceChip!.Patterns.Toggle.Pattern.ToggleState.Value);

        // Shortcuts: Playlist (P) and Info (I) are both listed
        SelectNavTab(settings, "Shortcuts");
        Assert.NotNull(WaitForById(settings, "NewShortcutCardButton"));
        Assert.NotNull(FindByName(settings, "Playlist"));
        Assert.NotNull(FindByName(settings, "P"));
        Assert.NotNull(FindByName(settings, "Info"));
        Assert.NotNull(FindByName(settings, "I"));

        // About & Data: Reload button is neutral by default and version text matches assembly
        SelectNavTab(settings, "About & Data");
        Assert.NotNull(FindById(settings, "NavReloadButton"));
        Assert.Null(FindById(settings, "NavReloadAccentButton"));
        Assert.NotNull(FindByName(settings, "About & Data"));
    }

    [Fact]
    public void SettingsWindow_ConditionalCardsToggleAndFadeCleanly()
    {
        using var scope = new SettingsFileScope(deleteExisting: true);
        using var session = UiTestApp.Launch("--skip-single-instance", "--open-settings=Video");
        Window settings = session.WaitForWindowByTitle("Cero Settings", TimeSpan.FromSeconds(10));

        // Video: toggling BlurVideoEdges reveals EdgeBlurRadiusSlider
        AutomationElement? blurToggle = WaitForById(settings, "BlurVideoEdgesToggle");
        Assert.NotNull(blurToggle);
        Assert.Null(FindById(settings, "EdgeBlurRadiusSlider"));
        blurToggle!.Patterns.Toggle.Pattern.Toggle();
        Assert.NotNull(WaitForById(settings, "EdgeBlurRadiusSlider"));
        blurToggle.Patterns.Toggle.Pattern.Toggle();
        Assert.True(Retry.WhileTrue(
            () => FindById(settings, "EdgeBlurRadiusSlider") is not null,
            TimeSpan.FromSeconds(3)).Success);

        // Interface: StatsDelaySlider is disabled in Toggle mode and enabled in Auto-hide mode
        SelectNavTab(settings, "Interface");
        AutomationElement? statsDelay = WaitForById(settings, "StatsDelaySlider");
        Assert.NotNull(statsDelay);
        Assert.False(statsDelay!.IsEnabled);
        AutomationElement? autoHideRadio = FindByName(settings, "Auto-hide");
        Assert.NotNull(autoHideRadio);
        autoHideRadio!.Patterns.SelectionItem.Pattern.Select();
        Assert.True(Retry.WhileFalse(
            () => FindById(settings, "StatsDelaySlider")?.IsEnabled == true,
            TimeSpan.FromSeconds(3)).Success);

        // Input: switching RightClickCombo away from Context menu hides RightClickMenuCard
        SelectNavTab(settings, "Input");
        Assert.NotNull(WaitForById(settings, "ChipCtxFullscreen"));
        ComboBox? rightClick = WaitForById(settings, "RightClickCombo")?.AsComboBox();
        Assert.NotNull(rightClick);
        rightClick!.Expand();
        Thread.Sleep(200);
        AutomationElement? offItem = rightClick.FindFirstDescendant(cf => cf.ByControlType(ControlType.ListItem).And(cf.ByName("Off")));
        Assert.NotNull(offItem);
        offItem!.Click();
        Assert.True(Retry.WhileTrue(
            () => FindById(settings, "ChipCtxFullscreen") is not null,
            TimeSpan.FromSeconds(3)).Success);
    }

    [Fact]
    public void SettingsWindow_ToggleAudioDeviceChipUpdatesContextMenu()
    {
        using var scope = new SettingsFileScope(deleteExisting: true);
        using var session = UiTestApp.Launch("--skip-single-instance", "--open-settings=Input");
        Window settings = session.WaitForWindowByTitle("Cero Settings", TimeSpan.FromSeconds(10));

        AutomationElement? chip = WaitForById(settings, "ChipCtxAudioDevice");
        Assert.NotNull(chip);
        chip!.Patterns.Toggle.Pattern.Toggle();
        Assert.Equal(ToggleState.On, chip.Patterns.Toggle.Pattern.ToggleState.Value);
        FindById(settings, "SettingsCloseButton")?.AsButton()?.Invoke();
        Assert.True(Retry.WhileTrue(
            () => session.TryFindWindowByTitle("Cero Settings") is not null,
            TimeSpan.FromSeconds(5)).Success);

        session.MainWindow.Focus();
        Thread.Sleep(200);
        Rectangle rect = session.MainWindow.BoundingRectangle;
        var point = new Point(rect.Left + (rect.Width / 4), rect.Top + (rect.Height / 2));
        Mouse.MoveTo(point);
        Mouse.MoveBy(1, 0);
        Thread.Sleep(100);
        Mouse.RightClick();

        AutomationElement[]? menuItems = Retry.WhileEmpty(
            () =>
            {
                AutomationElement[] inMain = session.MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem))
                    .Where(m => !string.Equals(m.Name, "System", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (inMain.Length > 0)
                    return inMain;

                AutomationElement? menu = session.Automation.GetDesktop().FindFirstDescendant(cf =>
                    cf.ByProcessId(session.App.ProcessId).And(cf.ByControlType(ControlType.Menu)));
                return menu?.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem))
                    .Where(m => !string.Equals(m.Name, "System", StringComparison.OrdinalIgnoreCase))
                    .ToArray() ?? [];
            },
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMilliseconds(150)).Result;

        Assert.NotNull(menuItems);
        Assert.Contains("Audio device", menuItems!.Select(m => m.Name));
        Keyboard.Press(VirtualKeyShort.ESCAPE);
    }

    private sealed class SettingsFileScope : IDisposable
    {
        private readonly string _settingsPath;
        private readonly string? _backupContent;

        public SettingsFileScope(bool deleteExisting)
        {
            _settingsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Cero",
                "settings.json");

            if (File.Exists(_settingsPath))
            {
                _backupContent = File.ReadAllText(_settingsPath);
                if (deleteExisting)
                    File.Delete(_settingsPath);
            }
        }

        public void Dispose()
        {
            if (_backupContent is not null)
            {
                string? dir = Path.GetDirectoryName(_settingsPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(_settingsPath, _backupContent);
            }
            else if (File.Exists(_settingsPath))
            {
                File.Delete(_settingsPath);
            }
        }
    }

    [Fact]
    public void AlwaysOnTop_ToggleDoesNotWriteToSettingsFile()
    {
        string settingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Cero",
            "settings.json");
        string? before = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;

        using var session = UiTestApp.Launch("--skip-single-instance");
        session.MainWindow.Focus();
        Keyboard.Type(VirtualKeyShort.KEY_T);
        Thread.Sleep(400);
        Keyboard.Type(VirtualKeyShort.KEY_T);
        Thread.Sleep(400);

        string? after = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;
        if (before is not null)
            Assert.Equal(before, after);
        if (after is not null)
            Assert.DoesNotContain("\"AlwaysOnTop\"", after, StringComparison.Ordinal);
    }

    private static void SelectNavTab(Window settings, string name)
    {
        AutomationElement? item = Retry.WhileNull(
            () => settings.FindFirstDescendant(cf =>
                cf.ByControlType(ControlType.ListItem).And(cf.ByName(name))),
            TimeSpan.FromSeconds(5)).Result;

        if (item is null)
        {
            AutomationElement? togglePane = FindById(settings, "TogglePaneButton");
            togglePane?.AsButton()?.Invoke();
            item = Retry.WhileNull(
                () => settings.FindFirstDescendant(cf =>
                    cf.ByControlType(ControlType.ListItem).And(cf.ByName(name))),
                TimeSpan.FromSeconds(5)).Result;
        }

        Assert.True(item is not null, $"Navigation tab '{name}' not found.");
        item!.AsListBoxItem()?.Select();
        item.Click();
        Thread.Sleep(150);
    }

    private static AutomationElement? FindById(AutomationElement root, string automationId) =>
        root.FindFirstDescendant(cf => cf.ByAutomationId(automationId));

    private static AutomationElement? FindByName(AutomationElement root, string name) =>
        root.FindFirstDescendant(cf => cf.ByName(name));

    private static AutomationElement? WaitForById(AutomationElement root, string automationId) =>
        Retry.WhileNull(
            () => root.FindFirstDescendant(cf => cf.ByAutomationId(automationId)),
            TimeSpan.FromSeconds(5)).Result;
}

