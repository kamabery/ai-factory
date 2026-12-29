using System.Text.Json.Nodes;
using Factory.Core;

namespace Factory.UnitTests;

public class VerdictTests
{
    static readonly DateTimeOffset Now = new(2026, 11, 10, 14, 0, 0, TimeSpan.Zero);

    static Job InReview(int round = 1, string? kind = null)
    {
        var j = TransitionTests.NewJob("review");
        j.Node["round"] = round;
        if (kind is not null) j.Node["kind"] = kind;
        j.Node["reviews"] = new JsonObject { ["security"] = "running", ["code"] = "running", ["ux"] = "running", ["ui"] = "running" };
        return j;
    }

    static Func<string, string?> Verdicts_(string security = "Verdict: PASS", string code = "Verdict: PASS", string ux = "Verdict: PASS", string ui = "Verdict: PASS") =>
        role => role switch { "security" => security, "code" => code, "ux" => ux, _ => ui };

    [Theory]
    [InlineData("Verdict: PASS", "PASS")]
    [InlineData("Verdict: CHANGES", "CHANGES")]
    [InlineData("Verdict: pass", null)]
    [InlineData("verdict: PASS", null)]
    [InlineData("Verdict:  PASS", null)]
    [InlineData("Verdict: PASS.", null)]
    [InlineData(null, null)]
    public void A_review_verdict_is_exactly_its_first_line(string? line, string? verdict)
    {
        Assert.Equal(verdict, Verdicts.Review(line));
    }

    [Theory]
    [InlineData("Rating: good", "good")]
    [InlineData("Rating: poor", "poor")]
    [InlineData("Rating: Good", null)]
    [InlineData("Rating: great", null)]
    public void A_rating_line_is_exactly_good_mixed_or_poor(string line, string? rating)
    {
        Assert.Equal(rating, Verdicts.Rating(line));
    }

    [Fact]
    public void Read_reviews_with_a_missing_verdict_exits_2_and_keeps_the_verdicts_it_read()
    {
        var j = InReview();

        var x = Assert.Throws<FactoryException>(() => Verdicts.ReadReviews(j, Verdicts_(code: "Verdict: CHANGES", ux: "", ui: "LGTM"), false, Now));

        Assert.Equal("no verdict from: ux, ui", x.Message);
        Assert.Equal(2, x.ExitCode);
        Assert.True(x.KeepChanges);
        Assert.Equal("""{"security":"PASS","code":"CHANGES","ux":"running","ui":"running"}""", j.Node["reviews"]!.ToJsonString());
        Assert.Equal("review", j.Stage);
    }

    [Fact]
    public void Read_reviews_outside_review_is_refused()
    {
        var j = TransitionTests.NewJob("build");

        var x = Assert.Throws<FactoryException>(() => Verdicts.ReadReviews(j, Verdicts_(), false, Now));

        Assert.Equal("read-reviews refused: J-001 is in 'build', needs review", x.Message);
    }

    [Fact]
    public void All_pass_with_deploys_on_goes_to_deploy()
    {
        var j = InReview();

        var events = Verdicts.ReadReviews(j, Verdicts_(), deploysOn: true, Now);

        Assert.Equal("deploy", j.Stage);
        Assert.Single(events);
    }

    [Fact]
    public void All_pass_with_deploys_off_goes_to_approve_with_a_note()
    {
        var j = InReview();

        var events = Verdicts.ReadReviews(j, Verdicts_(), deploysOn: false, Now);

        Assert.Equal("approve", j.Stage);
        Assert.Equal("""{"ts":"2026-11-10T14:00:00.000Z","job":"J-001","kind":"note","detail":"deploy skipped: deploys are off (FACTORY_DEPLOYS in .env)"}""", events[1].ToJsonString());
    }

    [Fact]
    public void All_pass_with_deploys_on_but_nothing_to_deploy_goes_to_approve_with_a_note()
    {
        var j = InReview();

        var events = Verdicts.ReadReviews(j, Verdicts_(), deploysOn: true, Now, noPreview: Verdicts.NothingToDeploy);

        Assert.Equal("approve", j.Stage);
        Assert.Equal(Verdicts.NothingToDeploy, (string?)events[1]["detail"]);
    }

    [Fact]
    public void All_pass_on_a_bootstrap_goes_to_approve_whatever_the_deploys()
    {
        var j = InReview(kind: "bootstrap");

        var events = Verdicts.ReadReviews(j, Verdicts_(), deploysOn: true, Now);

        Assert.Equal("approve", j.Stage);
        Assert.Equal(Verdicts.BootstrapNoDeploy, (string?)events[1]["detail"]);
    }

    [Fact]
    public void Changes_at_round_1_start_round_2_with_reviews_pending()
    {
        var j = InReview(round: 1);

        Verdicts.ReadReviews(j, Verdicts_(ux: "Verdict: CHANGES"), true, Now);

        Assert.Equal("build", j.Stage);
        Assert.Equal(2, j.Round);
        Assert.Equal("""{"security":"pending","code":"pending","ux":"pending","ui":"pending"}""", j.Node["reviews"]!.ToJsonString());
    }

