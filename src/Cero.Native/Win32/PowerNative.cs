using System.Runtime.InteropServices;

namespace Cero.Native.Win32;

[Flags]
public enum ExecutionState : uint
{
    SystemRequired = 0x00000001,
    DisplayRequired = 0x00000002,
    Continuous = 0x80000000
}

public static partial class PowerNative
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    public static partial ExecutionState SetThreadExecutionState(ExecutionState flags);
}

