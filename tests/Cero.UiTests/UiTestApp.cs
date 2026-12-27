using System.Diagnostics;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.UIA3;

namespace Cero.UiTests;

[CollectionDefinition("UiSequential", DisableParallelization = true)]
public sealed class UiSequentialCollection;

internal sealed class UiTestApp : IDisposable
{
    public Application App { get; }
    public UIA3Automation Automation { get; }
    public Window MainWindow { get; }

    private UiTestApp(Application app, UIA3Automation automation, Window mainWindow)
    {
        App = app;
        Automation = automation;
        MainWindow = mainWindow;
    }

    public static string LocateExecutable()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 10; i++)
        {
            string candidate = Path.Combine(
                dir, "src", "Cero.App", "bin", "x64", "Release",
                "net10.0-windows10.0.26100.0", "win-x64", "Cero.exe");
            if (File.Exists(candidate))
                return candidate;

            DirectoryInfo? parent = Directory.GetParent(dir);
            if (parent is null)
                break;
            dir = parent.FullName;
        }

        throw new FileNotFoundException(
            "Could not locate built Release x64 Cero.exe. Build Cero.slnx in Release|x64 before running UI tests.");
    }

    public static UiTestApp Launch(params string[] args)
    {
        string exe = LocateExecutable();
        var startInfo = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false
        };
        foreach (string arg in args)
            startInfo.ArgumentList.Add(arg);

        var app = Application.Launch(startInfo);
        var automation = new UIA3Automation();
        Window? main = Retry.WhileNull(
            () => app.GetMainWindow(automation),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(150),
            ignoreException: true).Result;

        if (main is null)
        {
            app.Close();
            automation.Dispose();
            throw new TimeoutException("Cero main window did not appear within 10 seconds.");
        }

        return new UiTestApp(app, automation, main);
    }

    public Window? TryFindWindowByTitle(string title)
    {
        Window? topLevel = App.GetAllTopLevelWindows(Automation)
            .FirstOrDefault(w => string.Equals(w.Title, title, StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(w.Name, title, StringComparison.OrdinalIgnoreCase));
        if (topLevel is not null)
            return topLevel;

        AutomationElement? owned = MainWindow.FindFirstDescendant(cf =>
            cf.ByControlType(FlaUI.Core.Definitions.ControlType.Window).And(cf.ByName(title)));
        if (owned is not null)
            return owned.AsWindow();

        AutomationElement? desktopMatch = Automation.GetDesktop().FindFirstChild(cf =>
            cf.ByControlType(FlaUI.Core.Definitions.ControlType.Window)
              .And(cf.ByName(title)));
        return desktopMatch is not null && !desktopMatch.IsOffscreen ? desktopMatch.AsWindow() : null;
    }

    public Window WaitForWindowByTitle(string title, TimeSpan timeout)
    {
        Window? found = Retry.WhileNull(
            () => TryFindWindowByTitle(title),
            timeout,
            TimeSpan.FromMilliseconds(150)).Result;

        return found ?? throw new TimeoutException($"Window '{title}' did not appear within {timeout.TotalSeconds:0.#}s.");
    }

    public void Dispose()
    {
        try
        {
            if (!App.HasExited)
                App.Close();

            if (!App.HasExited)
                App.Kill();
        }
        finally
        {
            Automation.Dispose();
            App.Dispose();
        }
    }
}

