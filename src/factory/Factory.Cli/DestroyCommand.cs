using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>destroy &lt;id&gt;</c> (contract, "Deploy"): the job's preview down, recorded on the job; it never
/// moves the job. A failure puts the status back, counts it and keeps its error, for <c>sweep</c> to retry.
/// </summary>
public sealed class DestroyCommand(IDeployService deploy, TimeProvider clock) : ICommand
{
    public string Name => "destroy";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var id = args.Arg(1);
        var j = session.Board.Job(id);
        if (j.Node["deploy"] is not JsonObject d || d["status"] is null || PsJsonReader.Is(PsJsonReader.Str(d["status"]), "down"))
            return CommandResult.Ok($"no preview for {j.Id}");
        if (Teardown.Run(deploy, session, id, clock) is { } err) throw new FactoryException($"destroy failed: {err}");
        return CommandResult.Ok("down");
    }
}
