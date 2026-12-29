using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>purge [&lt;id&gt;...]</c>: takes discarded jobs that are owed no evaluation, done ones that were evaluated (or whose evaluation failed), named ones, and the finished ideas they
/// leave behind, off the board with their folders and work dirs. Prints what it removed.
/// </summary>
public sealed class PurgeCommand(IFactoryPaths paths, IFileStore files, TimeProvider clock) : ICommand
{
    public string Name => "purge";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var named = args.Positional;
        foreach (var id in named)
        {
            var stage = session.Board.Job(id).Stage;
            if (!PsJsonReader.In(stage, Stages.Done, Stages.Discarded))
                throw new FactoryException($"{id} is in {stage}: purge removes only done and discarded jobs");
        }
        var plan = PurgePlan.For(session.Board, id => named.Any(n => PsJsonReader.Is(n, id))
            || (PsJsonReader.Is(session.Board.Job(id).Stage, Stages.Discarded) && !JobEval.IsOwed(session.Board.Job(id))) || JobEval.IsFailed(session.Board.Job(id))
            || files.Stat(Path.Combine(paths.Home, "evals", $"{id}.json")) is not null);
        foreach (var j in plan.Jobs) WorkDirs.Remove(paths, files, session, j, clock);
        var gone = plan.Gone;
        if (gone.Count == 0) return CommandResult.Ok();
        plan.Apply(session.Board);
        session.Save();
        foreach (var j in plan.Jobs) TryDelete(paths.JobDir(j.Id));
        foreach (var i in plan.Ideas) TryDelete(Path.Combine(paths.Home, "ideas", i.Id));
        session.AddEvent(Events.Create(clock.GetUtcNow(), ("kind", "note"), ("detail", $"purged {string.Join(", ", gone)}")));
        return new CommandResult(0, gone, []);
    }

    private void TryDelete(string dir)
    {
        try { files.DeleteDirectory(dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
