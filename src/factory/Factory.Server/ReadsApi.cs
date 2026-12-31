using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Factory.Core;
using Factory.Store;
using Factory.Core.Abstractions;
using Factory.Server.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Server;

/// <summary>
/// The contract's read-only dashboard endpoints (issues, evaluations, idea config, sessions, repos) and the one-call
/// writes beside them (issue, feedback, purge, idea-abandon).
/// </summary>
public sealed partial class ReadsApi(IFactoryCalls factory, IFactoryPaths paths, IFileStore files, IServerSettings settings, IProcessProbe procs, BoardFile board,
    Prototypes prototypes)
{
    /// <summary>What was found wrong after a merge (contract, "Issues"), without those held back until more jobs meet them.</summary>
    public Reply Issues()
    {
        try
        {
            var view = IssueList.Parse(files.ReadText(Path.Combine(paths.Home, "issues.json"))).View();
            foreach (var held in view["issues"]!.AsArray().OfType<JsonObject>().Where(IssueList.Held).ToList()) view["issues"]!.AsArray().Remove(held);
            return Reply.Data(view);
        }
        catch (FactoryException e) { return Reply.Error(500, e.Message); }
    }

    /// <summary>One change to them, as the command's. The others are the runner's, and read a file of this machine.</summary>
    public Reply ChangeIssue(string body)
    {
        var req = JsonNode.Parse(body) as JsonObject;
        var action = BoardFile.Str(req, "action") ?? "";
        if (action is not ("add" or "propose" or "say" or "reject" or "approve" or "fixed" or "dismiss" or "reopen" or "join")) return Reply.Error(400, $"unknown issue action '{action}'");
        List<string> args = ["issue", action];
        foreach (var field in (string[])["id", "into"])
            if (BoardFile.Str(req, field) is { Length: > 0 } value) args.Add(value);
        foreach (var (field, option) in ((string, string)[])[("text", "-Text"), ("reason", "-Reason"), ("kind", "-Kind"), ("app", "-App"), ("job", "-Job")])
            if (BoardFile.Str(req, field) is { Length: > 0 } value) args.AddRange([option, value]);
        return Reply.Of(factory.Run([.. args]));
    }

    /// <summary>Every evals/&lt;id&gt;.json, newest job first.</summary>
    public Reply Evals() => Reply.Data(NewestFirst(Path.Combine(paths.Home, "evals")));

    /// <summary>What the deep review must never skip: every item, on or off, and the proposals that wait for a human.</summary>
    public Reply Checklist()
    {
        try { return Reply.Data(Core.Checklist.Parse(files.ReadText(Path.Combine(paths.Home, "checklist.json"))).View()); }
        catch (FactoryException e) { return Reply.Error(500, e.Message); }
    }

    /// <summary>One change to it, as the command's. <c>record</c> is the runner's: it reads a file of this machine.</summary>
    public Reply ChangeChecklist(string body)
    {
        var req = JsonNode.Parse(body) as JsonObject;
        var action = BoardFile.Str(req, "action") ?? "";
        if (action is not ("add" or "reword" or "on" or "off" or "remove" or "accept" or "reject")) return Reply.Error(400, $"unknown checklist action '{action}'");
        List<string> args = ["checklist", action, BoardFile.Str(req, action is "accept" or "reject" ? "id" : "name") ?? ""];
        foreach (var (field, option) in ((string, string)[])[("text", "-Text"), ("app", "-App"), ("reason", "-Reason")])
            if (BoardFile.Str(req, field) is { Length: > 0 } value) args.AddRange([option, value]);
        return Reply.Of(factory.Run([.. args]));
    }

    public Reply Feedback(string id, string markdown) =>
        ServerFiles.WithTempFile(paths.Home, $"feedback-{procs.CurrentPid}.md", markdown, tmp => factory.Run("feedback", id, "-File", tmp), "feedback saved");

    /// <summary>What the header and New idea need; no key is ever returned.</summary>
    public Reply IdeateConfig()
    {
        var mode = settings.Mode;
        return Reply.Data(new JsonObject
        {
            ["enabled"] = settings.IdeaBlocker is null,
            ["mode"] = mode,
            ["provider"] = mode is null ? null : RunMode.Provider(mode),
            ["model"] = settings.IdeaModel,
            ["owner"] = settings.Env("GITHUB_OWNER"),
            ["templatesRepo"] = settings.Env("FACTORY_TEMPLATES_REPO"),
            ["deploys"] = Deploys.On(settings.Env(Deploys.Setting)),
            ["maxJobs"] = MaxJobs.Of(settings.Env(MaxJobs.Setting)),
            ["maxPasses"] = MaxPasses.Of(settings.Env(MaxPasses.Setting)),
        });
    }

    /// <summary>list-repos' JSON array, for the New idea picker.</summary>
    public Reply Repos()
    {
        var r = factory.Run("list-repos");
        return r.Ok ? Reply.Raw(r.Message) : Reply.Of(r);
    }

    /// <summary>Every session that is not closed.</summary>
    public Reply Sessions()
    {
        var root = Path.Combine(paths.Home, "sessions");
        var list = new JsonArray();
        var found = files.Files(root).Where(f => Path.GetFileName(f.Path) == "session.json" && Parent(Parent(f.Path)) == Path.GetFullPath(root));
        var jobs = board.Jobs().ToList();
        var ideas = board.Ideas().ToList();
        foreach (var file in found.OrderBy(f => Path.GetFileName(Parent(f.Path)), StringComparer.InvariantCultureIgnoreCase))
        {
            if (files.ReadText(file.Path) is not { } text || JsonNode.Parse(text) is not JsonObject s) continue;
            if (BoardFile.Str(s, "status") == "closed") continue;
            list.Add(Summary(s, jobs, ideas));
        }
        return Reply.Data(list);
    }

    /// <summary>One session's summary, closed or not: the panel's stepper.</summary>
    public Reply Session(string id) =>
        files.ReadText(Path.Combine(paths.Home, "sessions", id, "session.json")) is { } text && JsonNode.Parse(text) is JsonObject s
            ? Reply.Data(Summary(s, board.Jobs(), board.Ideas()))
            : Reply.NotFound("no such session");

    /// <summary>
    /// GET /api/ideas/&lt;I&gt;/session: the idea's conversation (spec 40): the open one, else the last. While the idea is still
    /// <c>drafting</c> a closed one does not count: it cannot be talked to, so the idea's window offers a new one.
    /// </summary>
    public Reply IdeaSession(string ideaId)
    {
        var drafting = board.Ideas().Any(i => BoardFile.Str(i, "id") == ideaId && BoardFile.Str(i, "status") == "drafting");
        var found = files.Files(Path.Combine(paths.Home, "sessions")).Where(f => Path.GetFileName(f.Path) == "session.json")
            .Select(f => files.ReadText(f.Path) is { } t ? JsonNode.Parse(t) as JsonObject : null).OfType<JsonObject>()
            .Where(s => BoardFile.Str(s, "idea") == ideaId)
            .Select(s => (Id: BoardFile.Str(s, "id") ?? "", Open: BoardFile.Str(s, "status") != "closed"))
            .Where(s => s.Open || !drafting)
            .OrderByDescending(s => s.Open).ThenByDescending(s => s.Id.Length).ThenByDescending(s => s.Id, StringComparer.Ordinal)
            .Select(s => s.Id).FirstOrDefault();
        return Reply.Data(new JsonObject { ["id"] = found });
    }

    private JsonObject Summary(JsonObject s, IEnumerable<JsonObject> jobs, IEnumerable<JsonObject> ideas)
    {
        var item = new JsonObject();
        foreach (var k in (string[])["id", "target", "text", "status", "idea", "bootstrap", "costUsd", "newTarget", "notices", "kind", "from", "feature"])
            item[k] = s[k]?.DeepClone();
        item["pending"] = BoardFile.Str(s["pending"], "name");
        item["phase"] = SessionPhase.Of(s, jobs, prototypes.Waiting(s, ideas));
        return item;
    }

    public Reply Purge() => Reply.Of(factory.Run("purge"));

    public Reply AbandonIdea(string id) => Reply.Of(factory.Run("idea-abandon", id));

    private JsonArray NewestFirst(string dir)
    {
        var items = files.Files(dir)
            .Where(f => Parent(f.Path) == Path.GetFullPath(dir))
            .Select(f => (f.Path, M: JobFile().Match(Path.GetFileName(f.Path))))
            .Where(x => x.M.Success)
            .OrderByDescending(x => long.Parse(Digits().Replace(Path.GetFileName(x.Path), ""), System.Globalization.CultureInfo.InvariantCulture))
            .Select(x => JsonNode.Parse(files.ReadText(x.Path) ?? "null"));
        return [.. items];
    }

    // -match, as serve.ps1 used it, ignores case.
    [GeneratedRegex(@"^[A-Z]+-(\d+)\.json$", RegexOptions.IgnoreCase)] private static partial Regex JobFile();
    [GeneratedRegex(@"\D")] private static partial Regex Digits();

    private static string Parent(string path) => Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
}
