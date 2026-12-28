using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>read-sre &lt;id&gt;</c> (spec 27; contract, "The SRE stage"): the SRE agent's round-&lt;n&gt;/sre.md, and for a job
/// with a prototype the UI reviewer's review-ui-preview.md (spec 38), move the job to approve, back to build, or to blocked; prints its stage.
/// </summary>
public sealed class ReadSreCommand(IFactoryPaths paths, IFileStore files, IDotEnv dotEnv, TimeProvider clock) : ICommand
{
    public string Name => "read-sre";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        Transitions.RequireStage(j, [Stages.Sre], "read-sre");
        var dir = paths.JobDir(j.Id);
        string? Round(string file) => files.ReadText(Path.Combine(dir, $"round-{j.Round}", file));
        var events = Verdicts.ReadSre(j, Round("sre.md"), clock.GetUtcNow(), Round("review-ui-preview.md"),
            hasPrototype: files.ReadText(Path.Combine(dir, "prototype", "index.html")) is not null, MaxPasses.Of(dotEnv),
            asked => OpenItems.Why(asked.Select(w => (w, Round(w == "ui" ? "review-ui-preview.md" : "sre.md"))), Round("build.md")));
        session.Save();
        foreach (var e in events) session.AddEvent(e);
        return CommandResult.Ok(j.Stage);
    }
}
