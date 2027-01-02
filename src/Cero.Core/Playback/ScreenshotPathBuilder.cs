namespace Cero.Core.Playback;

public sealed record ScreenshotTarget(string FullPath, string FileName, string DisplayPath);

/// <summary>Builds collision-free screenshot paths named "yyyy-MM-dd HHmmss.{ext}" (defaults to Pictures\Cero).</summary>
public static class ScreenshotPathBuilder
{
    public const string DefaultDisplayFolder = @"Pictures\Cero";

    public static string GetDefaultDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Cero");

    public static ScreenshotTarget Build(
        string directory,
        DateTimeOffset timestamp,
        Func<string, bool>? fileExists = null,
        string extension = "png")
    {
        fileExists ??= File.Exists;
        string ext = string.IsNullOrWhiteSpace(extension) ? "png" : extension.Trim().TrimStart('.').ToLowerInvariant();

        string stem = timestamp.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        string fileName = $"{stem}.{ext}";
        string fullPath = Path.Combine(directory, fileName);

        int suffix = 2;
        while (fileExists(fullPath))
        {
            fileName = $"{stem} ({suffix}).{ext}";
            fullPath = Path.Combine(directory, fileName);
            suffix++;
        }

        string defaultDir = GetDefaultDirectory();
        string displayPath = string.Equals(
            Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(defaultDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase)
            ? $@"{DefaultDisplayFolder}\{fileName}"
            : Path.Combine(Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } folder ? folder : directory, fileName);

        return new ScreenshotTarget(fullPath, fileName, displayPath);
    }
}

