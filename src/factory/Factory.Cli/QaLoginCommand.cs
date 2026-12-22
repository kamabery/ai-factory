using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>qa-login &lt;id&gt;</c>: the live preview's QA user and password, from its outputs (the auth add-on's), for the
/// human only. A dashboard with deploys off can still log in.
/// </summary>
public sealed class QaLoginCommand(IPreviewState state) : ICommand
{
    public string Name => "qa-login";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        // failed too: a sign-in that failed is when the human needs to try it.
        if (j.Node["deploy"] is not JsonObject d || !PsJsonReader.In(PsJsonReader.Str(d["status"]), "up", "failed"))
            throw new FactoryException($"qa-login refused: {j.Id} has no live preview");
        var outs = state.Outputs(j.Target ?? "", Preview.Env(j.Id), ["qa_password"]) ?? new Dictionary<string, string?>();
        if (string.IsNullOrEmpty(outs.GetValueOrDefault("qa_user"))) throw new FactoryException("qa-login refused: the preview has no QA user (no auth add-on)");
        return CommandResult.Ok($"user: {outs["qa_user"]}", $"password: {outs.GetValueOrDefault("qa_password")}");
    }
}
