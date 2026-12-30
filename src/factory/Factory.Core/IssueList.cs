using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// The issues (contract, "Issues"): what was found wrong after a merge, one entry each until it is fixed. It holds the rules of what may happen
/// to one; <c>issues.json</c> is its text.
/// </summary>
public sealed partial class IssueList
{
    public const string Open = "open", Writing = "writing", Asking = "asking", Proposed = "proposed", Fixing = "fixing", Fixed = "fixed", Dismissed = "dismissed";
    public static readonly string[] Kinds = ["template", "factory", "app", "outside", "unsure"];

    /// <summary>A second failure to write a proposal is the last.</summary>
    public const int MaxAttempts = 2;

    /// <summary>How long after a usage limit resets a proposal is due again.</summary>
    private static readonly TimeSpan AfterReset = TimeSpan.FromMinutes(2);
    private const int MaxTitle = 100;

    private readonly List<JsonObject> _issues = [];
    private int _last;

    public static IssueList Parse(string? json)
    {
        var list = new IssueList();
        if (string.IsNullOrWhiteSpace(json)) return list;
        try
        {
            var o = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("it is not an object");
            list._issues.AddRange((o["issues"] as JsonArray ?? []).OfType<JsonObject>().Select(i => i.DeepClone().AsObject()));
            list._last = list._issues.Select(i => Number(Id(i))).Append(o["last"] is JsonValue v ? (int)PsJsonReader.Number(v) : 0).Max();
        }
        catch (JsonException e) { throw new FactoryException($"issue refused: issues.json cannot be read, so nothing was changed; repair or restore it ({e.Message})"); }
        return list;
    }

    public JsonObject View() => new() { ["issues"] = new JsonArray([.. _issues.Select(i => i.DeepClone())]), ["last"] = _last };

    public string ToJson() => PsJson.Write(View(), Environment.NewLine);

    public IReadOnlyList<JsonObject> Items => _issues;

    /// <summary>What an evaluation found is held back from the board until this many jobs have met it.</summary>
    public const int ShownAtJobs = 3;

    /// <summary>Whether the board does not show it yet. Never one that is serious, that is not open or was closed or worked on before (<c>shown</c>), or that the person reported or led to.</summary>
    public static bool Held(JsonObject i) => Status(i) == Open && PsJsonReader.Text(i["by"]).StartsWith("J-", StringComparison.Ordinal)
        && Jobs(i).Count() < ShownAtJobs && i["serious"] is null && !PsJsonReader.Truthy(i["shown"]);

    /// <summary>It cannot wait for its third job.</summary>
    public void Serious(string id, string why)
    {
        var i = Find(id);
        if (why.Trim().Length == 0) throw new FactoryException("issue refused: say why it is serious");
        i["serious"] = why.Trim();
    }

    public JsonObject Find(string id) => Known(id) ?? throw new FactoryException($"issue refused: there is no issue {id}");

    /// <summary>The issue, by its id or by that of one that was joined into it: a PR or an evaluation may still name that.</summary>
    public JsonObject? Known(string id) => _issues.Find(i => PsJsonReader.Is(Id(i), id)) ?? _issues.Find(i => Was(i).Any(w => PsJsonReader.Is(Id(w), id)));

    private static IEnumerable<JsonObject> Was(JsonObject i) => (i["was"] as JsonArray ?? []).OfType<JsonObject>();

    /// <summary>Since when <paramref name="i"/> is open as <paramref name="id"/>: for the id of one joined into it, no earlier than that one was opened.</summary>
    public static string? OpenedAt(JsonObject i, string id)
    {
        var own = PsJsonReader.Str(i["openedAt"]);
        var was = Was(i).Where(w => PsJsonReader.Is(Id(w), id)).Select(w => PsJsonReader.Str(w["openedAt"])).FirstOrDefault();
        return string.CompareOrdinal(was, own) > 0 ? was : own;
    }

