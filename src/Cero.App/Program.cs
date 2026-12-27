using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Cero.Core.Diagnostics;
using Cero.Core.Persistence;
using Cero.Platform;

namespace Cero.App;

public static class Program
{
    public static LaunchOptions LaunchOptions { get; private set; } = new();
    public static string? InitialFilePath => LaunchOptions.FilePath;
    public static PreferencesStore PreferencesStore { get; private set; } = null!;
    public static ResumeStore ResumeStore { get; private set; } = null!;

    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        AppLog.EnsureLogsDirectory();
        LaunchOptions options = LaunchOptions.Parse(args);
        LaunchOptions = options;

        if (options.WaitForPid is int waitPid)
            ReloadGate.WaitForProcessExit(waitPid);

        PreferencesStore = new PreferencesStore(enableFileWatcher: true);
        ResumeStore = new ResumeStore();

        try
        {
            if (!options.SkipSingleInstance &&
                PreferencesStore.Current.SingleInstance &&
                SingleInstanceGate.TryRedirectIfRunning(options.FilePath))
            {
                return;
            }

            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                var context = new DispatcherQueueSynchronizationContext(
                    DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
        }
        finally
        {
            ReloadGate.Shutdown();
            SingleInstanceGate.Shutdown();

            ResumeStore.Flush();
            ResumeStore.Dispose();

            PreferencesStore.Flush();
            PreferencesStore.Dispose();

            AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        }
    }

    private static void OnAppDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        AppLog.Fatal("AppDomain", e.ExceptionObject as Exception);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        AppLog.Error("UnobservedTask", e.Exception);
        e.SetObserved();
    }
}

