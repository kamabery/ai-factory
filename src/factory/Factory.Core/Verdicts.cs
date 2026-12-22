using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// The verdict headers (contract, "Files"): a review's first line is exactly <c>Verdict: PASS</c> or
/// <c>Verdict: CHANGES</c>, a decision's <c>Decision: APPROVE</c> or <c>Decision: ESCALATE</c>, and an
/// evaluation's <c>Rating: good|mixed|poor</c>. Anything else is no verdict.
/// </summary>
public static partial class Verdicts
{
    public const string BootstrapNoDeploy =
        "deploy skipped: bootstrap (deploy.yml reaches main only when this merges; the first feature job gets the first preview)";

    public const string NothingToDeploy = "deploy skipped: the target has no IaC/ and no .aspirestarter.json (nothing to preview)";

    public static string? Review(string? firstLine) => firstLine switch
    {
        "Verdict: PASS" => "PASS",
        "Verdict: CHANGES" => "CHANGES",
        _ => null,
    };

    public static string? Rating(string? firstLine) =>
        firstLine is not null && RatingLine().Match(firstLine) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>
    /// <c>read-reviews</c>: records each role's verdict from its review's first line, then moves the job:
    /// all PASS to deploy (deployable) or approve, CHANGES at round 1 to a new build round, CHANGES at round 2
    /// to ready or blocked with <c>max-rounds</c>. A missing verdict exits 2 and keeps the verdicts it read.
    /// </summary>
    public static IReadOnlyList<JsonObject> ReadReviews(Job job, Func<string, string?> firstLineOfReview, bool deploysOn, DateTimeOffset now,
        bool targetHasInfra = true)
    {
        Transitions.RequireStage(job, [Stages.Review], "read-reviews");
        if (job.Node["reviews"] is not JsonObject reviews) job.Node["reviews"] = reviews = [];
        var missing = new List<string>();
        foreach (var role in Stages.Roles)
        {
            if (Review(firstLineOfReview(role)) is { } v) reviews[role] = v;
            else missing.Add(role);
        }
        if (missing.Count > 0) throw new FactoryException($"no verdict from: {string.Join(", ", missing)}", 2) { KeepChanges = true };

        var changes = Stages.Roles.Where(r => PsJsonReader.Is(PsJsonReader.Str(reviews[r]), "CHANGES")).ToList();
        if (changes.Count == 0)
        {
            if (job.IsBootstrap)
                return [Transitions.Move(job, Stages.Approve, "orchestrator", null, null, null, now), Note(job, BootstrapNoDeploy, now)];
            if (deploysOn && !targetHasInfra)
                return [Transitions.Move(job, Stages.Approve, "orchestrator", null, null, null, now), Note(job, NothingToDeploy, now)];
            if (deploysOn) return [Transitions.Move(job, Stages.Deploy, "orchestrator", null, null, null, now)];
            return [Transitions.Move(job, Stages.Approve, "orchestrator", null, null, null, now), Note(job, "deploy skipped: deploys are off (FACTORY_DEPLOYS in .env)", now)];
        }
        if (job.Round < 2)
        {
            job.Node["round"] = job.Round + 1;
            Transitions.ResetReviews(job);
            return [Transitions.Move(job, Stages.Build, "orchestrator", null, null, null, now)];
        }
        return [Transitions.Move(job, Transitions.EscalationStage(job, deploysOn), "orchestrator", "max-rounds",
            $"CHANGES from {string.Join(", ", changes)} at round {job.Round}", null, now)];
    }

    /// <summary>
    /// <c>read-decision</c>: APPROVE moves the job to gate; ESCALATE to ready with <c>escalated</c>, the
    /// decision's <c>## Escalation reason</c> as the flag's <c>why</c> and its first line as <c>detail</c>.
    /// A missing or malformed decision line exits 2.
    /// </summary>
    public static JsonObject ReadDecision(Job job, string? decisionText, DateTimeOffset now)
    {
        Transitions.RequireStage(job, [Stages.Approve], "read-decision");
        switch (SpecText.FirstLine(decisionText))
        {
            case "Decision: APPROVE":
                job.Node["decision"] = "APPROVE";
                return Transitions.Move(job, Stages.Gate, "orchestrator", null, null, null, now);
            case "Decision: ESCALATE":
                job.Node["decision"] = "ESCALATE";
                var why = SpecText.Section(decisionText, "Escalation reason");
                var detail = why is null ? "approver escalated; see decision.md" : why.Split('\n')[0].Trim();
                return Transitions.Move(job, Stages.Ready, "orchestrator", "escalated", detail, why, now);
            default:
                throw new FactoryException("no decision line in decision.md", 2);
        }
    }

    /// <summary>
    /// <c>read-sre</c> (spec 27; contract, "The SRE stage"): the SRE agent's sre.md. PASS moves the job to approve;
    /// CHANGES to a new build round while round &lt; 2, else to blocked with <c>max-rounds</c>. The verdict is kept in
    /// the job's <c>sre</c> field for the card, cleared when a new round starts. A job with a prototype (spec 38) needs the UI
    /// reviewer's verdict on the live preview too, kept as its <c>ui</c> review. A missing verdict line exits 2.
    /// </summary>
    public static IReadOnlyList<JsonObject> ReadSre(Job job, string? sreText, DateTimeOffset now, string? previewReview = null, bool hasPrototype = false)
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
        if (job.Round < 2)
        {
            job.Node["round"] = job.Round + 1;
            job.Node["sre"] = null;
            Transitions.ResetReviews(job);
            return [Transitions.Move(job, Stages.Build, "orchestrator", null, null, null, now)];
        }
        return [Transitions.Move(job, Stages.Blocked, "orchestrator", "max-rounds", $"CHANGES from {string.Join(", ", asked)} at round {job.Round}", null, now)];
    }

    static JsonObject Note(Job job, string detail, DateTimeOffset now) =>
        Events.Create(now, ("job", job.Id), ("kind", "note"), ("detail", detail));

    [GeneratedRegex("^Rating: (good|mixed|poor)$")] private static partial Regex RatingLine();
}
