using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>set-review, read-reviews and read-decision: the review round's records.</summary>
public class ReviewCommandsTests : CommandTestBase
{
    // The deep review has tests of its own (DeepReviewCommandTests).
    public ReviewCommandsTests() => DotEnv.Get("FACTORY_DEEP_REVIEW").Returns("off");

    [Fact]
    public void Set_review_records_a_role_matching_its_key_without_case()
    {
        var s = FakeSession.With(Jobs.New("J-001", "review"));

        new SetReviewCommand(Clock).Run(Args("set-review", "J-001", "Code", "running"), s);

        Assert.Equal(("running", Now, 1), ((string?)s.Job("J-001")["reviews"]!["code"], (string?)s.Job("J-001")["updatedAt"], s.Saves));
        Assert.False(s.Job("J-001")["reviews"]!.AsObject().ContainsKey("Code"));
    }

    [Theory]
    [InlineData("perf", "PASS", "unknown role perf")]
    [InlineData("code", "MAYBE", "unknown review state MAYBE")]
    public void Set_review_refuses_an_unknown_role_or_state(string role, string state, string message)
    {
        var s = FakeSession.With(Jobs.New("J-001", "review"));

        Assert.Equal(message, Assert.Throws<FactoryException>(() => new SetReviewCommand(Clock).Run(Args("set-review", "J-001", role, state), s)).Message);
    }

    private void Reviews(string verdict, string? ux = null)
    {
        foreach (var role in Stages.Roles) Files.Put(JobFile("J-001", $"round-1/review-{role}.md"), (role == "ux" && ux is not null ? ux : verdict) + "\n\n# review");
    }

    [Fact]
    public void Read_reviews_with_every_pass_and_deploys_off_goes_to_approve_with_a_note_and_prints_the_stage()
    {
        var s = FakeSession.With(Jobs.New("J-001", "review"));
        Reviews("Verdict: PASS");

        var r = new ReadReviewsCommand(Paths, Files, DotEnv, Clock).Run(Args("read-reviews", "J-001"), s);

        Assert.Equal(["approve"], r.Out);
        Assert.Equal(["stage", "note"], s.Kinds);
    }

    // --- the app used locally before the deploy (spec 43, part 2) ---------------------------------------

    private FakeSession NewScreens(string? local, int round = 1)
    {
        DotEnv.Get("FACTORY_DEPLOYS").Returns("on");
        Files.Put(Path.Combine(Work, "jobs", "J-001", "IaC", "main.tf"), "x");
        Files.Put(JobFile("J-001", "spec.md"), "# Spec\n\n## Design\n- Design: prototype I-001\n");
        foreach (var role in Stages.Roles) Files.Put(JobFile("J-001", $"round-{round}/review-{role}.md"), "Verdict: PASS");
        if (local is not null) Files.Put(JobFile("J-001", $"round-{round}/review-ui-local.md"), local);
        return FakeSession.With(Jobs.New("J-001", "review", round: round));
    }

    private CommandResult ReadReviews(FakeSession s) => new ReadReviewsCommand(Paths, Files, DotEnv, Clock).Run(Args("read-reviews", "J-001"), s);

    [Fact]
    public void A_job_with_new_screens_does_not_deploy_before_the_app_was_used()
    {
        var s = NewScreens(null);

        var e = Assert.Throws<FactoryException>(() => ReadReviews(s));

        Assert.Equal(("no verdict from: ui-local", 2, "review"), (e.Message, e.ExitCode, (string?)s.Job("J-001")["stage"]));
    }

    [Fact]
    public void A_fault_found_by_using_the_app_starts_the_next_pass_and_shows_on_the_ui_review()
    {
        var s = NewScreens("Verdict: CHANGES\n\n## Findings\n1. Undo brings nothing back");

        Assert.Equal(["build"], ReadReviews(s).Out);
        Assert.Equal(2, (int)s.Job("J-001")["round"]!);

        var last = NewScreens("Verdict: CHANGES\n\n## Findings\n1. Undo brings nothing back", round: 5);
        Assert.Equal(["blocked"], ReadReviews(last).Out);
        var j = last.Job("J-001");
        Assert.Equal(("CHANGES", "CHANGES from ui-local after 5 passes"), ((string?)j["reviews"]!["ui"], (string?)j["flag"]!["detail"]));
        Assert.Contains("Undo brings nothing back", (string?)j["flag"]!["why"]);
    }

