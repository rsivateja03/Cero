using Cero.Core.Preferences;
using PreferencesModel = Cero.Core.Preferences.Preferences;

namespace Cero.Core.Tests;

public sealed class ShortcutKeyTests
{
    [Fact]
    public void TryParse_NormalizesModifierAliasesAndDecomposes()
    {
        Assert.True(ShortcutKey.TryParse("control + menu + shift + s", out ShortcutKey key));
        Assert.Equal("Ctrl+Shift+Alt+s", key.Name);

        var (ctrl, shift, alt, token) = key.Decompose();
        Assert.True(ctrl);
        Assert.True(shift);
        Assert.True(alt);
        Assert.Equal("s", token);
    }

    [Fact]
    public void Create_FormatsModifiersInCanonicalOrder()
    {
        ShortcutKey key = ShortcutKey.Create("F", ctrl: true, shift: false, alt: true);
        Assert.Equal("Ctrl+Alt+F", key.Name);
        Assert.Throws<ArgumentException>(() => ShortcutKey.Create("bad key!"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Meta+A")]
    [InlineData("Ctrl+")]
    public void TryParse_RejectsInvalidChords(string raw)
    {
        Assert.False(ShortcutKey.TryParse(raw, out _));
    }

    [Fact]
    public void PreferencesDefaults_MatchCurrentProductDefaults()
    {
        var defaults = new PreferencesModel();

        Assert.False(defaults.BlurVideoEdges);
        Assert.False(defaults.FitWindowToVideo);
        Assert.Equal(SeekFeedbackMode.Controls, defaults.SeekFeedback);
        Assert.Equal(WheelGestureAction.Volume, defaults.MouseWheelAction);
        Assert.Equal(WheelGestureAction.Seek, defaults.HorizontalWheelAction);
        Assert.Equal(new ShortcutKey("P"), defaults.ResolveKey(ShortcutAction.TogglePlaylist));
        Assert.Equal(new ShortcutKey("Ctrl+O"), defaults.ResolveKey(ShortcutAction.OpenFile));
        Assert.Equal(new ShortcutKey("188"), defaults.ResolveKey(ShortcutAction.FrameBack));
        Assert.Equal(new ShortcutKey("190"), defaults.ResolveKey(ShortcutAction.FrameForward));
        Assert.False(defaults.PauseOnAudioDisconnect);

        Assert.False(defaults.ShowShadersButton);

        Assert.True(defaults.ShowCtxPlayPause);
        Assert.True(defaults.ShowCtxAudio);
        Assert.True(defaults.ShowCtxSubtitles);
        Assert.True(defaults.ShowCtxChapters);
        Assert.True(defaults.ShowCtxInfo);
        Assert.True(defaults.ShowCtxFullscreen);
        Assert.True(defaults.ShowCtxClose);

        Assert.False(defaults.ShowCtxSeek);
        Assert.False(defaults.ShowCtxPlaylist);
        Assert.False(defaults.ShowCtxAudioDevice);
        Assert.False(defaults.ShowCtxShaders);
        Assert.False(defaults.ShowCtxSpeed);
        Assert.False(defaults.ShowCtxScreenshot);
        Assert.False(defaults.ShowCtxAlwaysOnTop);
        Assert.False(defaults.ShowCtxShortcuts);
        Assert.False(defaults.ShowCtxOpenFile);
    }

    [Fact]
    public void ShortcutCatalog_CoversEveryShortcutActionExactlyOnce()
    {
        ShortcutAction[] allEnumActions = Enum.GetValues<ShortcutAction>();

        Assert.Equal(allEnumActions.Length, ShortcutCatalog.AllActions.Count);
        foreach (ShortcutAction action in allEnumActions)
            Assert.False(string.IsNullOrWhiteSpace(ShortcutCatalog.GetActionLabel(action)));

        var settingsActions = ShortcutCatalog.BuiltInCategories
            .SelectMany(c => c.Rows)
            .SelectMany(r => r.Secondary is { } sec ? [r.Primary, sec] : new[] { r.Primary })
            .ToArray();
        Assert.Equal(allEnumActions.Length, settingsActions.Length);
        Assert.Equal(allEnumActions.Length, settingsActions.Distinct().Count());

        var overlayActions = ShortcutCatalog.OverlaySections
            .SelectMany(s => s.Rows)
            .Select(r => r.Action)
            .ToArray();
        Assert.Equal(allEnumActions.Length, overlayActions.Length);
        Assert.Equal(allEnumActions.Length, overlayActions.Distinct().Count());
    }
}

