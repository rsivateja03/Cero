namespace Cero.Core.Playback;

/// <summary>Formats media timestamps as mm:ss or h:mm:ss.</summary>
public static class TimeFormatter
{
    public static string Format(int totalSeconds)
    {
        int clamped = Math.Max(0, totalSeconds);
        int hours = clamped / 3600;
        int minutes = (clamped % 3600) / 60;
        int seconds = clamped % 60;
        return hours > 0 ? $"{hours}:{minutes:D2}:{seconds:D2}" : $"{minutes:D2}:{seconds:D2}";
    }

    public static string Format(double totalSeconds)
    {
        if (!double.IsFinite(totalSeconds) || totalSeconds <= 0)
            return "00:00";

        int wholeSeconds = totalSeconds >= int.MaxValue ? int.MaxValue : (int)totalSeconds;
        return Format(wholeSeconds);
    }
}

