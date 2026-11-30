namespace Factory.Cli.Abstractions;

/// <summary>The user's own PATH (not the machine's), as stored: entries unexpanded, in order.</summary>
public interface IUserPath
{
    IReadOnlyList<string> Get();

    void Set(IReadOnlyList<string> entries);
}
