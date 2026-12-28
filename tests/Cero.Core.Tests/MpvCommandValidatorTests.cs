using Cero.Core.Playback;
using Cero.Core.Preferences;
using PreferencesModel = Cero.Core.Preferences.Preferences;

namespace Cero.Core.Tests;

public sealed class MpvCommandValidatorTests
{
    [Theory]
    [InlineData("add contrast 5")]
    [InlineData("cycle deband")]
    [InlineData("sub-seek 1")]
    [InlineData("set video-sync display-resample; set interpolation yes; set tscale oversample")]
    [InlineData("change-list glsl-shaders clr \"\"")]
    [InlineData("screenshot")]
    public void Validate_AllowsPlaybackAndRenderingCommands(string command)
    {
        Assert.True(MpvCommandValidator.Validate(command, out string error), error);
    }

    [Theory]
    [InlineData("quit")]
    [InlineData("run cmd.exe /c whoami")]
    [InlineData("cycle border")]
    [InlineData("set fullscreen yes")]
    [InlineData("show-text \"hi\"")]
    [InlineData("loadfile C:\\video.mkv")]
    [InlineData("stop")]
    [InlineData("screenshot-to-file C:\\shot.png")]
    [InlineData("change-list input-conf append foo.conf")]
    [InlineData("add contrast 5; quit")]
    public void Validate_BlocksUiLifecycleAndUnsafeCommands(string command)
    {
        Assert.False(MpvCommandValidator.Validate(command, out string error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void DefaultsAndMigration_SetSolidIconsAndBackfillCloseWindowShortcut()
    {
        var defaults = new PreferencesModel();
        Assert.Equal(IconStyleMode.Solid, defaults.IconStyle);
        Assert.Equal(new ShortcutKey("Ctrl+O"), defaults.ResolveKey(ShortcutAction.OpenFile));
        Assert.Equal(new ShortcutKey("188"), defaults.ResolveKey(ShortcutAction.FrameBack));
        Assert.Equal(new ShortcutKey("190"), defaults.ResolveKey(ShortcutAction.FrameForward));
        Assert.Equal(new ShortcutKey("Ctrl+W"), defaults.ResolveKey(ShortcutAction.CloseWindow));

        var legacy = new PreferencesModel
        {
            ShortcutsVersion = 3,
            Shortcuts = new Dictionary<string, ShortcutAction>
            {
                ["Space"] = ShortcutAction.PlayPause
            }
        };

        PreferencesModel migrated = legacy.Normalize();
        Assert.Equal(PreferencesModel.CurrentShortcutsVersion, migrated.ShortcutsVersion);
        Assert.Equal(new ShortcutKey("Ctrl+O"), migrated.ResolveKey(ShortcutAction.OpenFile));
        Assert.Equal(new ShortcutKey("188"), migrated.ResolveKey(ShortcutAction.FrameBack));
        Assert.Equal(new ShortcutKey("190"), migrated.ResolveKey(ShortcutAction.FrameForward));
        Assert.Equal(new ShortcutKey("Ctrl+W"), migrated.ResolveKey(ShortcutAction.CloseWindow));
    }
}

