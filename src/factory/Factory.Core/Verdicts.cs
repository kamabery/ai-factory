using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// The verdict headers (contract, "Files"): a review's first line is exactly <c>Verdict: PASS</c> or
/// <c>Verdict: CHANGES</c>, a decision's <c>Decision: APPROVE|CHANGES|ESCALATE</c>, and an
/// evaluation's <c>Rating: good|mixed|poor</c>. Anything else is no verdict.
/// </summary>
public static partial class Verdicts
{
    public const string BootstrapNoDeploy =
        "deploy skipped: bootstrap (deploy.yml reaches main only when this merges; the first feature job gets the first preview)";

    public const string NothingToDeploy = "deploy skipped: the target has no IaC/ and no .aspirestarter.json (nothing to preview)";

    public const string TemplatesNoDeploy = "deploy skipped: the templates have no preview of their own (a canary proves them before the next new app's first deploy)";

    public static string? Review(string? firstLine) => firstLine switch
    {
        "Verdict: PASS" => "PASS",
        "Verdict: CHANGES" => "CHANGES",
        _ => null,
    };

    /// <summary>The review of the app used on this machine (spec 43): the only one that may say <c>Verdict: SKIPPED</c>, where the app cannot run here.</summary>
    public static string? LocalReview(string? firstLine) => firstLine == "Verdict: SKIPPED" ? "SKIPPED" : Review(firstLine);

    /// <summary>The name of that review among the ones a round needs.</summary>
    public const string UiLocal = "ui-local";

    /// <summary>The deep review (spec 44) among the ones that can send a job back, and what <c>read-reviews</c> prints while the job owes it.</summary>
    public const string Deep = "deep";
    public const string DeepOwed = "deep-review";

    public static string? Rating(string? firstLine) =>
        firstLine is not null && RatingLine().Match(firstLine) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>
    /// <c>read-reviews</c>: records each role's verdict from its review's first line, then moves the job:
    /// all PASS to deploy (deployable) or approve, CHANGES to a new build round while a pass is left (contract, "Passes"), else
    /// to ready or blocked with <c>max-rounds</c> and what <paramref name="open"/> says is still open. A missing verdict exits 2 and keeps the verdicts it read.
    /// With <paramref name="deepReviews"/> on, a job nothing else sends back first gets its one deep review: no move, and no events.
    /// </summary>
    public static IReadOnlyList<JsonObject> ReadReviews(Job job, Func<string, string?> firstLineOfReview, bool deploysOn, DateTimeOffset now,
        string? noPreview = null, int maxPasses = Passes.Default, Func<IReadOnlyList<string>, string?>? open = null, bool usesApp = false,
        bool deepReviews = false)
    {
        Transitions.RequireStage(job, [Stages.Review], "read-reviews");
        if (job.Node["reviews"] is not JsonObject reviews) job.Node["reviews"] = reviews = [];
        var missing = new List<string>();
        foreach (var role in Stages.Roles)
        {
            if (Review(firstLineOfReview(role)) is { } v) reviews[role] = v;
            else missing.Add(role);
        }
        var local = usesApp ? LocalReview(firstLineOfReview(UiLocal)) : null;
        if (usesApp && local is null) missing.Add(UiLocal);
        if (missing.Count > 0) throw new FactoryException($"no verdict from: {string.Join(", ", missing)}", 2) { KeepChanges = true };

        var changes = Stages.Roles.Where(r => PsJsonReader.Is(PsJsonReader.Str(reviews[r]), "CHANGES")).ToList();
        if (local == "CHANGES")
        {
            changes.Add(UiLocal);
            reviews["ui"] = "CHANGES";
        }
        if (changes.Count == 0 && deepReviews && !job.IsBootstrap)
        {
            // One still marked running was killed: the command says so on the job, and does not run it again.
            if (job.Node["deepReview"] is not JsonObject deep || PsJsonReader.Is(PsJsonReader.Str(deep["status"]), "running")) return [];
            // It ran once, in the round it names: a later round is the code reviewer's to check.
            if (PsJsonReader.Int(deep["round"]) == job.Round && PsJsonReader.Is(PsJsonReader.Str(deep["verdict"]), "CHANGES")) changes.Add(Deep);
        }
        if (changes.Count == 0)
        {
            if (job.IsBootstrap)
                return [Transitions.Move(job, Stages.Approve, "orchestrator", null, null, null, now), Note(job, BootstrapNoDeploy, now)];
            if (deploysOn && noPreview is not null)
                return [Transitions.Move(job, Stages.Approve, "orchestrator", null, null, null, now), Note(job, noPreview, now)];
            if (deploysOn) return [Transitions.Move(job, Stages.Deploy, "orchestrator", null, null, null, now)];
            return [Transitions.Move(job, Stages.Approve, "orchestrator", null, null, null, now), Note(job, "deploy skipped: deploys are off (FACTORY_DEPLOYS in .env)", now)];
        }
        return [Again(job, Transitions.EscalationStage(job, deploysOn), changes, now, maxPasses, open)];
    }

