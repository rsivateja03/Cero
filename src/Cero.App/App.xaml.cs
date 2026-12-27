using Microsoft.UI.Xaml;
using Cero.App.Windows;
using Cero.Core.Diagnostics;
using Cero.Platform;

namespace Cero.App;

public partial class App : Application
{
    private MainWindow? _window;

    public App()
    {
        UnhandledException += OnWinUiUnhandledException;
        AppIdentity.Register();
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow(Program.InitialFilePath);
        _window.StartLaunch();

        var dispatcher = _window.DispatcherQueue;
        SingleInstanceGate.Register(path =>
            dispatcher.TryEnqueue(() => _window?.OpenFromSecondInstance(path)));
        ReloadGate.Register(
            onReloadRequested: () => dispatcher.TryEnqueue(() => _window?.ReloadSelf(reloadAll: false, reopenSettingsPage: null)),
            getStatusLine: () => _window?.GetStatusLine() ?? string.Empty);
    }

    private static void OnWinUiUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        AppLog.Error("WinUI", e.Exception);
    }
}
