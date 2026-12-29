using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// What the deep review must never skip (contract, "The checklist"): the standard items, with the person's and the evaluations'
/// changes over them, which are what <c>checklist.json</c> holds. An evaluation's rewords and removals wait as proposals.
/// </summary>
public sealed partial class Checklist
{
    public const int MaxLine = 300;

    /// <summary>Every item is on the deep review's command line, which Windows caps, and is one more thing a review must answer.</summary>
    public const int MaxItems = 40;
    private const int MaxName = 40;

    /// <summary>The added items, and the standard ones that were changed.</summary>
    private readonly List<ChecklistItem> _changed = [];
    private readonly List<ChecklistProposal> _proposals = [];

    /// <summary>The highest proposal number ever given. A decided one's is not used again: a page may still show it.</summary>
    private int _last;

    /// <summary>The state file's text; nothing added when there is none. One that cannot be read is refused, or the next change would write over it.</summary>
    public static Checklist Parse(string? json)
    {
        var c = new Checklist();
        JsonObject? o = null;
        if (!string.IsNullOrWhiteSpace(json))
        {
            try { o = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("it is not an object"); }
            catch (JsonException e) { throw new FactoryException($"checklist refused: checklist.json cannot be read, so nothing was changed; repair or restore it ({e.Message})"); }
        }
        foreach (var i in (o?["items"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var name = PsJsonReader.Text(i["name"]);
            c._changed.Add(new(name, PsJsonReader.Text(i["lookFor"]), PsJsonReader.Str(i["app"]), PsJsonReader.Truthy(i["on"]), IsStandard(name),
                PsJsonReader.Str(i["by"]), PsJsonReader.Str(i["reason"]), PsJsonReader.Str(i["at"])));
        }
        foreach (var p in (o?["proposals"] as JsonArray ?? []).OfType<JsonObject>())
            c._proposals.Add(new(PsJsonReader.Text(p["id"]), PsJsonReader.Text(p["change"]), PsJsonReader.Text(p["name"]), PsJsonReader.Str(p["lookFor"]),
                PsJsonReader.Text(p["reason"]), PsJsonReader.Text(p["by"]), PsJsonReader.Text(p["at"])));
        c._last = c._proposals.Select(p => int.TryParse(p.Id.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .Append(o?["lastProposal"] is JsonValue last ? (int)PsJsonReader.Number(last) : 0).Max();
        return c;
    }

    /// <summary>Every item, on or off: the standard ones in their order, then the added ones, oldest first.</summary>
    public IReadOnlyList<ChecklistItem> Items =>
        [.. StandardChecklist.Items.Select(s => _changed.Find(i => i.Name == s.Name) ?? s), .. _changed.Where(i => !i.Standard)];

    public IReadOnlyList<ChecklistProposal> Proposals => _proposals;

    /// <summary>The items a review of <paramref name="app"/> gets.</summary>
    public IReadOnlyList<ChecklistItem> For(string? app) =>
        [.. Items.Where(i => i.On && (i.App is null || string.Equals(i.App, app, StringComparison.OrdinalIgnoreCase)))];

    public void Add(ChecklistItem item)
    {
        if (item.Name.Length > MaxName || !NamePattern().IsMatch(item.Name))
            throw new FactoryException($"checklist refused: '{item.Name}' is not a checklist name (lower case words joined by -, at most {MaxName} characters)");
        if (item.App is not null && !AppPattern().IsMatch(item.App)) throw new FactoryException($"checklist refused: '{item.App}' is not an app (owner/name)");
        if (Items.Any(i => i.Name == item.Name)) throw new FactoryException($"checklist refused: {item.Name} is already on the checklist");
        if (Items.Count >= MaxItems) throw new FactoryException($"checklist refused: the checklist has {MaxItems} items, and that is the most one review can be given; remove one first");
        _changed.Add(item with { LookFor = Line(item.LookFor), On = true, Standard = false });
    }

    public void Reword(string name, string lookFor, string by, string? reason, string at) =>
        Put(Find(name) with { LookFor = Line(lookFor), By = by, Reason = reason, At = at });

    /// <summary>Its reason stays the one of whoever wrote it, so so does its <c>by</c>.</summary>
    public void Turn(string name, bool on, string by, string at)
    {
        var item = Find(name);
        Put(item with { On = on, By = item.By ?? by, At = at });
    }

    /// <summary>Takes an added item off, with what was proposed about it. A standard one can only be turned off.</summary>
    public void Remove(string name)
    {
        if (Find(name).Standard) throw new FactoryException($"checklist refused: {name} is a standard item; turn it off instead");
        _changed.RemoveAll(i => i.Name == name);
        _proposals.RemoveAll(p => p.Name == name);
    }

    /// <summary>Keeps a reword or a removal for a human to decide; its id.</summary>
    public string Propose(ChecklistAdvice advice, string by, string at)
    {
        Find(advice.Name);
        var line = advice.LookFor is { } text ? Line(text) : null;
        var id = $"C-{++_last}";
        _proposals.Add(new(id, advice.Change, advice.Name, line, advice.Why, by, at));
        return id;
    }

    public ChecklistProposal Accept(string id, string at)
    {
        var p = Proposal(id);
        if (p.Change == "reword") Reword(p.Name, p.LookFor ?? "", p.By, p.Reason, at);
        else if (Find(p.Name).Standard) Put(Find(p.Name) with { On = false, By = p.By, Reason = p.Reason, At = at });
        else Remove(p.Name);
        _proposals.Remove(p);
        return p;
    }

    public ChecklistProposal Reject(string id)
    {
        var p = Proposal(id);
        _proposals.Remove(p);
        return p;
    }

    /// <summary>The state file: the changes alone, so a new factory's standard items reach a list nobody touched.</summary>
    public string ToJson() => PsJson.Write(new JsonObject
    {
        ["items"] = new JsonArray([.. _changed.Select(Json)]),
        ["proposals"] = ProposalsJson(),
        ["lastProposal"] = _last,
    }, Environment.NewLine);

    /// <summary>The whole list as the dashboard reads it: every item, on or off, with <c>standard</c>.</summary>
    public JsonObject View() => new()
    {
        ["items"] = new JsonArray([.. Items.Select(i => { var o = Json(i); o["standard"] = i.Standard; return (JsonNode)o; })]),
        ["proposals"] = ProposalsJson(),
    };

    private JsonArray ProposalsJson() => new([.. _proposals.Select(p => (JsonNode)new JsonObject
    {
        ["id"] = p.Id, ["change"] = p.Change, ["name"] = p.Name, ["lookFor"] = p.LookFor, ["reason"] = p.Reason, ["by"] = p.By, ["at"] = p.At,
    })]);

    private static JsonObject Json(ChecklistItem i) => new()
    {
        ["name"] = i.Name, ["lookFor"] = i.LookFor, ["app"] = i.App, ["on"] = i.On, ["by"] = i.By, ["reason"] = i.Reason, ["at"] = i.At,
    };

    private void Put(ChecklistItem item)
    {
        var at = _changed.FindIndex(i => i.Name == item.Name);
        if (at < 0) _changed.Add(item); else _changed[at] = item;
    }

    private ChecklistItem Find(string name) =>
        Items.FirstOrDefault(i => i.Name == name) ?? throw new FactoryException($"checklist refused: there is no checklist item {name}");

    private ChecklistProposal Proposal(string id) =>
        _proposals.Find(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? throw new FactoryException($"checklist refused: there is no proposal {id}");

    private static string Line(string text)
    {
        var line = text.Trim();
        if (line.Length == 0) throw new FactoryException("checklist refused: say what to look for");
        if (line.Contains('\n') || line.Contains('\r')) throw new FactoryException("checklist refused: what to look for is one line");
        return line.Length <= MaxLine ? line : throw new FactoryException($"checklist refused: what to look for has {line.Length} characters, and {MaxLine} is the most");
    }

    private static bool IsStandard(string name) => StandardChecklist.Items.Any(i => i.Name == name);

    [GeneratedRegex(@"\A[a-z][a-z0-9]*(-[a-z0-9]+)*\z")] private static partial Regex NamePattern();
    [GeneratedRegex(@"\A[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z")] private static partial Regex AppPattern();
}
