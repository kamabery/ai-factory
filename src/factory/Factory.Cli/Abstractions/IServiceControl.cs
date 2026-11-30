namespace Factory.Cli.Abstractions;

/// <summary>The factory host's Windows service (contract, "Host"): the service control manager, the account it runs as.</summary>
public interface IServiceControl
{
    /// <summary>Whether this OS has the host at all: Windows only.</summary>
    bool Supported { get; }

    /// <summary>Whether this process may create and delete services.</summary>
    bool IsElevated { get; }

    /// <summary>The user this process runs as, <c>DOMAIN\user</c>: the account the service runs as.</summary>
    string Account { get; }

    ServiceState State(string name);

    /// <summary>Asks the service to start, without waiting.</summary>
    void Start(string name);

    /// <summary>Asks the service to stop, without waiting.</summary>
    void Stop(string name);

    /// <summary>False only when Windows rejects <paramref name="password"/> for <paramref name="account"/>.</summary>
    bool CheckPassword(string account, string password);

    /// <summary>
    /// Creates an automatic-start service running <paramref name="command"/> as <paramref name="account"/>: grants the
    /// account the right to log on as a service, restarts the service when it fails, and lets the account start and stop it.
    /// </summary>
    void Create(string name, string displayName, string command, string account, string password);

    void Delete(string name);
}
