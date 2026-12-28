using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>gate &lt;id&gt;</c>: the deterministic gate (contract, "Gate and merge"). Green lands in ready; red lands in ready flagged
/// gate-failed and exits 1, or with <c>-Loop</c> (the orchestrator's) starts the next pass while one is left and prints the
/// stage; a gate that cannot run lands in ready flagged escalated.
/// </summary>
public sealed class GateJobCommand(IFactoryPaths paths, IFileStore files, IDotEnv dotEnv, IJobWork work, TimeProvider clock) : ICommand
{
    public string Name => "gate";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var id = args.Arg(1);
        Transitions.RequireStage(session.Board.Job(id), [Stages.Gate], "gate");
        var g = work.Gate(session, id);
        var j = session.Board.Job(id);
        if (g is not null)
        {
            BoardMoves.Move(session, j, Stages.Ready, "gate", clock, "escalated", g);
            throw new FactoryException(g);
        }
        if (work.GateGreen(j))
        {
            BoardMoves.Move(session, j, Stages.Ready, "gate", clock);
            return CommandResult.Ok();
        }
        if (args.Has("Loop") && Passes.Left(j, MaxPasses.Of(dotEnv)))
        {
            var red = (j.Node["gate"] as System.Text.Json.Nodes.JsonObject ?? []).Where(g => g.Key is not ("sha" or "at") && PsJsonReader.Int(g.Value) != 0)
                .Select(g => $"- `{g.Key}` exited {PsJsonReader.Int(g.Value)}");
            PassNote.Write(files, paths, j.Id, Passes.Next(j), $"""
                The gate was red after every review passed:

                {string.Join('\n', red)}

                `gate.log` in the job folder has the output. Make every command pass; never weaken a test or the gate to do it.
                """);
            BoardMoves.Move(session, j, Stages.Build, "gate", clock);
            return CommandResult.Ok(j.Stage);
        }
        BoardMoves.Move(session, j, Stages.Ready, "gate", clock, "gate-failed", "a gate command exited non-zero; see gate.log");
        return new CommandResult(1, [], []);
    }
}
