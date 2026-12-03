using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>factory check file &lt;path&gt; ...</c> and <c>factory check flags</c> (contract, "factory commands"): a gate's file check, from the current directory.
/// Failures go to stdout (exit 1), a usage error to stderr (exit 2). It reads no state, so it runs without the board.
/// </summary>
public sealed class CheckCommand(CliEnvironment host, IFileStore files) : IStandaloneCommand
{
    public string Name => "check";

    /// <summary><c>check telemetry</c> needs the board, so <see cref="CheckTelemetryCommand"/> takes it.</summary>
    public bool Accepts(IReadOnlyList<string> args) => args.Count == 0 || !string.Equals(args[0], "telemetry", StringComparison.OrdinalIgnoreCase);

    public int Run(IReadOnlyList<string> args, TextReader stdin, TextWriter stdout, TextWriter stderr)
    {
        if (args.Count > 0 && args[0].Equals("flags", StringComparison.OrdinalIgnoreCase)) return RunFlags(args, stdout, stderr);
        FileCheckRequest request;
        try { request = FileCheckRequest.Parse(args); }
        catch (FactoryException e)
        {
            stderr.WriteLine(e.Message);
            return e.ExitCode;
        }
        var failures = FileCheck.Failures(request, files.ReadText(Path.GetFullPath(request.Path, host.WorkingDirectory)));
        foreach (var f in failures) stdout.WriteLine(f);
        return failures.Count == 0 ? 0 : 1;
    }

    /// <summary><c>check flags</c>: the manifest at the current directory against the source files under it.</summary>
    private int RunFlags(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        FlagCheckRequest request;
        try { request = FlagCheckRequest.Parse(args); }
        catch (FactoryException e)
        {
            stderr.WriteLine(e.Message);
            return e.ExitCode;
        }
        var root = host.WorkingDirectory;
        var manifest = files.ReadText(Path.Combine(root, FlagCheck.Manifest));
        var sources = files.Files(root)
            .Select(f => Path.GetRelativePath(root, f.Path))
            .Where(rel => FlagCheck.Extensions.Contains(Path.GetExtension(rel), StringComparer.OrdinalIgnoreCase)
                && !rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[..^1]
                    .Any(d => FlagCheck.SkippedFolders.Contains(d, StringComparer.OrdinalIgnoreCase)))
            .Order(StringComparer.Ordinal)
            .Select(rel => new FlagSource(rel.Replace('\\', '/'), files.ReadText(Path.Combine(root, rel)) ?? ""))
            .ToList();
        var failures = FlagCheck.Failures(request, manifest, sources);
        if (manifest is null && failures.Count == 0) stdout.WriteLine(FlagCheck.NoManifest);
        foreach (var f in failures) stdout.WriteLine(f);
        return failures.Count == 0 ? 0 : 1;
    }
}
