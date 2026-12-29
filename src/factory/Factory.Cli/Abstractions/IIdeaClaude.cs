namespace Factory.Cli.Abstractions;

/// <summary>One claude process of the CLI's own, an idea turn's or the deep review's: the prompt on stdin, each stdout line handed over as it arrives.</summary>
public interface IIdeaClaude
{
    /// <returns>The exit code and the tail of stderr.</returns>
    (int Code, string Err) Run(string file, IReadOnlyList<string> args, string workDir, IReadOnlyDictionary<string, string?> env, string stdin, Action<string> line);

    /// <summary>The same, stopped with everything it started once it has run for <paramref name="limit"/>: then it is refused.</summary>
    (int Code, string Err) Run(string file, IReadOnlyList<string> args, string workDir, IReadOnlyDictionary<string, string?> env, string stdin, Action<string> line, TimeSpan limit);
}
