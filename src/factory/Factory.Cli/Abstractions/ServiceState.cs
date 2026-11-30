namespace Factory.Cli.Abstractions;

/// <summary>The factory host's Windows service, as the service control manager reports it.</summary>
public enum ServiceState
{
    NotInstalled,
    Stopped,
    StartPending,
    Running,
    StopPending,
}
