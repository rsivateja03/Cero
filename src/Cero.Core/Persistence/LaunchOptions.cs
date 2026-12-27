using System.Globalization;
using Cero.Core.Diagnostics;

namespace Cero.Core.Persistence;

/// <summary>Parsed command-line options including one-shot transient state for player reloads.</summary>
public sealed record LaunchOptions(
    string? FilePath = null,
    int? WaitForPid = null,
    double? ReloadPositionSeconds = null,
    bool ReloadPaused = false,
    string? OpenSettingsPage = null,
    bool SkipSingleInstance = false,
    bool IsReloaded = false,
    int? ReloadX = null,
    int? ReloadY = null,
    int? ReloadWidth = null,
    int? ReloadHeight = null,
    bool ReloadPinned = false)
{
    public static LaunchOptions Parse(string[] args, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;

        string? filePath = null;
        int? waitPid = null;
        double? reloadPos = null;
        bool reloadPaused = false;
        string? openSettingsPage = null;
        bool skipSingleInstance = false;
        bool isReloaded = false;
        int? reloadX = null;
        int? reloadY = null;
        int? reloadWidth = null;
        int? reloadHeight = null;
        bool reloadPinned = false;

        foreach (string raw in args)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            string token = raw.Trim();
            if (token.StartsWith("--wait-pid=", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(token["--wait-pid=".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid > 0)
                    waitPid = pid;
                continue;
            }

            if (token.StartsWith("--reload-pos=", StringComparison.OrdinalIgnoreCase))
            {
                if (double.TryParse(token["--reload-pos=".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) &&
                    double.IsFinite(sec) && sec >= 0)
                {
                    reloadPos = sec;
                }
                continue;
            }

            if (token.StartsWith("--reload-paused=", StringComparison.OrdinalIgnoreCase))
            {
                string flag = token["--reload-paused=".Length..];
                reloadPaused = flag is "1" || string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (token.StartsWith("--open-settings=", StringComparison.OrdinalIgnoreCase))
            {
                string page = token["--open-settings=".Length..].Trim();
                openSettingsPage = string.IsNullOrEmpty(page) ? "General" : page;
                continue;
            }

            if (string.Equals(token, "--open-settings", StringComparison.OrdinalIgnoreCase))
            {
                openSettingsPage = "General";
                continue;
            }

            if (string.Equals(token, "--skip-single-instance", StringComparison.OrdinalIgnoreCase))
            {
                skipSingleInstance = true;
                continue;
            }

            if (string.Equals(token, "--reloaded", StringComparison.OrdinalIgnoreCase))
            {
                isReloaded = true;
                continue;
            }

            if (token.StartsWith("--reload-x=", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(token["--reload-x=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x))
                    reloadX = x;
                continue;
            }

            if (token.StartsWith("--reload-y=", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(token["--reload-y=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y))
                    reloadY = y;
                continue;
            }

            if (token.StartsWith("--reload-w=", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(token["--reload-w=".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int w) && w > 0)
                    reloadWidth = w;
                continue;
            }

            if (token.StartsWith("--reload-h=", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(token["--reload-h=".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int h) && h > 0)
                    reloadHeight = h;
                continue;
            }

            if (token.StartsWith("--reload-pinned=", StringComparison.OrdinalIgnoreCase))
            {
                string flag = token["--reload-pinned=".Length..];
                reloadPinned = flag is "1" || string.Equals(flag, "true", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (filePath is not null)
                continue;

            string candidate = token.Trim('"');
            try
            {
                if (fileExists(candidate))
                    filePath = Path.GetFullPath(candidate);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
                AppLog.Warn(LogLayer.Core, nameof(LaunchOptions), $"Ignoring invalid CLI path argument '{raw}'", ex);
            }
        }

        return new LaunchOptions(
            filePath,
            waitPid,
            reloadPos,
            reloadPaused,
            openSettingsPage,
            skipSingleInstance,
            isReloaded,
            reloadX,
            reloadY,
            reloadWidth,
            reloadHeight,
            reloadPinned);
    }

    public static string[] BuildReloadArgs(
        int currentPid,
        string? filePath,
        double? positionSeconds,
        bool isPaused,
        string? openSettingsPage,
        int? windowX = null,
        int? windowY = null,
        int? windowWidth = null,
        int? windowHeight = null,
        bool isAlwaysOnTop = false)
    {
        var args = new List<string>(11)
        {
            $"--wait-pid={currentPid}",
            "--skip-single-instance",
            "--reloaded"
        };

        if (isAlwaysOnTop)
            args.Add("--reload-pinned=1");

        if (!string.IsNullOrWhiteSpace(openSettingsPage))
            args.Add($"--open-settings={openSettingsPage}");

        if (windowX is int rx)
            args.Add($"--reload-x={rx.ToString(CultureInfo.InvariantCulture)}");

        if (windowY is int ry)
            args.Add($"--reload-y={ry.ToString(CultureInfo.InvariantCulture)}");

        if (windowWidth is int rw && rw > 0)
            args.Add($"--reload-w={rw.ToString(CultureInfo.InvariantCulture)}");

        if (windowHeight is int rh && rh > 0)
            args.Add($"--reload-h={rh.ToString(CultureInfo.InvariantCulture)}");

        if (!string.IsNullOrWhiteSpace(filePath))
        {
            if (positionSeconds is double pos && double.IsFinite(pos) && pos > 0)
                args.Add($"--reload-pos={pos.ToString("0.###", CultureInfo.InvariantCulture)}");

            args.Add($"--reload-paused={(isPaused ? "1" : "0")}");
            args.Add(filePath);
        }

        return [.. args];
    }
}

