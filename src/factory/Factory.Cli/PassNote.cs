using System.Text;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary><c>pass-&lt;n&gt;.md</c>: why the last pass failed a check that has no review of its own, for round n's builder (contract, "Passes").</summary>
public static class PassNote
{
    public static void Write(IFileStore files, IFactoryPaths paths, string id, int round, string body) =>
        files.WriteAtomic(Path.Combine(paths.JobDir(id), $"pass-{round}.md"),
            new UTF8Encoding(false).GetBytes($"# Pass: {id}, round {round}\n\n{body.ReplaceLineEndings("\n").Trim()}\n"));
}
