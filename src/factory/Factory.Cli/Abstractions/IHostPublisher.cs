using Factory.Store;

namespace Factory.Cli.Abstractions;

/// <summary>
/// Publishes a checkout into the host's app folder (contract, "Host", Publishing): the dashboard's tests and build, the
/// package, then the swap. Refuses on a red step, leaving the app folder as it was.
/// </summary>
public interface IHostPublisher
{
    /// <summary>Returns <paramref name="settings"/> with the branch, commit and time it published.</summary>
    HostSettings Publish(string checkout, HostSettings settings, TextWriter output);
}
