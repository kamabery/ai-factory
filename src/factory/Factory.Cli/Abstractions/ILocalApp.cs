namespace Factory.Cli.Abstractions;

/// <summary>A job's app, run on this machine from its work directory through its own AppHost (contract, "The app before the deploy"; spec 43).</summary>
public interface ILocalApp
{
    /// <summary>Why the app cannot be run here, or null; <paramref name="flag"/> is the spec's flag, if it has one. Never the build's fault.</summary>
    string? Unavailable(string workDir, string? flag);

    /// <summary>Starts it and waits for its front end; a start that fails throws, naming the resource and its last log lines. <paramref name="flag"/>, the spec's flag, is on.</summary>
    LocalSite Start(string workDir, string? flag);

    /// <summary>Stops it; does nothing when it is not running.</summary>
    void Stop(string workDir);
}
