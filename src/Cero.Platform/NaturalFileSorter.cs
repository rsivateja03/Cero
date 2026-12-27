using Cero.Native.Win32;

namespace Cero.Platform;

/// <summary>Compares strings using Windows Explorer's natural numeric sort order.</summary>
public sealed class NaturalFileSorter : IComparer<string>
{
    public static NaturalFileSorter Instance { get; } = new();

    public int Compare(string? x, string? y) =>
        ShellNative.StrCmpLogicalW(x ?? string.Empty, y ?? string.Empty);
}

