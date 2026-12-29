using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Factory.Core;

/// <summary>
/// The deep review's answer (contract, "The deep review"): the schema it is held to, and the file it becomes. The model says what
/// it found; which of it sends the job back is decided here.
/// </summary>
public sealed record DeepReview(IReadOnlyList<DeepFinding> Findings, IReadOnlyList<(string Item, string Result, string Read)> Checklist)
{
    private static readonly string[] Effects = ["loses-data", "stuck", "other-persons-data", "spec-not-met", DeepFinding.NoHarm];
    private static readonly string[] Results = ["looked-at", "not-applicable", "failed"];

    public string Verdict => Findings.Any(f => f.Blocks) ? "CHANGES" : "PASS";

    /// <summary>Whether a change is only documentation: every path is markdown or under <c>docs/</c>.</summary>
    public static bool OnlyDocumentation(IReadOnlyList<string> changed) =>
        changed.Count > 0 && changed.All(p => p.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || p.StartsWith("docs/", StringComparison.OrdinalIgnoreCase));

    /// <summary>The JSON schema of the answer (<c>--json-schema</c>): one required answer for every checklist item, by name.</summary>
    public static JsonObject Schema(IReadOnlyList<ChecklistItem> items) => Obj(new()
    {
        ["findings"] = new JsonObject
        {
            ["type"] = "array",
            ["items"] = Obj(new()
            {
                ["file"] = Text("The file, from the repo's root"),
                ["line"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 },
                ["summary"] = Text("What is wrong, in one sentence"),
                ["scenario"] = Text("What the user does, and what then goes wrong"),
                ["fix"] = Text("The change that would put it right"),
                ["causedByDiff"] = Bool("Whether this diff causes it, and not code that was there before"),
                ["normalUse"] = Bool("True when one person using the app normally can hit it. Going on working while a request is still running is normal use: "
                    + "typing the next thing, clicking elsewhere, opening another item. False when it takes a second device or tab, an expired or changed "
                    + "session, an outage, or a deploy at that moment"),
                ["effect"] = OneOf(Effects, "What it does to that person: they lose data or something they typed; they are stuck or cannot open something; they see or "
                    + "change another person's data; something the spec asks for does not work; or none of these"),
                ["item"] = Text("The checklist item it falls under, or an empty string"),
            }),
        },
        // Each name once, and what it means is in the checklist file: this is on claude's command line, which Windows caps.
        ["checklist"] = new JsonObject
        {
            ["type"] = "object", ["description"] = "One answer for each item of the checklist, by its name",
            ["required"] = new JsonArray([.. items.Select(i => (JsonNode)i.Name)]),
            ["additionalProperties"] = Obj(new()
            {
                ["result"] = OneOf(Results, "Whether the item was looked at, does not apply, or failed"),
                ["read"] = Text("What was read to answer it"),
            }),
        },
    });

    /// <summary>The answer, or a refusal that says what is wrong with it.</summary>
    public static DeepReview Read(JsonObject? answer, IReadOnlyList<ChecklistItem> items)
    {
        try
        {
            var given = answer!["checklist"]!.AsObject();
            var left = items.Where(i => given[i.Name] is null).Select(i => i.Name).ToList();
            if (left.Count > 0) throw new FactoryException($"the review left out {string.Join(", ", left)}");
            return new([.. answer["findings"]!.AsArray().Select(f => Finding(f!.AsObject()))],
                [.. items.Select(i => (i.Name, One(given[i.Name]!["result"], Results), (string)given[i.Name]!["read"]!))]);
        }
        catch (Exception e) when (e is NullReferenceException or InvalidOperationException or FormatException or JsonException)
        {
            throw new FactoryException($"the review's answer is out of shape: {e.Message}");
        }
    }

    /// <summary>review-deep.md. <paramref name="fromTemplate"/> holds the paths a template put there: what is found in them is a template gap too.</summary>
    public string Markdown(string job, int round, IReadOnlyCollection<string> fromTemplate)
    {
        var gaps = Findings.Where(f => fromTemplate.Contains(f.File, StringComparer.OrdinalIgnoreCase));
        var md = new StringBuilder($"Verdict: {Verdict}\n\n# deep review: {job} — round {round}\n");
        Section("Findings", Findings.Where(f => f.Blocks));
        Section("Notes", Findings.Where(f => !f.Blocks));
        md.Append("\n## Checklist\n| Item | Result | What was read |\n| --- | --- | --- |\n");
        foreach (var (item, result, read) in Checklist) md.Append($"| `{item}` | {result.Replace('-', ' ')} | {OneLine(read).Replace("|", "\\|", StringComparison.Ordinal)} |\n");
        Section("Template gaps", gaps);
        return md.ToString();

        void Section(string name, IEnumerable<DeepFinding> findings)
        {
            var lines = findings.Select(Bullet).ToList();
            md.Append($"\n## {name}\n{(lines.Count == 0 ? "None." : string.Join("\n", lines))}\n");
        }
    }

    private static string Bullet(DeepFinding f)
    {
        string[] tags = [.. new[] { f.Item.Length > 0 ? $"`{f.Item}`" : "", f.Effect == DeepFinding.NoHarm ? "" : f.Effect.Replace('-', ' ') }.Where(t => t.Length > 0)];
        return $"- `{f.File}:{f.Line}`{(tags.Length > 0 ? $" ({string.Join(", ", tags)})" : "")}: {Sentence(f.Summary)} {Sentence(f.Scenario)} **Fix:** {OneLine(f.Fix)}";
    }

    private static DeepFinding Finding(JsonObject f)
    {
        var file = (string)f["file"]!;
        var line = (int)f["line"]!;
        if (file.Length == 0 || line < 1) throw new FormatException("a finding names no file and line");
        return new(file.Replace('\\', '/'), line, (string)f["summary"]!, (string)f["scenario"]!, (string)f["fix"]!, (bool)f["causedByDiff"]!, (bool)f["normalUse"]!,
            One(f["effect"], Effects), (string)f["item"]!);
    }

    private static string One(JsonNode? value, string[] of) =>
        (string)value! is var v && of.Contains(v) ? v : throw new FormatException($"'{v}' is not one of {string.Join(", ", of)}");

    private static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    private static string Sentence(string text) => OneLine(text) is var s && s.Length > 0 && !".!?".Contains(s[^1]) ? s + "." : s;

    private static JsonObject Obj(JsonObject properties) => new()
    {
        ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)p.Key)]), ["additionalProperties"] = false,
    };

    private static JsonObject Text(string what) => new() { ["type"] = "string", ["description"] = what };
    private static JsonObject Bool(string what) => new() { ["type"] = "boolean", ["description"] = what };
    private static JsonObject OneOf(string[] values, string what) => new() { ["enum"] = new JsonArray([.. values.Select(v => (JsonNode)v)]), ["description"] = what };
}
