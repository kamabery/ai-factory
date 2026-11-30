namespace Factory.Cli.Abstractions;

/// <summary>Whether a PID read from a lock file (runner.lock, turn.lock) is a live process.</summary>
public interface IPidProbe
{
    bool IsAlive(int pid);
}
