using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Preferences;
using Cero.Platform;

namespace Cero.App.Windows;

/// <summary>Backup/restore, reset all, diagnostics folders, and multi-window reload controls for SettingsWindow.</summary>
public sealed partial class SettingsWindow
{
    private static string GetAppDisplayVersion()
    {
        Assembly assembly = typeof(SettingsWindow).Assembly;
        string? info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            int plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }

    private async void ResetAllSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed)
            return;

        try
        {
            var dialog = new ContentDialog
            {
                Title = "Reset all settings?",
                Content = "This restores all preferences, shortcuts, and custom shortcut cards to their defaults.\n\nImported shader and font files on disk will be kept, though auto-apply defaults will be cleared.",
                PrimaryButtonText = "Reset all",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot
            };

            ContentDialogResult choice = await dialog.ShowAsync();
            if (choice != ContentDialogResult.Primary || _isClosed)
                return;

            Preferences next = _store.Update(p => new Preferences { ShaderPaths = p.ShaderPaths });
            _lastLocalSnapshot = next;
            Refresh(next);
            BuildShortcutRows();
            SetBackupStatus("All settings and shortcuts were reset to defaults.");
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Reset all settings failed", ex);
        }
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataFolder);
            using Process? _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataFolder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Failed to open data folder", ex);
        }
    }

    private void OpenLogFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AppLog.EnsureLogsDirectory();
            using Process? _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.LogsDirectory}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Failed to open log folder", ex);
        }
    }

    private async void ExportSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker(AppWindow.Id) { SuggestedFileName = $"Cero-Backup-{DateTime.Now:yyyy-MM-dd}" };
            picker.FileTypeChoices.Add("Cero backup", [BackupArchive.FileExtension]);

            PickFileResult? file = await picker.PickSaveFileAsync();
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || _isClosed)
                return;

            string appVersion = GetAppDisplayVersion();
            string settingsJson = _store.ExportJson();
            BackupArchive.Export(file.Path, settingsJson, AppPaths.ShadersDirectory, AppPaths.FontsDirectory, appVersion);
            if (_isClosed)
                return;

            SetBackupStatus($"Backup exported to {Path.GetFileName(file.Path)}.");
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Export failed", ex);
            SetBackupStatus($"Export failed: {ex.Message}");
        }
    }

    private async void ImportSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker(AppWindow.Id);
            picker.FileTypeFilter.Add(BackupArchive.FileExtension);

            PickFileResult? file = await picker.PickSingleFileAsync();
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || _isClosed)
                return;

            if (!BackupArchive.TryInspect(file.Path, out BackupPreview? preview, out string error) || preview is null)
            {
                SetBackupStatus(error);
                return;
            }

            var summary = new List<string>
            {
                $"App version: {preview.Manifest?.AppVersion ?? "Unknown"}",
                $"Created: {(preview.Manifest is { } m ? m.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "Unknown")}",
                $"Shaders to merge: {preview.ShaderFileNames.Count}",
                $"Fonts to merge: {preview.FontFileNames.Count}"
            };

            if (preview.MissingSettingKeys.Count > 0)
            {
                string sample = string.Join(", ", preview.MissingSettingKeys.Take(6));
                string extra = preview.MissingSettingKeys.Count > 6 ? $" (+{preview.MissingSettingKeys.Count - 6} more)" : string.Empty;
                summary.Add($"Missing settings (defaults will be used): {sample}{extra}");
            }

            if (preview.DeprecatedSettingKeys.Count > 0)
                summary.Add($"Deprecated/unknown settings (will be ignored): {string.Join(", ", preview.DeprecatedSettingKeys)}");

            if (preview.MissingReferencedShaders.Count > 0)
                summary.Add($"Referenced shaders missing from backup: {string.Join(", ", preview.MissingReferencedShaders)}");

            summary.Add("\nExisting shaders and fonts will be kept; matching filenames will be overwritten.");

            var dialog = new ContentDialog
            {
                Title = "Import backup?",
                Content = string.Join("\n", summary),
                PrimaryButtonText = "Import & merge",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = Content.XamlRoot
            };

            ContentDialogResult choice = await dialog.ShowAsync();
            if (choice != ContentDialogResult.Primary || _isClosed)
                return;

            BackupImportResult result = BackupArchive.ImportMerge(preview, _store, AppPaths.ShadersDirectory, AppPaths.FontsDirectory);
            if (!result.Succeeded)
            {
                SetBackupStatus($"Import failed: {result.Error}");
                return;
            }

            if (result.FontsImported > 0)
                _lastFontChangeUtcTicks = DateTime.UtcNow.Ticks;

            Refresh(_store.Current);
            BuildShortcutRows();
            SetBackupStatus(
                $"Imported backup ({result.ShadersImported} shader(s), {result.FontsImported} font(s), {result.MissingSettingsDefaulted} defaulted, {result.DeprecatedSettingsIgnored} ignored).");
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Import failed", ex);
            SetBackupStatus($"Import failed: {ex.Message}");
        }
    }

    private void SetBackupStatus(string message)
    {
        BackupStatusText.Text = message;
        BackupStatusText.Visibility = string.IsNullOrWhiteSpace(message)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private async void ReloadPlayer_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed || _confirmingReload)
            return;

        bool onlyOutdated = ReferenceEquals(sender, NavReloadAccentButton);
        IReadOnlyList<PlayerStatus> players = await Task.Run(_getPlayerStatuses);
        if (_isClosed || players.Count == 0)
            return;

        _cachedPlayerStatuses = players;

        Preferences prefs = _store.Current;
        int[] targetPids = onlyOutdated
            ? GetOutdatedPids(players, prefs)
            : players.Select(pl => pl.Pid).ToArray();

        if (targetPids.Length == 0)
            return;

        if (players.Count <= 1)
        {
            TriggerReload(targetPids);
            return;
        }

        _confirmingReload = true;
        try
        {
            string message = onlyOutdated
                ? $"{targetPids.Length} of {players.Count} open Cero windows need a reload to apply your changes. Reload them at their current timestamps and pause states?"
                : $"{players.Count} Cero windows are currently open. Reload all windows at their current timestamps and pause states?";

            var dialog = new ContentDialog
            {
                Title = "Reload Cero",
                Content = message,
                PrimaryButtonText = onlyOutdated ? "Reload outdated" : "Reload all",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = Content.XamlRoot
            };

            ContentDialogResult result = await dialog.ShowAsync();
            if (_isClosed || result != ContentDialogResult.Primary)
                return;

            TriggerReload(targetPids);
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Reload confirmation dialog failed", ex);
        }
        finally
        {
            _confirmingReload = false;
        }
    }

    private void TriggerReload(IReadOnlyList<int> targetPids)
    {
        _store.Flush();
        _resumeStore.Flush();
        _requestReloadPids(targetPids);
        ScheduleStatusRefresh();
    }

    private void ScheduleStatusRefresh()
    {
        if (_statusRefreshTimer is not null)
            _statusRefreshTimer.Stop();

        _statusRefreshTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _statusRefreshTimer.Tick -= OnStatusRefreshTick;
        _statusRefreshTimer.Tick += OnStatusRefreshTick;
        _statusRefreshTimer.Start();
    }

    private void OnStatusRefreshTick(object? sender, object e)
    {
        if (_statusRefreshTimer is not null)
            _statusRefreshTimer.Stop();

        if (!_isClosed)
            RefreshRestartIndicatorsAsync(_store.Current);
    }

    private int[] GetOutdatedPids(IReadOnlyList<PlayerStatus> players, Preferences p)
    {
        return players
            .Where(pl =>
                pl.VideoOutput != p.VideoOutput ||
                pl.VideoProfile != p.VideoProfile ||
                (_lastFontChangeUtcTicks > 0 && pl.StartedUtcTicks < _lastFontChangeUtcTicks))
            .Select(pl => pl.Pid)
            .ToArray();
    }
}