    [Theory]
    [InlineData("Verdict: PASS", new[] { "stage" })]
    [InlineData("Verdict: SKIPPED\n\nDocker is not running", new[] { "stage", "note" })]
    public void A_pass_deploys_and_a_skip_deploys_and_says_why(string local, string[] kinds)
    {
        var s = NewScreens(local);

        Assert.Equal(["deploy"], ReadReviews(s).Out);
        Assert.Equal(kinds, s.Kinds);
        if (kinds.Length > 1) Assert.Equal("the app was not used before the deploy: Docker is not running", (string?)s.Events[^1]["detail"]);
    }

    [Fact]
    public void A_skip_is_no_verdict_for_any_other_review()
    {
        var s = NewScreens("Verdict: PASS");
        Files.Put(JobFile("J-001", "round-1/review-ui.md"), "Verdict: SKIPPED");

        Assert.Equal("no verdict from: ui", Assert.Throws<FactoryException>(() => ReadReviews(s)).Message);
    }

    [Fact]
    public void Read_reviews_of_a_job_on_the_templates_repo_skips_the_deploy()
    {
        DotEnv.Get("FACTORY_DEPLOYS").Returns("on");
        Files.Put(Path.Combine(Work, "jobs", "J-001", "IaC", "main.tf"), "x");
        var s = FakeSession.With(Jobs.New("J-001", "review"));
        DotEnv.Get("FACTORY_TEMPLATES_REPO").Returns((string?)s.Job("J-001")["target"]);
        Reviews("Verdict: PASS");

        Assert.Equal(["approve"], new ReadReviewsCommand(Paths, Files, DotEnv, Clock).Run(Args("read-reviews", "J-001"), s).Out);
    }

    [Theory]
    [InlineData("IaC/main.tf")]
    [InlineData(".aspirestarter.json")]
    public void Read_reviews_with_deploys_on_goes_to_deploy_when_the_clone_has_infra(string infra)
    {
        DotEnv.Get("FACTORY_DEPLOYS").Returns("on");
        Files.Put(Path.Combine([Work, "jobs", "J-001", .. infra.Split('/')]), "x");
        var s = FakeSession.With(Jobs.New("J-001", "review"));
        Reviews("Verdict: PASS");

        Assert.Equal(["deploy"], new ReadReviewsCommand(Paths, Files, DotEnv, Clock).Run(Args("read-reviews", "J-001"), s).Out);
    }

    [Fact]
    public void Read_reviews_with_deploys_on_skips_deploy_for_a_clone_with_nothing_to_deploy()
    {
        DotEnv.Get("FACTORY_DEPLOYS").Returns("on");
        Files.Put(Path.Combine(Work, "jobs", "J-001", ".git", "HEAD"), "ref: refs/heads/factory/J-001");
        Files.Put(Path.Combine(Work, "jobs", "J-001", "src", "Hello", "Program.cs"), "x");
        var s = FakeSession.With(Jobs.New("J-001", "review"));
        Reviews("Verdict: PASS");

        var r = new ReadReviewsCommand(Paths, Files, DotEnv, Clock).Run(Args("read-reviews", "J-001"), s);

        Assert.Equal(["approve"], r.Out);
        Assert.Equal(["stage", "note"], s.Kinds);
    }

    [Fact]
    public void Read_reviews_saves_the_verdicts_it_read_before_refusing_a_missing_one()
    {
        var s = FakeSession.With(Jobs.New("J-001", "review"));
        Reviews("Verdict: PASS", ux: "verdict: pass");

        var e = Assert.Throws<FactoryException>(() => new ReadReviewsCommand(Paths, Files, DotEnv, Clock).Run(Args("read-reviews", "J-001"), s));

        Assert.Equal(("no verdict from: ux", 2), (e.Message, e.ExitCode));
        Assert.Equal((1, "PASS"), (s.Saves, (string?)s.Job("J-001")["reviews"]!["code"]));
        Assert.Empty(s.Events);
    }

