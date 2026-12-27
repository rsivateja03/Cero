using Cero.Core.Diagnostics;
using Cero.Core.Playback;

namespace Cero.Platform;

/// <summary>Scans a directory (top-level only) for supported video files sorted in natural Explorer order.</summary>
public static class FolderPlaylistScanner
{
    public static IReadOnlyList<string> ScanDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return [];

        var files = new List<string>();
        try
        {
            if (Directory.Exists(directory))
            {
                foreach (string candidate in Directory.EnumerateFiles(directory, "*.*", SearchOption.TopDirectoryOnly))
                {
                    if (MediaFileClassifier.IsVideo(candidate))
                        files.Add(candidate);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Warn(LogLayer.Platform, nameof(FolderPlaylistScanner), $"Could not scan folder '{directory}': {ex.Message}", ex);
            return [];
        }

        files.Sort((a, b) => NaturalFileSorter.Instance.Compare(Path.GetFileName(a), Path.GetFileName(b)));
        return files;
    }

    public static IReadOnlyList<string> ScanFolder(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return [];

        string? directory = null;
        try
        {
            directory = Path.GetDirectoryName(filePath);
        }
        catch (ArgumentException ex)
        {
            AppLog.Warn(LogLayer.Platform, nameof(FolderPlaylistScanner), $"Invalid file path '{filePath}': {ex.Message}", ex);
            return [filePath];
        }

        IReadOnlyList<string> files = string.IsNullOrEmpty(directory) ? [] : ScanDirectory(directory);
        return files.Count == 0 ? [filePath] : files;
    }
}

