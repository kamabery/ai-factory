using System.ComponentModel;
using Factory.Cli.Abstractions;
using Factory.Core.Abstractions;

namespace Factory.Cli;

/// <summary>Docker, asked for its server's version: the client alone answers nothing about the engine.</summary>
public sealed class DockerRuntime(IProcessRunner processes) : IContainerRuntime
{
    /// <summary>How long a paused or starting engine may take to answer.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(20);

    public string? Problem()
    {
        var ask = Task.Run(() => processes.Run("docker", ["version", "--format", "{{.Server.Version}}"], Path.GetTempPath()));
        try { return !ask.Wait(Patience) ? "Docker does not answer" : ask.Result.ExitCode == 0 ? null : "Docker is not running"; }
        catch (AggregateException e) when (e.InnerException is Win32Exception) { return "Docker is not installed (no docker on PATH)"; }
    }
}
