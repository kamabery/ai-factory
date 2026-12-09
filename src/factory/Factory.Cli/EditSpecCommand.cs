using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Cli;

/// <summary><c>edit-spec &lt;id&gt; -File &lt;path&gt;</c>: replaces a backlog job's spec, and its target with the spec's.</summary>
public sealed class EditSpecCommand(IFactoryPaths paths, IFileStore files, IOptions<FactoryOptions> options, TimeProvider clock) : ICommand
{
    public string Name => "edit-spec";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        Transitions.RequireStage(j, [Stages.Backlog, Stages.Blocked], "edit-spec");
        var file = args.Named("File");
        var full = file.Length == 0 ? "" : Path.GetFullPath(file, options.Value.WorkingDirectory);
        if (file.Length == 0 || files.Stat(full) is null) throw new FactoryException($"spec file not found: {file}");
        var meta = SpecText.Meta(PsText.Lines(files.ReadText(full)));
        if (j.Stage == Stages.Blocked) RequireRunnable(j, meta);
        files.CopyFile(full, Path.Combine(paths.JobDir(j.Id), "spec.md"));
        j.Node["target"] = meta.Repo;
        var now = clock.GetUtcNow();
        j.Node["updatedAt"] = Iso.Format(now);
        session.Save();
        session.AddEvent(Events.Create(now, ("job", j.Id), ("kind", "note"), ("detail", "spec edited")));
        return CommandResult.Ok();
    }

    /// <summary>
    /// A blocked job has a clone and a branch on its target, and its next round runs the gate: the corrected spec keeps the
    /// target, and its gate gets approve's no-shell check (contract, "factory commands", edit-spec).
    /// </summary>
    private static void RequireRunnable(Job j, SpecMeta meta)
    {
        var target = PsJsonReader.Str(j.Node["target"]);
        if (!string.Equals(meta.Repo, target, StringComparison.OrdinalIgnoreCase))
            throw new FactoryException($"edit-spec refused: {j.Id} is blocked; its spec must keep the target {target}");
        var shellLines = meta.Gate.Select(g => (g.Name, Problem: GateLine.Problem(g.Cmd))).Where(g => g.Problem is not null)
            .Select(g => $"{g.Name}: {g.Problem!.Reason}, so {g.Problem.Hint}").ToList();
        if (shellLines.Count > 0)
            throw new FactoryException($"edit-spec refused: {j.Id}'s gate runs with no shell (contract, \"Gate\"): {string.Join("; ", shellLines)}");
    }
}
