using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>deep-review &lt;id&gt;</c> (spec 44; contract, "The deep review"): Claude Code's <c>/code-review</c> on the job's whole change, held to the
/// checklist, once per job and before its deploy. It moves nothing: it leaves review-deep.md and the job's <c>deepReview</c> for
/// <c>read-reviews</c>. A review that does not finish never holds a job up.
/// </summary>
public sealed class DeepReviewCommand(IFactoryPaths paths, IFileStore files, IGitClient git, ITemplateProvenance provenance, ILlmProvider provider, IIdeaClaude claude,
    CliEnvironment host, TimeProvider clock) : ICommand
{
    private const string Agent = "deep-reviewer";
    private const string OnlyDocs = "the change is only documentation";

    public string Name => "deep-review";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        Transitions.RequireStage(j, [Stages.Review], "deep-review");
        if (j.Node["deepReview"] is not null) throw new FactoryException($"deep-review refused: {j.Id} already had its deep review");
        var (id, round, wt) = (j.Id, j.Round, paths.WorkDir(j.Id));
        var changed = git.Run(wt, "-c", "core.quotePath=false", "diff", "--name-only", "refs/remotes/factory/base...HEAD").Out
            .Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        if (DeepReview.OnlyDocumentation(changed))
        {
            Record(session, j, "skipped", round, null, OnlyDocs, null);
            Tell(session, id, "note", $"deep review skipped: {OnlyDocs}");
            return CommandResult.Ok($"skipped: {OnlyDocs}");
        }

        var items = ChecklistFile.Read(paths, files).For(j.Target);
        AgentEvent("agent-start");
        DeepReview? review = null;
        string? why = null;
        double? usd = null;
        // Minutes of a claude: the board is not held for it.
        session.Unlocked(() =>
        {
            try
            {
                review = DeepReview.Read(Ask(id, wt, items, cost => usd = cost), items);
            }
            catch (Exception e) when (e is FactoryException or Win32Exception or IOException or InvalidOperationException) { why = e.Message; }
        });
        AgentEvent("agent-stop");
        j = session.Board.Job(id);
        if (review is not null)
        {
            var fromTemplate = provenance.Of(session.Board, j, review.Findings.Select(f => f.File));
            files.WriteAtomic(Path.Combine(paths.JobDir(id), $"round-{round}", "review-deep.md"), Encoding.UTF8.GetBytes(review.Markdown(id, round, fromTemplate)));
        }
        Record(session, j, review is null ? "unfinished" : "done", round, review?.Verdict, why, usd);
        if (review is not null) return CommandResult.Ok($"Verdict: {review.Verdict}");
        Tell(session, id, "note", $"the deep review did not finish: {why}");
        return CommandResult.Ok($"unfinished: {why}");

        void AgentEvent(string kind) =>
            session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", id), ("kind", kind), ("agent", Agent), ("round", round)));
    }

    /// <summary>One claude and its structured answer, or a refusal saying why there is none. <paramref name="spent"/> hears its cost either way.</summary>
    private JsonObject? Ask(string id, string wt, IReadOnlyList<ChecklistItem> items, Action<double> spent)
    {
        var dir = paths.JobDir(id);
        var (settings, checklist, log) = (Path.Combine(dir, "deep-review-settings.json"), Path.Combine(dir, "deep-review-checklist.md"), Path.Combine(dir, "deep-review.jsonl"));
        files.WriteAtomic(settings, Encoding.UTF8.GetBytes(PsJson.Write(DeepReviewClaude.Settings(), Environment.NewLine)));
        files.WriteAtomic(checklist, Encoding.UTF8.GetBytes($"# Checklist\n\n{string.Join("\n", ChecklistCommand.Bullets(items))}\n"));
        files.DeleteFile(log);
        var argv = DeepReviewClaude.Arguments(Path.Combine(dir, "spec.md"), checklist, settings, dir, items);
        IReadOnlyList<string> cmd = host.Get("FACTORY_CLAUDE_CMD") is { } fake ? CommandOverride.Parse("FACTORY_CLAUDE_CMD", fake) : [ClaudeCli.Executable()];
        JsonObject? result = null, handedIn = null;
        var (code, err) = claude.Run(cmd[0], [.. cmd.Skip(1), .. argv], wt, DeepReviewClaude.Environment(provider.ChildEnvironment()), "", line =>
        {
            files.AppendText(log, line + "\n");
            if (Parse(line) is not { } o) return;
            if (PsJsonReader.Is(PsJsonReader.Str(o["type"]), "result")) result = o;
            else handedIn = HandedIn(o) ?? handedIn;
        });
        if (result?["total_cost_usd"] is JsonValue cost) spent(PsJsonReader.Number(cost));
        if (result is null) throw new FactoryException($"claude exited with exit {code}{(err.Length > 0 ? $": {err}" : "")}");
        if (PsJsonReader.Truthy(result["is_error"]))
            throw new FactoryException(PsJsonReader.Str(result["result"]) is { Length: > 0 } text ? text : PsJsonReader.Text(result["subtype"]));
        // The skill may run in an agent of its own that hands the answer in and stops: then the result line has none.
        return result["structured_output"] as JsonObject ?? handedIn
            ?? throw new FactoryException($"claude handed in no answer: {PsJsonReader.Text(result["result"]).Trim()}");
    }

    /// <summary>The answer an assistant line hands in through the StructuredOutput tool, if it does.</summary>
    private static JsonObject? HandedIn(JsonObject line) =>
        ((line["message"] as JsonObject)?["content"] as JsonArray)?.OfType<JsonObject>()
            .LastOrDefault(b => PsJsonReader.Is(PsJsonReader.Str(b["name"]), "StructuredOutput"))?["input"] as JsonObject;

    private void Record(IBoardSession session, Job j, string status, int round, string? verdict, string? detail, double? usd)
    {
        j.Node["deepReview"] = new JsonObject
        {
            ["status"] = status, ["round"] = round, ["verdict"] = verdict, ["detail"] = detail,
            ["costUsd"] = usd is { } u ? PsNumber.Double(u) : null, ["at"] = Iso.Format(clock.GetUtcNow()),
        };
        if (usd is { } spent) j.Node["costUsd"] = PsNumber.Double(Math.Round((j.Node["costUsd"] is JsonValue was ? PsJsonReader.Number(was) : 0) + spent, 4));
        session.Save();
    }

    private void Tell(IBoardSession session, string id, string kind, string detail) =>
        session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", id), ("kind", kind), ("detail", detail)));

    private static JsonObject? Parse(string line)
    {
        try { return JsonNode.Parse(line) as JsonObject; }
        catch (JsonException) { return null; }
    }
}
