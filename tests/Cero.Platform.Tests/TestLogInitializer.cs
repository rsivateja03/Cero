using System.Runtime.CompilerServices;
using Cero.Core.Diagnostics;

namespace Cero.Platform.Tests;

internal static class TestLogInitializer
{
    [ModuleInitializer]
    internal static void RedirectAppLogToTemp()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CeroTestLogs");
        AppLog.ConfigureDirectory(dir);
    }
}

