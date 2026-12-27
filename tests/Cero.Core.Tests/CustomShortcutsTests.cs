using Cero.Core.Persistence;
using Cero.Core.Playback;
using Cero.Core.Preferences;
using PreferencesModel = Cero.Core.Preferences.Preferences;

namespace Cero.Core.Tests;

public sealed class CustomShortcutsTests : IDisposable
{
    private readonly string _tempDir;

    public CustomShortcutsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CeroCustomShortcuts_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void MpvCommandParser_SplitsQuotedEscapedAndChainedCommands()
    {
        var commands = MpvCommandParser.SplitCommands("cycle border; add contrast 5; show-text \"Hello \\\"world\\\"\" # comment");

        Assert.Equal(3, commands.Count);
        Assert.Equal(["cycle", "border"], commands[0]);
        Assert.Equal(["add", "contrast", "5"], commands[1]);
        Assert.Equal(["show-text", "Hello \"world\""], commands[2]);
        Assert.Empty(MpvCommandParser.SplitCommands("   # only a comment"));
        Assert.Empty(MpvCommandParser.SplitCommands(""));
    }

    [Fact]
    public void Normalize_DeduplicatesMovedActionsAndResolvesKeyClashesInFavorOfBuiltIn()
    {
        var raw = new PreferencesModel
        {
            CustomShortcutCards =
            [
                new ShortcutCard(
                    "c1",
                    "  Visual  ",
                    [ShortcutAction.Mute, ShortcutAction.Mute],
                    [
                        new CustomShortcut("s1", "Border", "cycle border", "F"), // clashes with built-in Fullscreen
                        new CustomShortcut("s2", "Contrast+", "add contrast 5", "Ctrl+Alt+C"),
                        new CustomShortcut("s3", "DupKey", "add brightness 5", "Ctrl+Alt+C"), // clashes with s2
                        new CustomShortcut("s4", "Empty", "   ", "B") // dropped
                    ]),
                new ShortcutCard(
                    "c1", // duplicate card ID
                    "",
                    [ShortcutAction.Mute, ShortcutAction.Fullscreen], // Mute already claimed by c1
                    [])
            ]
        };

        PreferencesModel normalized = raw.Normalize();
        Assert.Equal(2, normalized.CustomShortcutCards.Count);
        Assert.Equal("Visual", normalized.CustomShortcutCards[0].Title);
        Assert.Equal([ShortcutAction.Mute], normalized.CustomShortcutCards[0].BuiltInActions);
        Assert.NotEqual(normalized.CustomShortcutCards[0].Id, normalized.CustomShortcutCards[1].Id);
        Assert.Equal("Custom", normalized.CustomShortcutCards[1].Title);
        Assert.Equal([ShortcutAction.Fullscreen], normalized.CustomShortcutCards[1].BuiltInActions);

        var custom = normalized.CustomShortcutCards[0].CustomShortcuts;
        Assert.Equal(3, custom.Count);
        Assert.Null(custom[0].Key); // built-in F won
        Assert.Equal("Ctrl+Alt+C", custom[1].Key);
        Assert.Null(custom[2].Key); // s2 claimed Ctrl+Alt+C first
    }

    [Fact]
    public void BindBuiltInAndBindCustom_SupportSwapAndReplaceAcrossBoth()
    {
        var prefs = new PreferencesModel
        {
            CustomShortcutCards =
            [
                new ShortcutCard("c1", "Tweaks", [], [new CustomShortcut("s1", "Border", "cycle border", "B")])
            ]
        };

        // Swap built-in Mute (M) with custom Border (B)
        PreferencesModel swapped = prefs.BindBuiltIn(new ShortcutKey("B"), ShortcutAction.Mute, swap: true);
        Assert.Equal(new ShortcutKey("B"), swapped.ResolveKey(ShortcutAction.Mute));
        Assert.Equal(new ShortcutKey("M"), swapped.ResolveCustomKey("c1", "s1"));

        // Replace custom Border onto built-in Fullscreen (F) without swap -> Fullscreen unbound
        PreferencesModel replaced = swapped.BindCustom(new ShortcutKey("F"), "c1", "s1", swap: false);
        Assert.Equal(new ShortcutKey("F"), replaced.ResolveCustomKey("c1", "s1"));
        Assert.Null(replaced.ResolveKey(ShortcutAction.Fullscreen));

        // Move and return built-in action
        PreferencesModel moved = replaced.MoveBuiltInToCard(ShortcutAction.Mute, "c1");
        Assert.Contains(ShortcutAction.Mute, moved.CustomShortcutCards[0].BuiltInActions);
        PreferencesModel returned = moved.ReturnBuiltInToDefaultCard(ShortcutAction.Mute);
        Assert.DoesNotContain(ShortcutAction.Mute, returned.CustomShortcutCards[0].BuiltInActions);
    }

