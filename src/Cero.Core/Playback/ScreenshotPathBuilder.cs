namespace Cero.Core.Playback;

public sealed record ScreenshotTarget(string FullPath, string FileName, string DisplayPath);

/// <summary>Builds collision-free screenshot paths in Pictures\Cero named "yyyy-MM-dd HHmmss.png".</summary>
public static class ScreenshotPathBuilder
{
    public static string GetDefaultDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Cero");

    public static ScreenshotTarget Build(
        string directory,
        DateTimeOffset timestamp,
        Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;

        string stem = timestamp.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        string fileName = $"{stem}.png";
        string fullPath = Path.Combine(directory, fileName);

        int suffix = 2;
        while (fileExists(fullPath))
        {
            fileName = $"{stem} ({suffix}).png";
            fullPath = Path.Combine(directory, fileName);
            suffix++;
        }

        return new ScreenshotTarget(fullPath, fileName, $@"Pictures\Cero\{fileName}");
    }
}

