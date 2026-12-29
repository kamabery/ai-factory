using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>Closes the issues that have been fixed (contract, "Issues", "Closing"): by their job's merge, or by a merged PR that says <c>Fixes ISS-n</c>.</summary>
public sealed partial class IssueSync(IFactoryPaths paths, IFileStore files, IGitHub github, IDotEnv dotEnv)
{
    /// <summary>The repo a factory issue is fixed in, unless .env says another.</summary>
    private const string FactorySource = "kamabery/ai-factory";

    /// <summary>What it closed or opened, a line each.</summary>
    public IReadOnlyList<string> Run(IssueList list, IBoardSession session, string at)
    {
        var done = new List<string>();
        foreach (var i in list.Items.Where(i => IssueList.Status(i) == IssueList.Fixing).ToList()) Job(list, session, i, at, done);
        var open = list.Items.Where(i => IssueList.Status(i) is not (IssueList.Fixed or IssueList.Dismissed)).ToList();
        if (open.Count == 0) return done;
        var repos = open.Select(IssueList.App).Append(dotEnv.Get("FACTORY_TEMPLATES_REPO")).Append(dotEnv.Get("FACTORY_SOURCE_REPO") ?? FactorySource)
            .Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var repo in repos)
        {
            // One the credential cannot read is skipped: its issues are marked by hand.
            var res = github.Send(HttpMethod.Get, $"/repos/{repo}/pulls?state=closed&sort=updated&direction=desc&per_page=50");
            // No answer at all: the others would each wait as long, under the board's lock.
            if (res.Status == 0) break;
            if (res.Status != 200) continue;
            foreach (var pr in (res.Body as JsonArray ?? []).OfType<JsonObject>()) Merged(list, pr, done);
        }
        return done;
    }

    private void Job(IssueList list, IBoardSession session, JsonObject i, string at, List<string> done)
    {
        var id = IssueList.Id(i);
        var job = PsJsonReader.Text(i["job"]);
        var j = session.Board.Jobs().FirstOrDefault(b => PsJsonReader.Is(b.Id, job));
        // A job purged from the board left its evaluation, which says whether it was merged.
        var merged = j is null ? Evaluation(job)?["merged"] : j.Node["merged"];
        if (j is null ? merged is not null : PsJsonReader.Is(j.Stage, Stages.Done))
        {
            var by = PsJsonReader.Str(j?.Node["pr"]?["url"]) ?? job;
            list.Fix(id, by);
            done.Add($"{id} fixed by {by}");
        }
        else if (j is null || PsJsonReader.Is(j.Stage, Stages.Discarded))
        {
            list.Drop(id, at);
            done.Add($"{id} open: {job} was discarded");
        }
    }

    private static void Merged(IssueList list, JsonObject pr, List<string> done)
    {
        if (Iso.Parse(PsJsonReader.Str(pr["merged_at"])) is not { } mergedAt) return;
        foreach (Match m in Fixes().Matches($"{PsJsonReader.Str(pr["title"])}\n{PsJsonReader.Str(pr["body"])}"))
        {
            var i = list.Items.FirstOrDefault(x => PsJsonReader.Is(IssueList.Id(x), m.Groups[1].Value));
            if (i is null || IssueList.Status(i) is IssueList.Fixed or IssueList.Dismissed) continue;
            // An older PR is what it came back after.
            if (Iso.Parse(PsJsonReader.Str(i["openedAt"])) is { } opened && mergedAt < opened) continue;
            var url = PsJsonReader.Text(pr["html_url"]);
            list.Fix(IssueList.Id(i), url);
            done.Add($"{IssueList.Id(i)} fixed by {url}");
        }
    }

    private JsonObject? Evaluation(string job)
    {
        try { return files.ReadText(Path.Combine(paths.Home, "evals", $"{job}.json")) is { } t ? JsonNode.Parse(t) as JsonObject : null; }
        catch (JsonException) { return null; }
    }

    [GeneratedRegex(@"\bfix(?:es|ed)?\s+(ISS-\d+)\b", RegexOptions.IgnoreCase)] private static partial Regex Fixes();
}
