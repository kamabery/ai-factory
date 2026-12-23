using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>next [-NeedsCanary]</c>: the job the runner may take, skipping deployable jobs until a canary has passed; with
/// -NeedsCanary, <c>canary</c> when one is held back only for want of a canary. Prints nothing for nothing.
/// <c>next -Eval</c>: the done job whose evaluation is due (contract, "The factory's evaluation").
/// </summary>
public sealed class NextCommand(IDotEnv dotEnv, ICanary canary, TimeProvider clock) : ICommand
{
    public string Name => "next";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        if (args.Has("Eval")) return Evals.On(dotEnv) && JobEval.Next(session.Board, clock.GetUtcNow()) is { } due ? CommandResult.Ok(due) : CommandResult.Ok();
        var next = Queue.Next(session.Board, Deploys.On(dotEnv), canary.State, args.Has("NeedsCanary"), MaxJobs.Of(dotEnv));
        return next is null ? CommandResult.Ok() : CommandResult.Ok(next);
    }
}
