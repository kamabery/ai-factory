using System.Diagnostics;
using Factory.Cli.Abstractions;

namespace Factory.Cli;

/// <summary><see cref="IPidProbe"/> over the OS's process table.</summary>
public sealed class PidProbe : IPidProbe
{
    public bool IsAlive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }
}
