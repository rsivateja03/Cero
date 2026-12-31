using System.Diagnostics;
using Microsoft.Win32;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Native.Win32;

namespace Cero.Platform;

/// <summary>Single source of truth for OS identity, AUMID, mutex, and single-instance pipe names.</summary>
public static class AppIdentity
{
    public const string AppName = AppPaths.AppName;
    public const string AppUserModelId = $"{AppName}.MediaPlayer";
    public const string SingleInstanceMutexName = $@"Local\{AppName}_SingleInstance_Mutex";
    public static readonly string SingleInstancePipeName = $"{AppName}_SingleInstance_Pipe_{GetSessionId()}";

    private static int GetSessionId()
    {
        using Process self = Process.GetCurrentProcess();
        return self.SessionId;
    }

    /// <summary>Registers the process AUMID and HKCU shell metadata. Call before creating windows.</summary>
    public static void Register()
    {
        int hr = ShellNative.SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
        if (hr < 0)
            AppLog.Warn(LogLayer.Native, nameof(AppIdentity), $"SetCurrentProcessExplicitAppUserModelID returned HRESULT 0x{hr:X8}");

        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", $"{AppName}.ico");
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppUserModelId}");
            key?.SetValue("DisplayName", AppName);
            if (File.Exists(iconPath))
                key?.SetValue("IconUri", iconPath);
        }
        catch (Exception ex)
        {
            AppLog.Error(LogLayer.Platform, nameof(AppIdentity), "AUMID registry write failed", ex);
        }
    }
}

