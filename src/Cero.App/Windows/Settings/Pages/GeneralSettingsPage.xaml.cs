using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using Cero.Core.Diagnostics;
using Cero.Core.Preferences;
using Cero.Platform;

namespace Cero.App.Windows.Settings.Pages;

public sealed partial class GeneralSettingsPage : UserControl, ISettingsPage
{
    private readonly SettingsPageControls _controls = new();
    private SettingsPageContext? _ctx;
    private bool _confirmingSingleInstance;

    public GeneralSettingsPage()
    {
        InitializeComponent();
    }

    internal void Initialize(SettingsPageContext ctx)
    {
        _ctx = ctx;

        InstanceModeRadios.SelectionChanged += InstanceModeRadios_SelectionChanged;
        FitWindowToVideoToggle.Toggled += (_, _) =>
        {
            Preferences updated = ctx.UpdatePref(p => p with { FitWindowToVideo = FitWindowToVideoToggle.IsOn });
            UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
        };
        RememberWindowPosToggle.Toggled += (_, _) =>
            ctx.UpdatePref(p => p with { RememberWindowPosition = RememberWindowPosToggle.IsOn });

        Preferences defaults = SettingsPageHelpers.Defaults;
        _controls.TrackReset(InstanceModeReset, p => p.SingleInstance == defaults.SingleInstance,
            p => p with { SingleInstance = defaults.SingleInstance });
        _controls.TrackReset(FitWindowToVideoReset, p => p.FitWindowToVideo == defaults.FitWindowToVideo,
            p => p with { FitWindowToVideo = defaults.FitWindowToVideo });
        _controls.TrackReset(RememberWindowPosReset, p => p.RememberWindowPosition == defaults.RememberWindowPosition,
            p => p with { RememberWindowPosition = defaults.RememberWindowPosition });
    }

    public void Refresh(Preferences p)
    {
        InstanceModeRadios.SelectedIndex = p.SingleInstance ? 1 : 0;
        FitWindowToVideoToggle.IsOn = p.FitWindowToVideo;
        RememberWindowPosToggle.IsOn = p.RememberWindowPosition;
    }

    public void UpdateResetButtons(Preferences p) => _controls.UpdateResetButtons(p);

    public void UpdateConditionalCards(Preferences p, bool animate)
    {
        if (_ctx is null)
            return;

        _ctx.SetFadeVisible(NewWindowCard, !p.SingleInstance, animate);
        _ctx.SetFadeVisible(FitWindowToVideoNotice, p.FitWindowToVideo, animate);
    }

    public void UpdateSliderLabels() => _controls.UpdateSliderLabels();

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not null)
            _controls.HandleResetClick(sender, _ctx);
    }

    private async void InstanceModeRadios_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ctx is not { } ctx || ctx.IsLoading() || ctx.IsClosed() || _confirmingSingleInstance)
            return;

        bool wantsSingle = InstanceModeRadios.SelectedIndex == 1;
        if (!wantsSingle)
        {
            Preferences updated = ctx.UpdatePref(p => p with { SingleInstance = false });
            UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
            return;
        }

        if (ctx.Store.Current.SingleInstance || ReloadGate.CountRunningInstances() <= 1)
        {
            Preferences updated = ctx.UpdatePref(p => p with { SingleInstance = true });
            UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
            return;
        }

        if (!ctx.TryBeginDialog())
        {
            ctx.RunSuppressed(() => InstanceModeRadios.SelectedIndex = 0);
            return;
        }

        _confirmingSingleInstance = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = "Multiple Cero windows are open",
                Content = "Existing windows will stay open. The next video you open will become the single-instance host, and any launches after that will open inside it.\n\nClose the extra windows whenever you're ready for full single-instance behavior.",
                PrimaryButtonText = "Switch to single",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = ctx.GetXamlRoot()
            };

            ContentDialogResult result = await dialog.ShowAsync();
            if (ctx.IsClosed())
                return;

            if (result == ContentDialogResult.Primary)
            {
                Preferences updated = ctx.UpdatePref(p => p with { SingleInstance = true });
                UpdateConditionalCards(updated, ctx.HasRefreshedOnce());
            }
            else
            {
                ctx.RunSuppressed(() => InstanceModeRadios.SelectedIndex = 0);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Single-instance confirmation dialog failed", ex);
            if (!ctx.IsClosed())
                ctx.RunSuppressed(() => InstanceModeRadios.SelectedIndex = 0);
        }
        finally
        {
            _confirmingSingleInstance = false;
            ctx.EndDialog();
        }
    }

    private void OpenNewWindow_Click(object sender, RoutedEventArgs e)
    {
        if (_ctx is not { } ctx)
            return;

        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return;

            // Ensure the newly spawned process reads SingleInstance=false even right after toggling.
            ctx.Store.Flush();

            using Process? started = Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false
            });
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), "Failed to open new Cero window", ex);
        }
    }

    private void SetAsDefault_Click(object sender, RoutedEventArgs e)
    {
        bool isRegistered = false;
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"Software\RegisteredApplications");
            isRegistered = key?.GetValue("Cero") is not null;
        }
        catch (Exception ex)
        {
            AppLog.Warn(nameof(SettingsWindow), "Could not query RegisteredApplications for Cero", ex);
        }

        string uri = isRegistered
            ? "ms-settings:defaultapps?registeredAppMachine=Cero"
            : "ms-settings:defaultapps";

        try
        {
            using Process? _ = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error(nameof(SettingsWindow), $"Failed to open Windows Default apps ({uri})", ex);
        }
    }
}

