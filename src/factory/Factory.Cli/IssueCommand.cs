using System.Text.Json;
using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Cli;

/// <summary><c>issue</c> (contract, "Issues"): what was found wrong after a merge, kept until it is fixed. Each change leaves an event.</summary>
public sealed class IssueCommand(IFactoryPaths paths, IFileStore files, IBoardMutex mutex, IssueFix fix, IssueSync sync, IOptions<FactoryOptions> options, TimeProvider clock) : ICommand
{
    private const int LockSeconds = 30;

    /// <summary>When to ask again after a limit that gave no reset time.</summary>
    private static readonly TimeSpan NoResetGiven = TimeSpan.FromHours(1);

    public string Name => "issue";

    /// <summary>As the checklist's: a database board takes no lock, and two commands at once would each write the whole file.</summary>
    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        if (!mutex.Enter(LockSeconds)) throw new FactoryException($"board lock refused: another factory has held the board for over {LockSeconds} s");
        try { return Change(args, session); }
        finally { mutex.Exit(); }
    }

    private CommandResult Change(CommandArgs args, IBoardSession session)
    {
        var list = IssuesFile.Read(paths, files);
        var (action, id, at) = (args.Arg(1).ToLowerInvariant(), args.Arg(2), Iso.Format(clock.GetUtcNow()));
        var text = args.Named("Text");
        switch (action)
        {
            case "":
                return CommandResult.Ok(args.Has("Json") ? [PsJson.Write(list.View(), "\n")]
                    : [.. list.Items.Where(i => IssueList.Status(i) is not (IssueList.Fixed or IssueList.Dismissed))
                        .Select(i => $"{IssueList.Id(i)}  {IssueList.Status(i)}  {IssueList.App(i) ?? IssueList.Kind(i)}  {PsJsonReader.Text(i["title"])}{(IssueList.Held(i) ? $"  (held: {IssueList.Jobs(i).Count()} of {IssueList.ShownAtJobs} jobs)" : "")}")]);
            case "add":
                var added = list.Add(text, args.Named("Kind"), args.Named("App"), args.Named("Job") is { Length: > 0 } job ? Job(job, session) : null, at);
                return Saved($"added {added} by human", added);
            case "record":
                return Record(list, id, args.Named("File"), at, session);
            case "import":
                return Import(list, args.Named("File"), at, session);
            case "sync":
                var closed = Closed(sync.Jobs(list, session, at));
                IReadOnlyList<JsonObject> merges = [];
                Released(session, () => merges = sync.Merges(list));
                if (merges.Count == 0) return CommandResult.Ok([.. closed]);
                list = IssuesFile.Read(paths, files);
                return CommandResult.Ok([.. closed, .. Closed(IssueSync.Close(list, merges))]);
            case "propose":
                fix.Repo(list.Find(id));
                list.Propose(id, at);
                return Saved($"{id}: a fix was asked for");
            case "say":
                list.Say(id, text, at);
                return Saved($"{id}: {text}");
            case "reject":
                list.Reject(id);
                return Saved($"{id}: not now");
            case "approve":
                var made = fix.Approve(list.Approvable(id), session);
                list.Approve(id, made);
                return Saved($"{id}: its fix was approved as {made}", made);
            case "fixed":
                list.RequireNoJob(id);
                list.Fix(id, text);
                return Saved($"{id} fixed: {text}");
            case "dismiss":
                list.RequireNoJob(id);
                list.Dismiss(id, args.Named("Reason"));
                return Saved($"{id} dismissed: {args.Named("Reason")}");
            case "reopen":
                list.Reopen(id, at);
                return Saved($"{id} opened again");
            case "serious":
                list.Serious(id, args.Named("Reason"));
                return Saved($"{id} is serious: {args.Named("Reason")}");
            case "join":
                list.Join(id, args.Arg(3));
                return Saved($"{id} is the same as {args.Arg(3)}");
            case "start":
                var issue = list.Start(id, at);
                // The attempt is counted before the clone, so one that cannot be made is not tried for ever.
                Save(list, session);
                if (issue is null) return new CommandResult(1, [], [$"factory: {id}'s proposal has had its {IssueList.MaxAttempts} attempts"]);
                var clone = "";
                Released(session, () => clone = fix.Prepare(issue));
                return CommandResult.Ok(clone);
            case "proposed":
                var proposal = IssueProposalText.Read(Read(args.Named("File")));
                var also = list.Take(id, proposal, fix.Check(list.Find(id), proposal), Cost(args), at);
                fix.Clean(id);
                if (IssueList.Status(list.Find(id)) == IssueList.Writing) return Saved($"{id}: it is the factory's own, so the factory is read next");
                return Saved($"{id}: {(proposal.Ask is not null ? "it asks for more" : proposal.Close is { } c ? $"it may be closed as {c}" : "a fix is proposed")}{(also is null ? "" : $", and {also} was added for the templates")}");
            // The person closed it meanwhile: there is nothing left to say of its proposal.
            case "failed" or "limited" when IssueList.Status(list.Find(id)) != IssueList.Writing:
                fix.Clean(id);
                return CommandResult.Ok();
            case "failed":
                var last = list.Fail(id, args.Named("Detail"), Cost(args), at);
                fix.Clean(id);
                return Saved($"{id}: no proposal{(last ? "" : ", tried once more")}: {args.Named("Detail")}");
            case "limited":
                list.Limit(id, args.Named("Detail"), args.Named("ResetsAt") is { Length: > 0 } r ? r : Iso.Format(clock.GetUtcNow() + NoResetGiven), Cost(args));
                fix.Clean(id);
                return Saved($"{id}: a usage limit stopped its proposal");
            default:
                throw new FactoryException($"issue refused: unknown action '{action}'");
        }

        IReadOnlyList<string> Closed(IReadOnlyList<string> lines)
        {
            if (lines.Count > 0) Save(list, session);
            foreach (var line in lines) Tell(session, null, line);
            return lines;
        }

        CommandResult Saved(string what, string? print = null)
        {
            Save(list, session);
            Tell(session, null, what);
            return print is null ? CommandResult.Ok() : CommandResult.Ok(print);
        }
    }

    /// <summary>A long step with the board released, as <see cref="IBoardSession.Unlocked"/>, and this command's own hold on the lock with it.</summary>
    private void Released(IBoardSession session, Action work)
    {
        session.Share("issues.json");
        mutex.Exit();
        try { session.Unlocked(work); }
        finally { mutex.Enter(-1); }
    }

    private CommandResult Record(IssueList list, string id, string file, string at, IBoardSession session)
    {
        var j = session.Board.Job(id);
        var (advice, wrong) = IssueAdviceText.Read(Read(file));
        var skipped = wrong.ToList();
        var done = new List<string>();
        foreach (var a in advice)
        {
            try { done.Add(list.Record(a, j.Id, at)); }
            catch (FactoryException e) { skipped.Add(e.Message); }
        }
        if (done.Count > 0) Save(list, session);
        foreach (var d in done) Tell(session, j.Id, d);
        return CommandResult.Ok([.. done, .. skipped.Select(s => $"skipped: {s}")]);
    }

    /// <summary>All of them or none.</summary>
    private CommandResult Import(IssueList list, string file, string at, IBoardSession session)
    {
        JsonArray? entries;
        try { entries = JsonNode.Parse(Read(file)) as JsonArray; } catch (JsonException) { entries = null; }
        if (entries is null) throw new FactoryException($"issue refused: {file} is not a JSON array");
        var ids = entries.OfType<JsonObject>().Select(e => list.Import(e, at)).ToList();
        Save(list, session);
        Tell(session, null, $"imported {ids.Count} issues");
        return CommandResult.Ok([.. ids]);
    }

    private string Read(string file) => (file.Length == 0 ? null : files.ReadText(Path.GetFullPath(file, options.Value.WorkingDirectory)))
        ?? throw new FactoryException($"issue file not found: {file}");

    /// <summary>A job on the board, or one that Clear took off it, whose evaluation is still there.</summary>
    private string Job(string id, IBoardSession session)
    {
        var known = id.ToUpperInvariant();
        return EvalRating.IsJobId(known) && files.Stat(Path.Combine(paths.Home, "evals", $"{known}.json")) is not null ? known : session.Board.Job(id).Id;
    }

    private static double? Cost(CommandArgs args) => EvalCost.Sum(null, args.Named("Cost"));

    /// <summary>The board is saved with it, unchanged: with shared state, only a changed board makes another machine fetch the files.</summary>
    private void Save(IssueList list, IBoardSession session)
    {
        session.Save();
        IssuesFile.Write(paths, files, list);
    }

    private void Tell(IBoardSession session, string? job, string detail) => session.AddEvent(job is null
        ? Events.Create(clock.GetUtcNow(), ("kind", "issue"), ("detail", detail))
        : Events.Create(clock.GetUtcNow(), ("job", job), ("kind", "issue"), ("detail", detail)));
}