    [Fact]
    public void PreferencesStore_PersistsAndMergesCustomShortcutCards()
    {
        string settingsPath = Path.Combine(_tempDir, "settings.json");
        string backupPath = Path.Combine(_tempDir, "settings.bak");

        using var storeA = new PreferencesStore(settingsPath, backupPath);
        using var storeB = new PreferencesStore(settingsPath, backupPath);

        storeA.Update(p => p with { DefaultVolume = 60 });
        storeB.Update(p => p with
        {
            CustomShortcutCards =
            [
                new ShortcutCard("card1", "My Tools", [ShortcutAction.Screenshot], [new CustomShortcut("cmd1", "Cycle border", "cycle border", "B")])
            ]
        });

        storeA.Flush();
        storeB.Flush();

        using var verify = new PreferencesStore(settingsPath, backupPath);
        Assert.Equal(60, verify.Current.DefaultVolume);
        Assert.Single(verify.Current.CustomShortcutCards);
        Assert.Equal("My Tools", verify.Current.CustomShortcutCards[0].Title);
        Assert.Equal([ShortcutAction.Screenshot], verify.Current.CustomShortcutCards[0].BuiltInActions);
        Assert.Equal("cycle border", verify.Current.CustomShortcutCards[0].CustomShortcuts[0].Command);
        Assert.Equal("B", verify.Current.CustomShortcutCards[0].CustomShortcuts[0].Key);
    }

    [Fact]
    public void ToastTextSanitizer_StripsControlsAnsiAndCapsAt64Chars()
    {
        string raw = "  \u001b[31mHello\u001b[0m\u202E\r\n\t   world\u200B!  ";
        Assert.Equal("Hello world!", ToastTextSanitizer.Sanitize(raw));

        string longText = new string('A', 90);
        string sanitized = ToastTextSanitizer.Sanitize(longText);
        Assert.Equal(ToastTextSanitizer.MaxToastLength, sanitized.Length);
        Assert.EndsWith("…", sanitized);
    }

    [Fact]
    public void Normalize_SanitizesSubColorClampFieldsAndCustomToast()
    {
        var raw = new PreferencesModel
        {
            SubColor = "#ff6b6b",
            SubBlur = 99,
            SubShadowOffset = -2,
            EdgeBlurRadius = 2,
            CustomShortcutCards =
            [
                new ShortcutCard("c1", "Test", [],
                [
                    new CustomShortcut("s1", "Label", "cycle border", "B", ShowToast: true, ToastMessage: "  Line1\nLine2  " + new string('x', 80))
                ])
            ]
        };

        PreferencesModel normalized = raw.Normalize();
        Assert.Equal("#FFFF6B6B", normalized.SubColor);
        Assert.Equal(10.0, normalized.SubBlur);
        Assert.Equal(0.0, normalized.SubShadowOffset);
        Assert.Equal(5, normalized.EdgeBlurRadius);

        CustomShortcut item = normalized.CustomShortcutCards[0].CustomShortcuts[0];
        Assert.True(item.ShowToast);
        Assert.NotNull(item.ToastMessage);
        Assert.Equal(64, item.ToastMessage!.Length);
        Assert.DoesNotContain('\n', item.ToastMessage);
    }
}

