using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Cli;

/// <summary>
/// <c>checklist</c> (contract, "The checklist"): prints what the deep review must never skip, and makes the person's changes to it;
/// <c>checklist record &lt;id&gt; -File &lt;eval.md&gt;</c> takes an evaluation's, whose rewords and removals wait for a human. Each change leaves an event.
/// </summary>
public sealed class ChecklistCommand(IFactoryPaths paths, IFileStore files, IBoardMutex mutex, IOptions<FactoryOptions> options, TimeProvider clock) : ICommand
{
    private const int LockSeconds = 30;

    public string Name => "checklist";

    /// <summary>
    /// A database board takes no lock, and two commands at once would each write the whole file: the machine's lock is held here,
    /// on every backend (a files board holds it already, and a thread may take it twice).
    /// </summary>
    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        if (!mutex.Enter(LockSeconds)) throw new FactoryException($"board lock refused: another factory has held the board for over {LockSeconds} s");
        try { return Change(args, session); }
        finally { mutex.Exit(); }
    }

    private CommandResult Change(CommandArgs args, IBoardSession session)
    {
        var list = ChecklistFile.Read(paths, files);
        var (action, name) = (args.Arg(1).ToLowerInvariant(), args.Arg(2));
        var app = args.Named("App") is { Length: > 0 } a ? a : null;
        var reason = args.Named("Reason") is { Length: > 0 } r ? r : null;
        var at = Iso.Format(clock.GetUtcNow());
        const string by = "human";
        string done;
        switch (action)
        {
            case "":
                return CommandResult.Ok(args.Has("Json") ? [PsJson.Write(list.View(), "\n")] : [.. Bullets(list.For(app))]);
            case "record":
                return Record(list, name, args.Named("File"), at, session);
            case "add":
                list.Add(new(name, args.Named("Text"), app, By: by, Reason: reason, At: at));
                done = $"added {name} by {by}{(app is null ? "" : $" ({app})")}";
                break;
            case "reword":
                list.Reword(name, args.Named("Text"), by, reason, at);
                done = $"reworded {name} by {by}";
                break;
            case "on" or "off":
                list.Turn(name, action == "on", by, at);
                done = $"turned {action} {name} by {by}";
                break;
            case "remove":
                list.Remove(name);
                done = $"removed {name} by {by}";
                break;
            case "accept" or "reject":
                var p = action == "accept" ? list.Accept(name, at) : list.Reject(name);
                done = $"{action}ed {p.Id}: {p.Change} {p.Name}";
                break;
            default:
                throw new FactoryException($"checklist refused: unknown action '{action}' (add, reword, on, off, remove, accept, reject or record)");
        }
        Save(list, session);
        Tell(session, null, reason is null ? done : $"{done}: {reason}");
        return CommandResult.Ok();
    }

    /// <summary>The items as the deep review and a human session's review read them.</summary>
    public static IEnumerable<string> Bullets(IEnumerable<ChecklistItem> items) => items.Select(i => $"- `{i.Name}`: {i.LookFor}");

    private CommandResult Record(Checklist list, string id, string file, string at, IBoardSession session)
    {
        var j = session.Board.Job(id);
        var text = file.Length == 0 ? null : files.ReadText(Path.GetFullPath(file, options.Value.WorkingDirectory));
        if (text is null) throw new FactoryException($"checklist file not found: {file}");
        var (advice, wrong) = ChecklistAdviceText.Read(text);
        var skipped = wrong.ToList();
        var done = new List<(string What, string Why)>();
        foreach (var a in advice)
        {
            try
            {
                if (a.Change == "add")
                {
                    list.Add(new(a.Name, a.LookFor!, a.EveryApp ? null : j.Target, By: j.Id, Reason: a.Why, At: at));
                    done.Add(($"added {a.Name}", a.Why));
                }
                else done.Add(($"proposed {list.Propose(a, j.Id, at)}: {a.Change} {a.Name}", a.Why));
            }
            catch (FactoryException e) { skipped.Add(e.Message); }
        }
        if (done.Count > 0) Save(list, session);
        foreach (var (what, why) in done) Tell(session, j.Id, $"{what} by {j.Id}: {why}");
        return CommandResult.Ok([.. done.Select(d => d.What), .. skipped.Select(s => $"skipped: {s}")]);
    }

    /// <summary>The board is saved with it, unchanged: with shared state, only a changed board makes another machine fetch the files.</summary>
    private void Save(Checklist list, IBoardSession session)
    {
        session.Save();
        ChecklistFile.Write(paths, files, list);
    }

    private void Tell(IBoardSession session, string? job, string detail) => session.AddEvent(job is null
        ? Events.Create(clock.GetUtcNow(), ("kind", "checklist"), ("detail", detail))
        : Events.Create(clock.GetUtcNow(), ("job", job), ("kind", "checklist"), ("detail", detail)));
}
