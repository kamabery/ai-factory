namespace Factory.Cli.Abstractions;

/// <summary>The host's app folder on disk.</summary>
public interface IAppFolder
{
    /// <summary>
    /// Puts the package's tool files and <paramref name="launcher"/> in <c>&lt;app&gt;.new</c>, then swaps it in for
    /// <paramref name="app"/>. Refuses, leaving <paramref name="app"/> as it was, when it is in use.
    /// </summary>
    void Replace(string package, string launcher, string app);
}