    /// <summary>The next round while a pass is left, else <paramref name="stop"/> flagged <c>max-rounds</c>.</summary>
    static JsonObject Again(Job job, string stop, IReadOnlyList<string> asked, DateTimeOffset now, int maxPasses, Func<IReadOnlyList<string>, string?>? open)
    {
        if (!Passes.Left(job, maxPasses)) return Transitions.Move(job, stop, "orchestrator", "max-rounds", Passes.RanOut(job, asked), open?.Invoke(asked), now);
        Passes.Next(job);
        return Transitions.Move(job, Stages.Build, "orchestrator", null, null, null, now);
    }

    /// <summary>
    /// <c>read-decision</c>: APPROVE moves the job to gate; CHANGES (an AC or its evidence is missing) to a new build round while a
    /// pass is left; ESCALATE to ready with <c>decision</c>, the question as <c>detail</c> and the <see cref="HumanDecision"/> as
    /// <c>why</c>. A missing or malformed decision line, or an ESCALATE that does not say what to decide, exits 2.
    /// </summary>
    public static JsonObject ReadDecision(Job job, string? decisionText, DateTimeOffset now, int maxPasses = Passes.Default, Func<IReadOnlyList<string>, string?>? open = null)
    {
        Transitions.RequireStage(job, [Stages.Approve], "read-decision");
        switch (SpecText.FirstLine(decisionText))
        {
            case "Decision: APPROVE":
                job.Node["decision"] = "APPROVE";
                return Transitions.Move(job, Stages.Gate, "orchestrator", null, null, null, now);
            case "Decision: ESCALATE":
                var d = HumanDecision.Read(decisionText, "decision.md");
                job.Node["decision"] = "ESCALATE";
                return Transitions.Move(job, Stages.Ready, "orchestrator", "decision", d.Question, d.Text, now);
            case "Decision: CHANGES":
                job.Node["decision"] = "CHANGES";
                return Again(job, Stages.Ready, ["approver"], now, maxPasses, open);
            default:
                throw new FactoryException("no decision line in decision.md", 2);
        }
    }

    /// <summary>
    /// <c>read-sre</c> (spec 27; contract, "The SRE stage"): the SRE agent's sre.md. PASS moves the job to approve;
    /// CHANGES to a new build round while a pass is left, else to blocked with <c>max-rounds</c>. The verdict is kept in
    /// the job's <c>sre</c> field for the card, cleared when a new round starts. A job with a prototype (spec 38) needs the UI
    /// reviewer's verdict on the live preview too, kept as its <c>ui</c> review. A missing verdict line exits 2.
    /// </summary>
    public static IReadOnlyList<JsonObject> ReadSre(Job job, string? sreText, DateTimeOffset now, string? previewReview = null, bool hasPrototype = false,
        int maxPasses = Passes.Default, Func<IReadOnlyList<string>, string?>? open = null)
    {
        Transitions.RequireStage(job, [Stages.Sre], "read-sre");
        var verdict = Review(SpecText.FirstLine(sreText)) ?? throw new FactoryException("no verdict line in sre.md", 2);
        var preview = !hasPrototype ? null : Review(SpecText.FirstLine(previewReview)) ?? throw new FactoryException("no verdict line in review-ui-preview.md", 2);
        job.Node["sre"] = verdict;
        if (preview is not null)
        {
            if (job.Node["reviews"] is not JsonObject reviews) job.Node["reviews"] = reviews = [];
            reviews["ui"] = preview;
        }
        string[] asked = [.. new[] { (Who: "sre", Verdict: verdict), (Who: "ui", Verdict: preview) }.Where(x => x.Verdict == "CHANGES").Select(x => x.Who)];
        if (asked.Length == 0) return [Transitions.Move(job, Stages.Approve, "orchestrator", null, null, null, now)];
        return [Again(job, Stages.Blocked, asked, now, maxPasses, open)];
    }

    static JsonObject Note(Job job, string detail, DateTimeOffset now) =>
        Events.Create(now, ("job", job.Id), ("kind", "note"), ("detail", detail));

    [GeneratedRegex("^Rating: (good|mixed|poor)$")] private static partial Regex RatingLine();
}
