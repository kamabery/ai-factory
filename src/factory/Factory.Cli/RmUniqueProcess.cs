using System.Runtime.InteropServices;

namespace Factory.Cli;

/// <summary>The Restart Manager's RM_UNIQUE_PROCESS: a process id and its start time (a FILETIME).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RmUniqueProcess
{
    public int ProcessId;
    public long StartTime;
}
