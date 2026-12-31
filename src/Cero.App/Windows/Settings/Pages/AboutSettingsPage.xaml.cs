using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Core.Preferences;

namespace Cero.App.Windows.Settings.Pages;

public sealed partial class AboutSettingsPage : UserControl, ISettingsPage
{
    private SettingsPageContext? _ctx;

    public AboutSettingsPage()
    {
        InitializeComponent();
    }

    internal void Initialize(SettingsPageContext ctx)
    {
        _ctx = ctx;
        AboutVersionCard.Description = $"Version {GetAppDisplayVersion()}";
    }

    public void Refresh(Preferences p) { }
    public void UpdateResetButtons(Preferences p) { }
    public void UpdateConditionalCards(Preferences p, bool animate) { }
    public void UpdateSliderLabels() { }

    private static string GetAppDisplayVersion()
    {
        Assembly assembly = typeof(AboutSettingsPage).Assembly;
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
        if (_ctx is not { } ctx || ctx.IsClosed() || !ctx.TryBeginDialog())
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
                XamlRoot = ctx.GetXamlRoot()
            };

            ContentDialogResult choice = await dialog.ShowAsync();
            if (choice != ContentDialogResult.Primary || ctx.IsClosed())
                return;

            Preferences next = ctx.Store.Update(p => new Preferences { ShaderPaths = p.ShaderPaths });
            ctx.RecordLocalSnapshot(next);
            ctx.RefreshAll(next);
            ctx.RebuildShortcuts();
            SetBackupStatus("All settings and shortcuts were reset to defaults.");
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Reset all settings failed", ex);
        }
        finally
        {
            ctx.EndDialog();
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

    private const string RepoUrl = "https://github.com/rsivateja03/Cero";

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

    private void OpenLicense_Click(object sender, RoutedEventArgs e) =>
        OpenBundledDocOrUrl("LICENSE", $"{RepoUrl}/blob/main/LICENSE");

    private void OpenThirdPartyNotices_Click(object sender, RoutedEventArgs e) =>
        OpenBundledDocOrUrl("THIRD_PARTY_NOTICES.md", $"{RepoUrl}/blob/main/THIRD_PARTY_NOTICES.md");

    private void OpenSourceRepo_Click(object sender, RoutedEventArgs e) =>
        OpenUrl(RepoUrl);

    private static void OpenBundledDocOrUrl(string fileName, string fallbackUrl)
    {
        string localPath = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(localPath))
        {
            try
            {
                using Process? _ = Process.Start(new ProcessStartInfo("notepad.exe", $"\"{localPath}\"") { UseShellExecute = true });
                return;
            }
            catch (Exception ex)
            {
                AppLog.Error(nameof(SettingsWindow), $"Failed to open {fileName}", ex);
            }
        }

        OpenUrl(fallbackUrl);
    }

    private static void OpenUrl(string url)
    {
        try
        {
            using Process? _ = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), $"Failed to open URL '{url}'", ex);
        }
    }

    private async void ExportSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not { } ctx || ctx.IsClosed() || !ctx.TryBeginDialog())
            return;

        try
        {
            var picker = new FileSavePicker(ctx.OwnerWindowId) { SuggestedFileName = $"Cero-Backup-{DateTime.Now:yyyy-MM-dd}" };
            picker.FileTypeChoices.Add("Cero backup", [BackupArchive.FileExtension]);

            PickFileResult? file = await picker.PickSaveFileAsync();
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || ctx.IsClosed())
                return;

            string appVersion = GetAppDisplayVersion();
            string settingsJson = ctx.Store.ExportJson();
            BackupArchive.Export(file.Path, settingsJson, AppPaths.ShadersDirectory, AppPaths.FontsDirectory, appVersion);
            if (ctx.IsClosed())
                return;

            SetBackupStatus($"Backup exported to {Path.GetFileName(file.Path)}.");
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Export failed", ex);
            if (!ctx.IsClosed())
                SetBackupStatus($"Export failed: {ex.Message}");
        }
        finally
        {
            ctx.EndDialog();
        }
    }

    private async void ImportSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not { } ctx || ctx.IsClosed() || !ctx.TryBeginDialog())
            return;

        try
        {
            var picker = new FileOpenPicker(ctx.OwnerWindowId);
            picker.FileTypeFilter.Add(BackupArchive.FileExtension);

            PickFileResult? file = await picker.PickSingleFileAsync();
            if (file is null || string.IsNullOrWhiteSpace(file.Path) || ctx.IsClosed())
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
                XamlRoot = ctx.GetXamlRoot()
            };

            ContentDialogResult choice = await dialog.ShowAsync();
            if (choice != ContentDialogResult.Primary || ctx.IsClosed())
                return;

            BackupImportResult result = BackupArchive.ImportMerge(preview, ctx.Store, AppPaths.ShadersDirectory, AppPaths.FontsDirectory);
            if (!result.Succeeded)
            {
                SetBackupStatus($"Import failed: {result.Error}");
                return;
            }

            if (result.FontsImported > 0)
                ctx.NotifyFontsChanged();

            ctx.RefreshAll(ctx.Store.Current);
            ctx.RebuildShortcuts();
            SetBackupStatus(
                $"Imported backup ({result.ShadersImported} shader(s), {result.FontsImported} font(s), {result.MissingSettingsDefaulted} defaulted, {result.DeprecatedSettingsIgnored} ignored).");
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Import failed", ex);
            if (!ctx.IsClosed())
                SetBackupStatus($"Import failed: {ex.Message}");
        }
        finally
        {
            ctx.EndDialog();
        }
    }

    private void SetBackupStatus(string message)
    {
        BackupStatusText.Text = message;
        BackupStatusText.Visibility = string.IsNullOrWhiteSpace(message)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }
}