    [Fact]
    public void Read_decision_moves_an_approved_job_to_gate()
    {
        var s = FakeSession.With(Jobs.New("J-001", "approve"));
        Files.Put(JobFile("J-001", "decision.md"), "Decision: APPROVE\n");

        var r = new ReadDecisionCommand(Paths, Files, DotEnv, Clock).Run(Args("read-decision", "J-001"), s);

        Assert.Equal(["gate"], r.Out);
        Assert.Equal(("APPROVE", 1), ((string?)s.Job("J-001")["decision"], s.Saves));
    }

    [Fact]
    public void Read_decision_without_a_decision_line_exits_2()
    {
        var s = FakeSession.With(Jobs.New("J-001", "approve"));

        var e = Assert.Throws<FactoryException>(() => new ReadDecisionCommand(Paths, Files, DotEnv, Clock).Run(Args("read-decision", "J-001"), s));

        Assert.Equal(("no decision line in decision.md", 2, 0), (e.Message, e.ExitCode, s.Saves));
    }

    // --- the loop (spec 43) ------------------------------------------------------------------------

    [Fact]
    public void Read_reviews_on_the_last_pass_puts_the_findings_and_the_builders_list_in_the_flag()
    {
        DotEnv.Get("FACTORY_MAX_PASSES").Returns("1");
        var s = FakeSession.With(Jobs.New("J-001", "review"));
        Reviews("Verdict: PASS", ux: "Verdict: CHANGES\n\n## Findings\n1. Undo loses the task.");
        Files.Put(JobFile("J-001", "round-1/build.md"), "# Build\n## Intent\n- AC1: met");

        Assert.Equal(["ready"], new ReadReviewsCommand(Paths, Files, DotEnv, Clock).Run(Args("read-reviews", "J-001"), s).Out);

        var why = (string?)s.Job("J-001")["flag"]!["why"];
        Assert.Contains("1. Undo loses the task.", why);
        Assert.Contains("- AC1: met", why);
    }

    [Fact]
    public void Read_reviews_takes_its_passes_from_the_setting()
    {
        DotEnv.Get("FACTORY_MAX_PASSES").Returns("3");
        var s = FakeSession.With(Jobs.New("J-001", "review", round: 2));
        foreach (var role in Stages.Roles) Files.Put(JobFile("J-001", $"round-2/review-{role}.md"), "Verdict: CHANGES");

        Assert.Equal(["build"], new ReadReviewsCommand(Paths, Files, DotEnv, Clock).Run(Args("read-reviews", "J-001"), s).Out);
    }

    [Fact]
    public void Read_sre_on_the_last_pass_names_the_preview_findings()
    {
        DotEnv.Get("FACTORY_MAX_PASSES").Returns("1");
        var s = FakeSession.With(Jobs.New("J-001", "sre"));
        Files.Put(JobFile("J-001", "prototype/index.html"), "x");
        Files.Put(JobFile("J-001", "round-1/sre.md"), "Verdict: PASS");
        Files.Put(JobFile("J-001", "round-1/review-ui-preview.md"), "Verdict: CHANGES\n## Findings\n1. The toggle moved.");

        Assert.Equal(["blocked"], new ReadSreCommand(Paths, Files, DotEnv, Clock).Run(Args("read-sre", "J-001"), s).Out);

        Assert.Contains("1. The toggle moved.", (string?)s.Job("J-001")["flag"]!["why"]);
    }

    [Fact]
    public void Read_decision_CHANGES_keeps_the_decision_for_the_next_builder_and_removes_the_one_it_read()
    {
        var s = FakeSession.With(Jobs.New("J-001", "approve"));
        Files.Put(JobFile("J-001", "decision.md"), "Decision: CHANGES\n## Missing\n- AC3");

        Assert.Equal(["build"], new ReadDecisionCommand(Paths, Files, DotEnv, Clock).Run(Args("read-decision", "J-001"), s).Out);

        Assert.Contains("- AC3", Files.Text(JobFile("J-001", "round-1/decision.md")));
        Assert.Null(Files.Text(JobFile("J-001", "decision.md")));   // a later approver that writes nothing must not repeat it
    }
}
