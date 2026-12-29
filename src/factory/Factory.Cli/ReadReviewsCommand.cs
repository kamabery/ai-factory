using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>read-reviews &lt;id&gt;</c>: the four verdicts of the current round decide where the job goes; prints its stage.
/// A missing verdict saves the verdicts read and exits 2. A job with new screens needs the review of the app used on this machine too (spec 43).
/// </summary>
public sealed class ReadReviewsCommand(IFactoryPaths paths, IFileStore files, IDotEnv dotEnv, TimeProvider clock) : ICommand
{
    public string Name => "read-reviews";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        Transitions.RequireStage(j, [Stages.Review], "read-reviews");
        var dir = Path.Combine(paths.JobDir(j.Id), $"round-{j.Round}");
        var noPreview = Preview.NoPreview(files, paths.WorkDir(j.Id), j.Target, dotEnv.Get("FACTORY_TEMPLATES_REPO"));
        var spec = files.ReadText(Path.Combine(paths.JobDir(j.Id), "spec.md"));
        var usesApp = !j.IsBootstrap && SpecText.DesignLine(PsText.Lines(spec ?? "")) is not null;
        string? Text(string role) => files.ReadText(Path.Combine(dir, $"review-{role}.md"));
        List<System.Text.Json.Nodes.JsonObject> events;
        try
        {
            events = [.. Verdicts.ReadReviews(j, role => SpecText.FirstLine(Text(role)),
                Deploys.On(dotEnv), clock.GetUtcNow(), noPreview, MaxPasses.Of(dotEnv),
                asked => OpenItems.Why(asked.Select(r => (r, Text(r))), files.ReadText(Path.Combine(dir, "build.md"))), usesApp, DeepReviews.On(dotEnv))];
        }
        catch (FactoryException e) when (e.KeepChanges)
        {
            session.Save();
            throw;
        }
        if (usesApp && Verdicts.LocalReview(SpecText.FirstLine(Text(Verdicts.UiLocal))) == "SKIPPED")
            events.Add(Events.Create(clock.GetUtcNow(), ("job", j.Id), ("kind", "note"),
                ("detail", $"the app was not used before the deploy: {PsText.Lines(Text(Verdicts.UiLocal)!).Skip(1).FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "no reason given"}")));
        session.Save();
        foreach (var e in events) session.AddEvent(e);
        // Still in review with nothing to send it back: it owes its deep review (contract, "The deep review").
        return CommandResult.Ok(PsJsonReader.Is(j.Stage, Stages.Review) ? Verdicts.DeepOwed : j.Stage);
    }
}
