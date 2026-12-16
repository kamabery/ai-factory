using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>factory check file &lt;path&gt; ...</c>, <c>check flags</c> and <c>check events</c> (contract, "factory commands"): a gate's checks, from the current directory.
/// Failures go to stdout (exit 1), a usage error to stderr (exit 2). It reads no state, so it runs without the board.
/// </summary>
public sealed class CheckCommand(CliEnvironment host, IFileStore files, IGitClient git) : IStandaloneCommand
{
    public string Name => "check";

    /// <summary><c>check telemetry</c> needs the board, so <see cref="CheckTelemetryCommand"/> takes it.</summary>
    public bool Accepts(IReadOnlyList<string> args) => args.Count == 0 || !string.Equals(args[0], "telemetry", StringComparison.OrdinalIgnoreCase);

    public int Run(IReadOnlyList<string> args, TextReader stdin, TextWriter stdout, TextWriter stderr)
    {
        if (args.Count > 0 && args[0].Equals("flags", StringComparison.OrdinalIgnoreCase)) return RunFlags(args, stdout, stderr);
        if (args.Count > 0 && args[0].Equals("events", StringComparison.OrdinalIgnoreCase)) return RunEvents(args, stdout, stderr);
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
        var failures = FlagCheck.Failures(request, manifest, Sources(root));
        if (manifest is null && failures.Count == 0) stdout.WriteLine(FlagCheck.NoManifest);
        foreach (var f in failures) stdout.WriteLine(f);
        return failures.Count == 0 ? 0 : 1;
    }

    /// <summary><c>check events</c> (spec 29): the AsyncAPI document at the current directory against its base and the code.</summary>
    private int RunEvents(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        EventCheckRequest request;
        try { request = EventCheckRequest.Parse(args); }
        catch (FactoryException e)
        {
            stderr.WriteLine(e.Message);
            return e.ExitCode;
        }
        var root = host.WorkingDirectory;
        string? Here(string path) => files.ReadText(Path.Combine(root, Path.Combine(path.Split('/'))));
        var head = Here(EventCheck.Manifest) is { } spec ? new EventFiles(spec, Here) : null;
        var result = EventCheck.Check(request, head, head is null ? null : Base(root), head is null ? [] : Sources(root));
        if (head is null && result.Failures.Count == 0) stdout.WriteLine(EventCheck.NoManifest);
        foreach (var line in result.Failures.Concat(result.Warnings)) stdout.WriteLine(line);
        return result.Failures.Count == 0 ? 0 : 1;
    }

    /// <summary>The event files where the branch left its base (<c>factory/base</c> in a job's clone, else <c>origin/main</c>); null when there is none.</summary>
    private EventFiles? Base(string root)
    {
        string? Git(params string[] a) => git.Run(root, a) is { Code: 0 } r ? r.Out : null;
        var tip = new[] { "refs/remotes/factory/base", "refs/remotes/origin/main" }.FirstOrDefault(r => Git("rev-parse", "--verify", "--quiet", r) is not null);
        if (tip is null || Git("merge-base", "HEAD", tip) is not { } commit) return null;
        return Git("show", $"{commit}:{EventCheck.Manifest}") is { } spec ? new EventFiles(spec, path => Git("show", $"{commit}:{path}")) : null;
    }

    /// <summary>The source files a check scans (<see cref="FlagCheck.IsScanned"/>), in order.</summary>
    private List<FlagSource> Sources(string root) =>
        [.. files.Files(root)
            .Select(f => Path.GetRelativePath(root, f.Path))
            .Where(FlagCheck.IsScanned)
            .Order(StringComparer.Ordinal)
            .Select(rel => new FlagSource(rel.Replace('\\', '/'), files.ReadText(Path.Combine(root, rel)) ?? ""))];
}