    public static string Id(JsonObject i) => PsJsonReader.Text(i["id"]);
    public static string Status(JsonObject i) => PsJsonReader.Text(i["status"]);
    public static string Kind(JsonObject i) => PsJsonReader.Text(i["kind"]);
    public static string? App(JsonObject i) => PsJsonReader.Str(i["app"]);

    /// <summary>The person's issue, in their own words.</summary>
    public string Add(string text, string kind, string? app, string? job, string at)
    {
        text = text.Trim();
        if (text.Length == 0) throw new FactoryException("issue refused: say what is wrong");
        if (kind == "outside" || !Kinds.Contains(kind)) throw new FactoryException($"issue refused: '{kind}' is not template, factory, app or unsure");
        var first = Sentence().Split(text)[0].Trim().TrimEnd('.');
        return Put(new() { ["kind"] = kind, ["app"] = AppFor(kind, app), ["title"] = Short(first), ["what"] = text, ["by"] = "human", ["jobs"] = JobsOf(job, "reported by you") }, at);
    }

    /// <summary>One bullet of <paramref name="job"/>'s evaluation; what it did.</summary>
    public string Record(IssueAdvice advice, string job, string at)
    {
        if (advice.Id is null)
            return $"added {Put(new()
            {
                ["kind"] = advice.Kind, ["app"] = null, ["title"] = Short(advice.Title!), ["what"] = advice.What, ["cause"] = advice.Cause, ["belongs"] = advice.Belongs,
                ["by"] = job, ["jobs"] = JobsOf(job, advice.Here), ["serious"] = advice.Serious,
            }, at)}: {advice.Title}";
        var i = Find(advice.Id);
        AddJob(i, job, advice.Here);
        if (advice.Serious is not null) i["serious"] = advice.Serious;
        if (Status(i) != Fixed) return $"{Id(i)} met again";
        Reopened(i, at);
        i["again"] = true;
        return $"{Id(i)} came back";
    }

    /// <summary>Asks for a proposal. Nobody here can fix an outside one.</summary>
    public void Propose(string id, string at)
    {
        var i = In(id, "propose", Open);
        if (Kind(i) == "outside") throw new FactoryException($"issue refused: {Id(i)} is outside our control");
        i["proposal"] = null;
        i["said"] = new JsonArray();
        Write(i, at);
    }

    /// <summary>The person's answer to a question, or what they want changed: the proposal is written again.</summary>
    public void Say(string id, string text, string at)
    {
        var i = In(id, "say", Asking, Proposed);
        if (text.Trim().Length == 0) throw new FactoryException("issue refused: say what should be different");
        if (i["said"] is not JsonArray said) i["said"] = said = [];
        said.Add(text.Trim());
        Write(i, at);
    }

    public void Reject(string id)
    {
        var i = In(id, "reject", Asking, Proposed);
        OpenAgain(i);
        foreach (var k in (string[])["proposal", "ask", "try"]) i[k] = null;
        i["said"] = new JsonArray();
    }

    /// <summary>The runner takes it: one more attempt. Null, and open again, when runners that died have used them all.</summary>
    public JsonObject? Start(string id, string at)
    {
        var i = In(id, "start", Writing);
        var t = Try(i);
        var tries = PsJsonReader.Int(t["attempts"]);
        if (tries >= MaxAttempts)
        {
            Fail(id, "the runner stopped during its last attempt", null, at);
            return null;
        }
        i["try"] = new JsonObject { ["attempts"] = tries + 1, ["running"] = true, ["at"] = at, ["detail"] = t["detail"]?.DeepClone(), ["costUsd"] = t["costUsd"]?.DeepClone() };
        return i;
    }

    /// <summary>What the issue-fixer found: a question, a fix, or that there is nothing to change, which the person decides.
    /// <paramref name="spec"/> is the hash of the spec that was checked. Returns the template issue it added, if any.</summary>
    public string? Take(string id, IssueProposal p, string? spec, double? cost, string at)
    {
        var i = In(id, "proposed", Writing);
        Settle(i, cost);
        i["ask"] = p.Ask;
        if (p.Ask is not null)
        {
            i["status"] = Asking;
            return null;
        }
        if (p.Close is not null)
        {
            i["proposal"] = new JsonObject { ["fix"] = p.Fix, ["changes"] = new JsonArray(), ["size"] = "", ["person"] = null, ["spec"] = null, ["close"] = p.Close, ["shows"] = p.Shows };
            i["status"] = Proposed;
            return null;
        }
        i["cause"] = p.Cause;
        i["belongs"] = p.Belongs;
        i["from"] = p.From;
        if (Kind(i) == "unsure")
        {
            if (p.Kind is not ("template" or "factory")) throw new FactoryException("issue refused: proposal.md has no '- Kind: template' or '- Kind: factory' line, and nobody knew which this is");
            i["kind"] = p.Kind;
            if (p.Kind == "factory")
            {
                // It was read in the templates' clone, which cannot show the factory's cause: read again, in the factory's own.
                i["cause"] = i["belongs"] = i["from"] = null;
                Write(i, at);
                return null;
            }
        }
        i["proposal"] = new JsonObject { ["fix"] = p.Fix, ["changes"] = new JsonArray([.. p.Changes.Select(c => (JsonNode)c)]),
            ["unchecked"] = new JsonArray([.. (p.Unchecked ?? []).Select(c => (JsonNode)c)]), ["size"] = p.Size, ["cost"] = p.Cost, ["person"] = p.Person, ["spec"] = spec };
        i["status"] = Proposed;
        if (p.Templates is null || Kind(i) != "app" || i["also"] is not null) return null;
        var also = Put(new()
        {
            ["kind"] = "template", ["app"] = null, ["title"] = Short(p.Templates), ["what"] = PsJsonReader.Text(i["what"]), ["cause"] = p.Cause,
            ["belongs"] = "template-projects, where the app's copy came from", ["by"] = Id(i), ["jobs"] = JobsOf(p.From, $"found through {Id(i)} on {App(i)}"),
        }, at);
        i["also"] = also;
        return also;
    }

    /// <summary>A failed attempt: tried once more, then open again with why. True when that was the last.</summary>
    public bool Fail(string id, string why, double? cost, string at)
    {
        var i = In(id, "failed", Writing);
        var last = PsJsonReader.Int(Try(i)["attempts"]) >= MaxAttempts;
        Settle(i, cost);
        i["try"]!["detail"] = why;
        i["try"]!["at"] = at;
        if (last) OpenAgain(i);
        return last;
    }

    /// <summary>A usage limit is no attempt: due again after <paramref name="resetsAt"/>.</summary>
    public void Limit(string id, string detail, string resetsAt, double? cost)
    {
        var i = In(id, "limited", Writing);
        Settle(i, cost);
        i["try"]!["attempts"] = Math.Max(0, PsJsonReader.Int(i["try"]!["attempts"]) - 1);
        i["try"]!["detail"] = detail;
        i["try"]!["resetsAt"] = resetsAt;
    }

    /// <summary>
    /// The issue whose proposal is due, oldest request first, or null. The runner asks only while none of its own runs, so one still running
    /// was left by a runner that died.
    /// </summary>
    public string? Due(DateTimeOffset now) => _issues.Where(i => Status(i) == Writing)
        .Where(i => Iso.Parse(PsJsonReader.Str(Try(i)["resetsAt"])) is not { } at || now >= at + AfterReset)
        .OrderBy(i => PsJsonReader.Str(Try(i)["at"]), StringComparer.Ordinal).ThenBy(i => Number(Id(i))).Select(Id).FirstOrDefault();

    /// <summary>Refuses what <see cref="Approve"/> would.</summary>
    public JsonObject Approvable(string id)
    {
        var i = In(id, "approve", Proposed);
        if (i["proposal"]?["close"] is not null) throw new FactoryException($"issue refused: {Id(i)}'s proposal has nothing to build; mark it fixed or dismiss it");
        if (Kind(i) == "factory") throw new FactoryException($"issue refused: {Id(i)} is the factory's own, which a human session fixes");
        return i["proposal"]?["person"] is null ? i : throw new FactoryException($"issue refused: no job may make {Id(i)}'s fix: {PsJsonReader.Text(i["proposal"]!["person"])}");
    }

    public void Approve(string id, string job)
    {
        var i = Approvable(id);
        i["status"] = Fixing;
        i["job"] = job;
    }

    public void Fix(string id, string by)
    {
        var i = Unsettled(id, "fixed");
        if (by.Trim().Length == 0) throw new FactoryException("issue refused: say what fixed it");
        Close(i, Fixed, by.Trim());
        i["again"] = false;
    }

    /// <summary>Refuses a change by hand while a job builds the fix: the job's end is what closes the issue or opens it.</summary>
    public void RequireNoJob(string id)
    {
        var i = Find(id);
        if (Status(i) == Fixing) throw new FactoryException($"issue refused: {PsJsonReader.Text(i["job"])} is building its fix: its merge marks {Id(i)} fixed, and discarding it opens it again");
    }

    public void Dismiss(string id, string why)
    {
        var i = Unsettled(id, "dismiss");
        if (why.Trim().Length == 0) throw new FactoryException("issue refused: say why it is dismissed");
        Close(i, Dismissed, why.Trim());
    }

    public void Reopen(string id, string at) => Reopened(In(id, "reopen", Fixed, Dismissed), at);

    /// <summary>Its job was discarded: nobody is on it any more.</summary>
    public void Drop(string id, string at) => Reopened(In(id, "sync", Fixing), at);

    /// <summary>They are the same problem: <paramref name="into"/> keeps its words and gets the other's jobs.</summary>
    public void Join(string id, string into)
    {
        var (from, to) = (In(id, "join", Open), Unsettled(into, "join"));
        if (ReferenceEquals(from, to)) throw new FactoryException($"issue refused: {Id(from)} is that issue");
        if (Kind(from) != Kind(to) || !PsJsonReader.Is(App(from), App(to))) throw new FactoryException($"issue refused: {Id(from)} and {Id(to)} are not of the same kind and app");
        foreach (var j in Jobs(from)) AddJob(to, PsJsonReader.Text(j["job"]), PsJsonReader.Text(j["note"]));
        foreach (var other in _issues.Where(o => PsJsonReader.Is(PsJsonReader.Str(o["also"]), Id(from)))) other["also"] = Id(to);
        to["was"] = new JsonArray([.. Was(to).Append(new JsonObject { ["id"] = Id(from), ["openedAt"] = from["openedAt"]?.DeepClone() }).Concat(Was(from)).Select(w => w.DeepClone())]);
        if (!Held(from)) to["shown"] = true;
        if (to["serious"] is null) to["serious"] = from["serious"]?.DeepClone();
        _issues.Remove(from);
    }

    /// <summary>One entry of the one-time sort (contract: <c>issue import</c>).</summary>
    public string Import(JsonObject e, string at)
    {
        string Need(string k) => PsJsonReader.Str(e[k]) is { Length: > 0 } v ? v : throw new FactoryException($"issue refused: an entry to import has no {k}");
        var kind = Need("kind");
        if (!Kinds.Contains(kind)) throw new FactoryException($"issue refused: '{kind}' is not a kind of issue");
        var status = PsJsonReader.Str(e["status"]) ?? Open;
        if (status is not (Open or Fixed or Dismissed)) throw new FactoryException($"issue refused: an entry to import is {Open}, {Fixed} or {Dismissed}, not '{status}'");
        var jobs = (e["jobs"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var id = Put(new()
        {
            ["kind"] = kind, ["app"] = AppFor(kind, PsJsonReader.Str(e["app"])), ["title"] = Short(Need("title")), ["what"] = Need("what"), ["cause"] = PsJsonReader.Str(e["cause"]),
            ["belongs"] = PsJsonReader.Str(e["belongs"]), ["by"] = jobs.Count > 0 ? PsJsonReader.Text(jobs[0]["job"]) : "human", ["jobs"] = new JsonArray(),
        }, at);
        var i = Find(id);
        foreach (var j in jobs) AddJob(i, PsJsonReader.Text(j["job"]), PsJsonReader.Text(j["note"]));
        if (status != Open) Close(i, status, Need("fix"));
        return id;
    }

    private string Put(JsonObject given, string at)
    {
        var id = $"ISS-{++_last}";
        var i = new JsonObject { ["id"] = id };
        foreach (var k in (string[])["kind", "app", "title", "what", "cause", "belongs", "from", "by", "jobs"]) i[k] = given[k]?.DeepClone();
        i["status"] = Open;
        i["openedAt"] = at;
        i["again"] = false;
        foreach (var k in (string[])["job", "fix", "also"]) i[k] = null;
        i["said"] = new JsonArray();
        foreach (var k in (string[])["ask", "proposal", "try"]) i[k] = null;
        i["serious"] = given["serious"]?.DeepClone();
        i["shown"] = false;
        _issues.Add(i);
        return id;
    }

    private JsonObject In(string id, string what, params ReadOnlySpan<string> statuses)
    {
        var i = Find(id);
        return statuses.Contains(Status(i)) ? i : throw new FactoryException($"issue refused: {what} needs {Id(i)} {string.Join(" or ", statuses)}, and it is {Status(i)}");
    }

    private JsonObject Unsettled(string id, string what) => In(id, what, Open, Writing, Asking, Proposed, Fixing);

    private static JsonObject Try(JsonObject i) => i["try"] as JsonObject ?? [];

    private static void Write(JsonObject i, string at)
    {
        i["status"] = Writing;
        i["ask"] = null;
        i["try"] = new JsonObject { ["attempts"] = 0, ["running"] = false, ["at"] = at, ["costUsd"] = Try(i)["costUsd"]?.DeepClone() };
    }

    private static void Settle(JsonObject i, double? cost)
    {
        var t = Try(i).DeepClone().AsObject();
        t["running"] = false;
        if (cost is { } usd) t["costUsd"] = Math.Round((t["costUsd"] is JsonValue had ? PsJsonReader.Number(had) : 0) + usd, 4);
        i["try"] = t;
    }

    private static void Close(JsonObject i, string status, string fix)
    {
        i["status"] = status;
        i["fix"] = fix;
        i["ask"] = null;
    }

    /// <summary>The person has seen it, so the board keeps it.</summary>
    private static void OpenAgain(JsonObject i)
    {
        i["status"] = Open;
        i["shown"] = true;
    }

    private static void Reopened(JsonObject i, string at)
    {
        OpenAgain(i);
        i["openedAt"] = at;
        foreach (var k in (string[])["job", "fix", "ask", "proposal", "try"]) i[k] = null;
        i["said"] = new JsonArray();
    }

    public static IEnumerable<JsonObject> Jobs(JsonObject i) => (i["jobs"] as JsonArray ?? []).OfType<JsonObject>();

    private static void AddJob(JsonObject i, string job, string note)
    {
        if (Jobs(i).Any(j => PsJsonReader.Is(PsJsonReader.Str(j["job"]), job))) return;
        if (i["jobs"] is not JsonArray jobs) i["jobs"] = jobs = [];
        jobs.Add(new JsonObject { ["job"] = job, ["note"] = note });
    }

    private static JsonArray JobsOf(string? job, string note) => string.IsNullOrEmpty(job) ? [] : [new JsonObject { ["job"] = job, ["note"] = note }];

    private static string? AppFor(string kind, string? app)
    {
        if (kind != "app") return null;
        return SpecText.TargetError(app) is null ? app : throw new FactoryException("issue refused: name the app it is in (owner/name)");
    }

    private static string Short(string title)
    {
        var line = Space().Replace(title.Trim(), " ");
        return line.Length <= MaxTitle ? line : line[..(MaxTitle - 1)].TrimEnd() + "…";
    }

    private static int Number(string id) => int.TryParse(id.AsSpan(Math.Min(4, id.Length)), out var n) ? n : 0;

    [GeneratedRegex(@"(?<=[.!?])\s|\r?\n")] private static partial Regex Sentence();
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
}
