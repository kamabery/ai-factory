using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// The board facts an evaluation is stored with (contract, "Evaluations"): the job, its models' cost and tokens from the run logs and the deep review's,
/// and each agent's time and the gate's from events.jsonl. The evaluator is given the same ones.
/// </summary>
public sealed partial class EvalSnapshot(IFactoryPaths paths, IFileStore files)
{
    /// <summary>The snapshot, with <c>rating</c> in its place when there is one.</summary>
    public JsonObject Of(Job j, DateTimeOffset now, string? rating = null)
    {
        var n = j.Node;
        // A discarded job's went with the move, and its evaluation keeps it.
        var flag = (n["flag"] ?? n["eval"]?["flag"]) as JsonObject;
        var (agents, gateMs) = Timings(j.Id);
        var snap = new JsonObject
        {
            ["job"] = j.Id, ["idea"] = n["idea"]?.DeepClone(), ["title"] = n["title"]?.DeepClone(), ["kind"] = n["kind"]?.DeepClone() ?? "feature",
            ["target"] = n["target"]?.DeepClone(), ["rating"] = rating, ["stage"] = n["stage"]?.DeepClone(), ["round"] = n["round"]?.DeepClone(),
            ["flag"] = flag is null ? null : flag["reason"]?.DeepClone(), ["reviews"] = n["reviews"]?.DeepClone(), ["decision"] = n["decision"]?.DeepClone(),
            ["gate"] = GateVerdict(n["gate"] as JsonObject), ["merged"] = n["merged"] is JsonObject m ? m["sha"]?.DeepClone() : null,
            ["costUsd"] = n["costUsd"]?.DeepClone(), ["durationMs"] = n["durationMs"]?.DeepClone(), ["evaluatedAt"] = Iso.Format(now),
            ["models"] = Models(j.Id), ["agents"] = agents, ["gateMs"] = gateMs,
        };
        if (rating is null)
        {
            snap.Remove("rating");
            snap.Remove("evaluatedAt");
        }
        return snap;
    }

    /// <summary>null with no gate, red when a command exited non-zero, else green.</summary>
    private static string? GateVerdict(JsonObject? gate)
    {
        if (gate is null) return null;
        return gate.Any(kv => !PsJsonReader.In(kv.Key, "sha", "at") && PsJsonReader.Text(kv.Value) != "0") ? "red" : "green";
    }

    /// <summary>
    /// Each model's cost and output tokens. A run's last result line carries the session's usage so far (a run woken
    /// again by a background task logs several), so that one is the run's total, as the runner records it.
    /// </summary>
    private JsonObject Models(string id)
    {
        var dir = paths.JobDir(id);
        var acc = new List<(string Model, double Cost, long Tokens)>();
        var runs = files.Files(dir).Where(f => Path.GetDirectoryName(f.Path) == Path.GetFullPath(dir) && RunLog().IsMatch(Path.GetFileName(f.Path)))
            .OrderBy(f => Path.GetFileName(f.Path), StringComparer.OrdinalIgnoreCase);
        foreach (var run in runs)
        {
            var last = PsText.Lines(files.ReadText(run.Path)).LastOrDefault(l => ResultLine().IsMatch(l));
            if (last is null || Parse(last) is not { } r || r["modelUsage"] is not JsonObject usage) continue;
            foreach (var (model, u) in usage)
            {
                var i = acc.FindIndex(a => a.Model == model);
                if (i < 0) { acc.Add((model, 0.0, 0)); i = acc.Count - 1; }
                var cost = u?["costUSD"] is JsonValue c ? PsJsonReader.Number(c) : 0;
                var tokens = u?["outputTokens"] is JsonValue t ? (long)PsJsonReader.Number(t) : 0;
                acc[i] = (model, Math.Round(acc[i].Cost + cost, 4), acc[i].Tokens + tokens);
            }
        }
        var models = new JsonObject();
        foreach (var (model, cost, tokens) in acc) models[model] = new JsonObject { ["costUsd"] = PsNumber.Double(cost), ["outputTokens"] = tokens };
        return models;
    }

    /// <summary>Each agent's time per round (agent-start to agent-stop), and the gate's (the move into gate to its gate event).</summary>
    private (JsonArray Agents, JsonNode? GateMs) Timings(string id)
    {
        var open = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        var agents = new List<(string Key, JsonObject Row)>();
        long? gateMs = null;
        DateTimeOffset? gateAt = null;
        foreach (var line in PsText.Lines(files.ReadText(paths.EventsPath)))
        {
            if (Parse(line) is not { } e || !PsJsonReader.Is(PsJsonReader.Str(e["job"]), id)) continue;
            var key = $"{PsJsonReader.Text(e["agent"])}|{PsJsonReader.Text(e["round"])}";
            var ts = DateTimeOffset.Parse(PsJsonReader.Text(e["ts"]), CultureInfo.InvariantCulture);
            switch (PsJsonReader.Text(e["kind"]).ToLowerInvariant())
            {
                case "agent-start":
                    open[key] = ts;
                    break;
                case "agent-stop" when open.Remove(key, out var start):
                    var row = agents.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase)).Row;
                    if (row is null)
                    {
                        row = new JsonObject { ["agent"] = e["agent"]?.DeepClone(), ["round"] = e["round"]?.DeepClone(), ["ms"] = 0L };
                        agents.Add((key, row));
                    }
                    row["ms"] = (long)row["ms"]! + Ms(start, ts);
                    break;
                case "stage" when PsJsonReader.Is(PsJsonReader.Str(e["to"]), Stages.Gate):
                    gateAt = ts;
                    break;
                case "gate" when gateAt is { } at:
                    gateMs = (gateMs ?? 0) + Ms(at, ts);
                    gateAt = null;
                    break;
            }
        }
        return (new JsonArray([.. agents.Select(a => (JsonNode)a.Row)]), gateMs is { } g ? JsonValue.Create(g) : null);
    }

    private static long Ms(DateTimeOffset from, DateTimeOffset to) => (long)Math.Round((to - from).TotalMilliseconds);

    private static JsonObject? Parse(string line)
    {
        try { return JsonNode.Parse(line) as JsonObject; }
        catch (JsonException) { return null; }
    }

    [GeneratedRegex(@"^(run-.*|deep-review)\.jsonl$", RegexOptions.IgnoreCase)] private static partial Regex RunLog();
    [GeneratedRegex(@"""type""\s*:\s*""result""")] private static partial Regex ResultLine();
}
