using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Cero.Core.Preferences;

namespace Cero.App.Controls;

public enum AppIconId
{
    Play,
    Pause,
    Previous,
    Next,
    SeekBack,
    SeekForward,
    Audio,
    Subtitles,
    Chapters,
    Info,
    VolumeMute,
    VolumeLow,
    VolumeMed,
    VolumeHigh,
    Speed,
    Screenshot,
    Shaders,
    FullscreenEnter,
    FullscreenExit,
    Settings,
    Folder,
    Video,
    Add,
    Subtract,
    WindowMaximize,
    WindowRestore,
    WindowClose
}

/// <summary>Applies Microsoft Fluent UI System Icons (Regular = Outlined, Filled = Solid) from FluentIcons.xaml.</summary>
public static class AppIcons
{
    public static void Apply(ContentControl host, AppIconId icon, IconStyleMode style)
    {
        if (Application.Current?.Resources is ResourceDictionary resources &&
            resources.TryGetValue(GetKey(icon, style), out object value) &&
            value is DataTemplate template)
        {
            host.ContentTemplate = template;
        }
    }

    private static string GetKey(AppIconId icon, IconStyleMode style) =>
        style == IconStyleMode.Solid
            ? $"FluentIcon_{icon}_Solid"
            : $"FluentIcon_{icon}_Outlined";
}

