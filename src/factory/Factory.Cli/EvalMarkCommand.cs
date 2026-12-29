using System.Globalization;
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
/// <c>eval-mark &lt;id&gt; running|failed|limited [-Detail &lt;text&gt;] [-Cost &lt;usd&gt;] [-ResetsAt &lt;time&gt;]</c>: the runner's hold on an
/// evaluation the factory owes (contract, "The factory's evaluation"). <c>running</c> counts an attempt and writes the
/// evaluator's <c>eval-facts.json</c>, and exits 1 when there is none to run. A job owed nothing is left alone.
/// </summary>
public sealed class EvalMarkCommand(IFactoryPaths paths, IFileStore files, TimeProvider clock) : ICommand
{
    /// <summary>When to ask again after a limit that gave no reset time (a Foundry 429).</summary>
    private static readonly TimeSpan NoResetGiven = TimeSpan.FromHours(1);

    public string Name => "eval-mark";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        var to = args.Arg(2);
        if (!PsJsonReader.In(to, "running", "failed", "limited")) throw new FactoryException("eval-mark: status must be running, failed or limited");
        var now = clock.GetUtcNow();
        if (j.Node["eval"] is not JsonObject was)
            return to == "running" ? new CommandResult(1, [], [$"factory: {j.Id} is owed no evaluation"]) : CommandResult.Ok();

        var attempts = PsJsonReader.Int(was["attempts"]);
        var cost = EvalCost.Sum(was["costUsd"], args.Named("Cost"));
        var detail = args.Named("Detail");
        if (to == "running")
        {
            if (attempts >= JobEval.MaxAttempts)
            {
                Fail("the runner stopped during its last attempt");
                return new CommandResult(1, [], [$"factory: {j.Id}'s evaluation has had its {JobEval.MaxAttempts} attempts"]);
            }
            files.EnsureDirectory(paths.JobDir(j.Id));
            files.WriteAtomic(Path.Combine(paths.JobDir(j.Id), "eval-facts.json"), Encoding.UTF8.GetBytes(PsJson.Write(Facts(j, now), Environment.NewLine)));
            Set(JobEval.Running, attempts + 1);
        }
        else if (to == "failed")
        {
            if (attempts >= JobEval.MaxAttempts) Fail(detail);
            else Set(JobEval.Pending, attempts, detail);
        }
        else Set(JobEval.Pending, Math.Max(0, attempts - 1), detail, args.Named("ResetsAt") is { Length: > 0 } at ? at : Iso.Format(now + NoResetGiven));
        return CommandResult.Ok();

        void Fail(string why)
        {
            Set(JobEval.Failed, attempts, why);
            session.AddEvent(Events.Create(now, ("job", j.Id), ("kind", "note"), ("detail", $"evaluation failed: {why}")));
        }

        void Set(string status, int tries, string why = "", string? resetsAt = null)
        {
            var e = new JsonObject { ["status"] = status, ["attempts"] = tries, ["at"] = Iso.Format(now) };
            if (why.Length > 0) e["detail"] = why;
            if (resetsAt is not null) e["resetsAt"] = resetsAt;
            if (was["flag"] is { } flag) e["flag"] = flag.DeepClone();
            if (cost is { } usd) e["costUsd"] = PsNumber.Double(usd);
            j.Node["eval"] = e;
            session.Save();
        }
    }

    /// <summary>The snapshot an evaluation is stored with, and what the board and events.jsonl say of how the job got there.</summary>
    private JsonObject Facts(Job j, DateTimeOffset now)
    {
        var facts = new EvalSnapshot(paths, files).Of(j, now);
        facts["flagged"] = (j.Node["flag"] ?? j.Node["eval"]?["flag"])?.DeepClone();
        facts["deepReview"] = j.Node["deepReview"]?.DeepClone();
        var list = ChecklistFile.Read(paths, files);
        var own = list.For(j.Target);
        facts["checklist"] = new JsonArray([.. own.Select(i => (JsonNode)new JsonObject { ["name"] = i.Name, ["lookFor"] = i.LookFor })]);
        // Another app's names, and those that are off: a new item with one of them would be refused.
        facts["checklistTaken"] = new JsonArray([.. list.Items.Except(own).Select(i => (JsonNode)i.Name)]);
        // The person's words and the ids to match against (contract, "Issues"); how a proposal went is of no use to it.
        facts["issues"] = new JsonArray([.. IssuesFile.Read(paths, files).Items.Select(i => (JsonNode)new JsonObject([.. ((string[])["id", "kind", "app", "title", "what", "cause", "belongs", "status", "fix"])
            .Select(k => KeyValuePair.Create(k, i[k]?.DeepClone()))]))]);
        facts["history"] = j.Node["history"]?.DeepClone();
        facts["events"] = new JsonArray([.. PsText.Lines(files.ReadText(paths.EventsPath)).Select(Parse)
            .Where(e => e is not null && PsJsonReader.Is(PsJsonReader.Str(e["job"]), j.Id))]);
        return facts;
    }

    private static JsonObject? Parse(string line)
    {
        try { return JsonNode.Parse(line) as JsonObject; }
        catch (JsonException) { return null; }
    }
}