    // Spec 43: the loop works towards the intent, and stops only when its passes run out.
    [Theory]
    [InlineData(4, null, 5, "build")]
    [InlineData(5, null, 5, "blocked")]
    [InlineData(1, null, 1, "blocked")]
    [InlineData(6, null, 7, "build")]
    [InlineData(8, 5, 5, "build")]     // reworked at round 5: round 8 is pass 4
    [InlineData(9, 5, 5, "blocked")]
    public void Changes_start_the_next_pass_until_none_is_left(int round, int? passFrom, int max, string stage)
    {
        var j = InReview(round);
        if (passFrom is { } from) j.Node["passFrom"] = from;

        Verdicts.ReadReviews(j, Verdicts_(ux: "Verdict: CHANGES"), true, Now, maxPasses: max);

        Assert.Equal((stage, stage == "build" ? round + 1 : round), (j.Stage, j.Round));
    }

    [Theory]
    [InlineData(true, "blocked")]
    [InlineData(false, "ready")]
    public void When_the_passes_run_out_the_flag_says_who_asked_after_how_many_and_what_is_open(bool deploysOn, string stage)
    {
        var j = InReview(round: 5);

        Verdicts.ReadReviews(j, Verdicts_(code: "Verdict: CHANGES", ui: "Verdict: CHANGES"), deploysOn, Now, open: asked => $"open: {string.Join("+", asked)}");

        Assert.Equal(stage, j.Stage);
        Assert.Equal("""{"reason":"max-rounds","detail":"CHANGES from code, ui after 5 passes","why":"open: code\u002Bui"}""", j.Node["flag"]!.ToJsonString());
    }

    [Fact]
    public void Approve_moves_to_gate_and_records_the_decision()
    {
        var j = TransitionTests.NewJob("approve");

        Verdicts.ReadDecision(j, "Decision: APPROVE\n\nall good", Now);

        Assert.Equal("gate", j.Stage);
        Assert.Equal("APPROVE", (string?)j.Node["decision"]);
    }

    [Fact]
    public void Escalate_puts_the_question_the_options_and_the_recommendation_in_the_flag()
    {
        var j = TransitionTests.NewJob("approve");

        Verdicts.ReadDecision(j, "Decision: ESCALATE\r\n\r\n## Basis\r\nx\r\n\r\n" + HumanDecisionTests.Good.Replace("\n", "\r\n"), Now);

        Assert.Equal(("ready", "ESCALATE"), (j.Stage, (string?)j.Node["decision"]));
        Assert.Equal(("decision", "Should a guest see prices?"), (j.Flag?.Reason, j.Flag?.Detail));
        Assert.Equal(HumanDecisionTests.Good.Trim(), (string?)j.Node["flag"]!["why"]);
    }

    [Fact]
    public void Escalate_without_a_clear_decision_exits_2_and_moves_nothing()
    {
        var j = TransitionTests.NewJob("approve");

        var x = Assert.Throws<FactoryException>(() => Verdicts.ReadDecision(j, "Decision: ESCALATE\n## Escalation reason\nThe preview 500s.", Now));

        Assert.Equal((2, "approve", null), (x.ExitCode, j.Stage, (string?)j.Node["decision"]));
        Assert.StartsWith("decision.md has no '## Decision needed'", x.Message);
    }

