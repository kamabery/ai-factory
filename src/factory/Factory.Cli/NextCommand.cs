using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>next [-NeedsCanary]</c>: the job the runner may take; with -NeedsCanary, <c>canary</c> while a retry of a failed
/// canary is queued (contract, "Canary"). Prints nothing for nothing.
/// <c>next -Eval</c>: the done job whose evaluation is due (contract, "The factory's evaluation").
/// </summary>
public sealed class NextCommand(IDotEnv dotEnv, ICanary canary, TimeProvider clock) : ICommand
{
    public string Name => "next";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        if (args.Has("Eval")) return Evals.On(dotEnv) && JobEval.Next(session.Board, clock.GetUtcNow()) is { } due ? CommandResult.Ok(due) : CommandResult.Ok();
        if (args.Has("NeedsCanary") && Deploys.On(dotEnv) && canary.RetryQueued()) return CommandResult.Ok("canary");
        return Queue.NextRunnable(session.Board, MaxJobs.Of(dotEnv)) is { } next ? CommandResult.Ok(next.Id) : CommandResult.Ok();
    }
}
