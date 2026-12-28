using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary><c>read-decision &lt;id&gt;</c>: the approver's decision.md moves the job to gate, back to build, or to the human; prints its stage.</summary>
public sealed class ReadDecisionCommand(IFactoryPaths paths, IFileStore files, IDotEnv dotEnv, TimeProvider clock) : ICommand
{
    public string Name => "read-decision";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        Transitions.RequireStage(j, [Stages.Approve], "read-decision");
        var file = Path.Combine(paths.JobDir(j.Id), "decision.md");
        var round = Path.Combine(paths.JobDir(j.Id), $"round-{j.Round}");
        var text = files.ReadText(file);
        var e = Verdicts.ReadDecision(j, text, clock.GetUtcNow(), MaxPasses.Of(dotEnv),
            _ => OpenItems.Why([("approver", text)], files.ReadText(Path.Combine(round, "build.md"))));
        if (PsJsonReader.Is(j.Stage, Stages.Build))
        {
            // The builder's input for the next pass; gone from here, so an approver that writes nothing cannot repeat it.
            files.EnsureDirectory(round);
            files.CopyFile(file, Path.Combine(round, "decision.md"));
            files.DeleteFile(file);
        }
        session.Save();
        session.AddEvent(e);
        return CommandResult.Ok(j.Stage);
    }
}
