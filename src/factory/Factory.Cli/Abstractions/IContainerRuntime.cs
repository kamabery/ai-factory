namespace Factory.Cli.Abstractions;

/// <summary>The container runtime a gate's tests may need.</summary>
public interface IContainerRuntime
{
    /// <summary>Why containers cannot start now, or null when they can.</summary>
    string? Problem();
}