    [Theory]
    [InlineData(4, "build", null, null)]
    [InlineData(5, "ready", "max-rounds", "CHANGES from approver after 5 passes")]
    public void The_approver_sends_missing_evidence_back_to_the_builder(int round, string stage, string? reason, string? detail)
    {
        var j = TransitionTests.NewJob("approve");
        j.Node["round"] = round;

        Verdicts.ReadDecision(j, "Decision: CHANGES\n## Missing\n- AC3 has no test", Now);

        Assert.Equal((stage, reason, detail), (j.Stage, j.Flag?.Reason, j.Flag?.Detail));
        Assert.Equal(stage == "build" ? round + 1 : round, j.Round);
        Assert.Equal(stage == "build" ? null : "CHANGES", (string?)j.Node["decision"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Decision: approve")]
    [InlineData("I approve")]
    public void A_missing_or_malformed_decision_exits_2_and_does_not_move(string? text)
    {
        var j = TransitionTests.NewJob("approve");

        var x = Assert.Throws<FactoryException>(() => Verdicts.ReadDecision(j, text, Now));

        Assert.Equal("no decision line in decision.md", x.Message);
        Assert.Equal(2, x.ExitCode);
        Assert.Equal("approve", j.Stage);
    }

    [Fact]
    public void Read_decision_outside_approve_is_refused()
    {
        var x = Assert.Throws<FactoryException>(() => Verdicts.ReadDecision(TransitionTests.NewJob("gate"), "Decision: APPROVE", Now));

        Assert.Equal("read-decision refused: J-001 is in 'gate', needs approve", x.Message);
    }
    // --- read-sre (spec 27) ---------------------------------------------------------------------------------------

    static Job InSre(int round = 1)
    {
        var j = TransitionTests.NewJob("sre");
        j.Node["round"] = round;
        j.Node["reviews"] = new JsonObject { ["security"] = "PASS", ["code"] = "PASS", ["ux"] = "PASS", ["ui"] = "PASS" };
        return j;
    }

    [Fact]
    public void Read_sre_PASS_moves_the_job_to_approve_and_records_the_verdict()
    {
        var j = InSre();

        var e = Verdicts.ReadSre(j, "Verdict: PASS\n## Telemetry\nok", Now);

        Assert.Equal(("approve", "PASS"), (j.Stage, (string?)j.Node["sre"]));
        Assert.Equal("sre", (string?)e.Single()["from"]);
    }

    [Fact]
    public void Read_sre_CHANGES_at_round_1_starts_a_new_build_round_with_the_reviews_reset()
    {
        var j = InSre();

        Verdicts.ReadSre(j, "Verdict: CHANGES\n## Telemetry\nGET /notes left no log", Now);

        Assert.Equal(("build", 2), (j.Stage, j.Round));
        Assert.Equal("pending", (string?)j.Node["reviews"]!["code"]);
        Assert.Null(j.Node["sre"]);
    }

    [Fact]
    public void Read_sre_CHANGES_on_the_last_pass_blocks_the_job_max_rounds()
    {
        var j = InSre(round: 5);

        Verdicts.ReadSre(j, "Verdict: CHANGES", Now);

        Assert.Equal(("blocked", "max-rounds", "CHANGES from sre after 5 passes"), (j.Stage, j.Flag?.Reason, j.Flag?.Detail));
        Assert.Equal("CHANGES", (string?)j.Node["sre"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Verdict: pass")]
    public void Read_sre_with_no_verdict_line_exits_2_and_moves_nothing(string? text)
    {
        var j = InSre();

        var x = Assert.Throws<FactoryException>(() => Verdicts.ReadSre(j, text, Now));

        Assert.Equal(("no verdict line in sre.md", 2, "sre"), (x.Message, x.ExitCode, j.Stage));
    }

    // Spec 38: a job with a prototype has the UI reviewer's second verdict too.
    [Fact]
    public void Read_sre_with_a_prototype_needs_both_verdicts_to_pass()
    {
        var j = InSre();

        Verdicts.ReadSre(j, "Verdict: PASS", Now, previewReview: "Verdict: PASS", hasPrototype: true);

        Assert.Equal(("approve", "PASS", "PASS"), (j.Stage, (string?)j.Node["sre"], (string?)j.Node["reviews"]!["ui"]));
    }

    [Fact]
    public void A_preview_that_leaves_its_prototype_starts_a_new_round_though_the_sre_passed()
    {
        var j = InSre();

        Verdicts.ReadSre(j, "Verdict: PASS", Now, previewReview: "Verdict: CHANGES\nno nav count", hasPrototype: true);

        Assert.Equal(("build", 2, "pending"), (j.Stage, j.Round, (string?)j.Node["reviews"]!["ui"]));
    }

    [Theory]
    [InlineData("Verdict: PASS", "Verdict: CHANGES", "CHANGES from ui after 5 passes")]
    [InlineData("Verdict: CHANGES", "Verdict: CHANGES", "CHANGES from sre, ui after 5 passes")]
    [InlineData("Verdict: CHANGES", "Verdict: PASS", "CHANGES from sre after 5 passes")]
    public void On_the_last_pass_the_flag_names_who_asked(string sre, string ui, string detail)
    {
        var j = InSre(round: 5);

        Verdicts.ReadSre(j, sre, Now, ui, hasPrototype: true);

        Assert.Equal(("blocked", "max-rounds", detail), (j.Stage, j.Flag?.Reason, j.Flag?.Detail));
        Assert.Equal(ui["Verdict: ".Length..], (string?)j.Node["reviews"]!["ui"]);
    }

    [Fact]
    public void A_job_with_a_prototype_and_no_second_ui_verdict_exits_2_and_moves_nothing()
    {
        var j = InSre();

        var x = Assert.Throws<FactoryException>(() => Verdicts.ReadSre(j, "Verdict: PASS", Now, null, hasPrototype: true));

        Assert.Equal(("no verdict line in review-ui-preview.md", 2, "sre", null), (x.Message, x.ExitCode, j.Stage, (string?)j.Node["sre"]));
    }

    [Fact]
    public void Read_sre_needs_the_job_in_sre()
    {
        Assert.Equal("read-sre refused: J-001 is in 'review', needs sre",
            Assert.Throws<FactoryException>(() => Verdicts.ReadSre(InReview(), "Verdict: PASS", Now)).Message);
    }

    [Fact]
    public void A_deployable_job_given_up_on_in_sre_is_blocked()
    {
        Assert.Equal("blocked", Transitions.EscalationStage(InSre(), deploysOn: true));
    }
}
