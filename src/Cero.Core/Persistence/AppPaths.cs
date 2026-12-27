namespace Cero.Core.Persistence;

/// <summary>Single source of truth for where Cero stores user data and logs.</summary>
public static class AppPaths
{
    public const string AppName = "Cero";

    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        AppName);

    public static string LogsDirectory => Path.Combine(DataFolder, "logs");

    public static string SettingsFile => Path.Combine(DataFolder, "settings.json");
    public static string SettingsBackupFile => Path.Combine(DataFolder, "settings.bak.json");
    public static string ResumeFile => Path.Combine(DataFolder, "resume.json");
    public static string ResumeBackupFile => Path.Combine(DataFolder, "resume.bak.json");
    public static string LogFile => Path.Combine(LogsDirectory, "app.log");
    public static string PreviousLogFile => Path.Combine(LogsDirectory, "app.prev.log");
    public static string FontsDirectory => Path.Combine(DataFolder, "fonts");
    public static string ShadersDirectory => Path.Combine(DataFolder, "shaders");
    public static string ShaderCacheDirectory => Path.Combine(DataFolder, "cache", "shaders");
}
