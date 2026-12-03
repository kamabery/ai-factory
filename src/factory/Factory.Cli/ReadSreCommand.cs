using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>read-sre &lt;id&gt;</c> (spec 27; contract, "The SRE stage"): the SRE agent's round-&lt;n&gt;/sre.md moves the job to
/// approve, back to build, or to blocked; prints its stage.
/// </summary>
public sealed class ReadSreCommand(IFactoryPaths paths, IFileStore files, TimeProvider clock) : ICommand
{
    public string Name => "read-sre";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        Transitions.RequireStage(j, [Stages.Sre], "read-sre");
        var events = Verdicts.ReadSre(j, files.ReadText(Path.Combine(paths.JobDir(j.Id), $"round-{j.Round}", "sre.md")), clock.GetUtcNow());
        session.Save();
        foreach (var e in events) session.AddEvent(e);
        return CommandResult.Ok(j.Stage);
    }
}
