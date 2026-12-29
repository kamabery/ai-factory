using Factory.Cli.Abstractions;
using System.Text.Json.Nodes;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>discard &lt;id&gt;</c>: the human throws a backlog, ready or blocked job away. Nothing may be stacked on it; its PR is
/// closed, its branch and work dir deleted, and a preview still up is destroyed. One that had begun building is owed an evaluation.
/// </summary>
public sealed class DiscardCommand(IJobWork work, IFactoryPaths paths, IFileStore files, IDotEnv dotEnv, TimeProvider clock) : ICommand
{
    public string Name => "discard";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        Transitions.RequireStage(j, [Stages.Backlog, Stages.Canary, Stages.Ready, Stages.Blocked], "discard");
        MergeRules.RequireNothingStacked(session.Board, j);
        // What stopped it may be the templates' or the factory's (contract, "The factory's evaluation"; spec 46).
        var built = (j.Node["history"] as JsonArray ?? []).Any(h => PsJsonReader.Is(PsJsonReader.Str(h?["to"]), Stages.Build));
        if (built && Evals.On(dotEnv) && files.Stat(Path.Combine(paths.Home, "evals", $"{j.Id}.json")) is null)
        {
            j.Node["eval"] = new JsonObject { ["status"] = JobEval.Pending, ["attempts"] = 0, ["at"] = Iso.Format(clock.GetUtcNow()) };
            // The move clears it.
            if (j.Node["flag"] is JsonObject flag) j.Node["eval"]!["flag"] = flag.DeepClone();
        }
        BoardMoves.Move(session, j, Stages.Discarded, "human", clock);
        IdeaClosing.AfterDecided(session, j, clock);
        work.RemoveJobWork(session, j);
        work.StartDestroy(j);
        return CommandResult.Ok();
    }
}
