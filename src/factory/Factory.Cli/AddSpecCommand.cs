using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Cli;

/// <summary><c>add-spec &lt;ideaId&gt; &lt;file&gt;</c>: the spec becomes a backlog feature job of the idea; prints its id.</summary>
public sealed class AddSpecCommand(IFactoryPaths paths, IFileStore files, IOptions<FactoryOptions> options, TimeProvider clock) : ICommand
{
    public string Name => "add-spec";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var idea = session.Board.Idea(args.Arg(1));
        var file = args.Arg(2);
        var text = file.Length == 0 ? null : files.ReadText(Path.GetFullPath(file, options.Value.WorkingDirectory));
        if (text is null) throw new FactoryException($"spec file not found: {file}");
        var lines = PsText.Lines(text);
        // Spec 30: a spec built to a prototype takes the approved files with it, so a later edit never reaches the job.
        var built = SpecText.DesignPrototype(SpecText.DesignLine(lines));
        if (built is not null && PsJsonReader.Str(session.Board.Ideas().FirstOrDefault(i => PsJsonReader.Is(i.Id, built))?.Node["prototype"]) != "approved")
            throw new FactoryException($"add-spec refused: the spec builds to prototype {built}, which is not approved");
        var id = Specs.Add(paths, files, session, idea, lines, file, "feature", clock);
        if (built is not null)
        {
            var from = Path.Combine(paths.Home, "ideas", built, "prototype");
            foreach (var f in files.Files(from))
                files.CopyFile(f.Path, Path.Combine(paths.JobDir(id), "prototype", Path.GetRelativePath(from, f.Path)));
        }
        return CommandResult.Ok(id);
    }
}
