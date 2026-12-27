using Microsoft.Win32;
using Cero.Core.Diagnostics;

namespace Cero.Platform;

/// <summary>Reads Windows Precision Touchpad scroll direction so gestures match mouse-wheel direction.</summary>
public static class TouchpadSettings
{
    private const string PrecisionTouchPadKeyPath = @"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad";

    public static (bool IsNaturalVertical, bool IsNaturalHorizontal) GetNaturalScrollFlags()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PrecisionTouchPadKeyPath, writable: false);
            if (key is null)
                return (true, true);

            // Windows stores ScrollDirection = 0 for natural ("down motion scrolls up", default) and 1 for traditional.
            bool naturalVertical = ReadDirectionAsNatural(key, "ScrollDirection", fallback: true);
            bool naturalHorizontal = ReadDirectionAsNatural(key, "HScrollDirection", fallback: naturalVertical);
            return (naturalVertical, naturalHorizontal);
        }
        catch (Exception ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(TouchpadSettings), "Could not read Precision Touchpad scroll direction", ex);
            return (true, true);
        }
    }

    private static bool ReadDirectionAsNatural(RegistryKey key, string valueName, bool fallback)
    {
        object? raw = key.GetValue(valueName);
        if (raw is int intVal)
            return intVal == 0;

        return fallback;
    }
}

