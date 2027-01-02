using Factory.Cli;
using Factory.Core;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary><c>skips</c>: which agents have nothing to look at in this round (contract, "Nothing to look at"; ISS-5).</summary>
public class SkipsCommandTests : CommandTestBase
{
    private const string NoUi = "skip ui-reviewer: no UI changes";
    private const string NoPreview = "skip devops: the target has no IaC/ and no .aspirestarter.json (nothing to preview)";
    private readonly FakeGit _git = new();

    private static string InClone(string rel) => Path.Combine([Work, "jobs", "J-001", .. rel.Split('/')]);

    private string ReviewUi => JobFile("J-001", "round-2/review-ui.md");

    /// <summary>A job in round 2 whose clone is a scaffolded app, or a console app.</summary>
    private FakeSession Job(string diff, bool scaffolded = true, string? spec = "# Spec\n", string stage = "build")
    {
        Files.Put(InClone(".git/HEAD"), "ref");
        if (scaffolded) Files.Put(InClone(".aspirestarter.json"), "{}");
        if (spec is not null) Files.Put(JobFile("J-001", "spec.md"), spec);
        _git.On("diff --name-only", 0, diff);
        return FakeSession.With(Jobs.New("J-001", stage, round: 2));
    }

    private IReadOnlyList<string> Skips(FakeSession s) => new SkipsCommand(Paths, Files, _git, DotEnv).Run(Args("skips", "J-001"), s).Out;

    [Fact]
    public void A_diff_with_no_front_end_file_skips_the_ui_reviewer_and_writes_its_review()
    {
        var s = Job("src/api/Program.cs\r\nsrc/ui/react/src/a.test.ts\nREADME.md");

        Assert.Equal([NoUi], Skips(s));

        var review = Files.ReadText(ReviewUi)!;
        Assert.Equal("PASS", Verdicts.Review(SpecText.FirstLine(review)));
        Assert.Contains("# ui review: J-001 — round 2", review);
        Assert.Contains("No UI changes", review);
        Assert.Empty(s.Kinds);
    }

    [Theory]
    [InlineData("src/api/Program.cs\nsrc/ui/react/src/routes/index.tsx")]
    [InlineData("src/Web/Home.razor")]
    public void A_front_end_file_skips_nobody(string diff)
    {
        Assert.Empty(Skips(Job(diff)));
        Assert.Null(Files.ReadText(ReviewUi));
    }

    [Theory]
    [InlineData("# Spec\n\n## Design\n- Design: new\n")]
    [InlineData(null)]
    public void A_design_line_or_a_spec_that_cannot_be_read_keeps_the_ui_reviewer(string? spec)
    {
        Assert.Empty(Skips(Job("src/api/Program.cs", spec: spec)));
        Assert.Null(Files.ReadText(ReviewUi));
    }

    [Fact]
    public void A_diff_that_cannot_be_read_skips_nobody()
    {
        var s = Job("", scaffolded: false);
        _git.On("diff --name-only", 128, "fatal: bad revision");

        Assert.Empty(Skips(s));
        Assert.Null(Files.ReadText(ReviewUi));
    }

    // A file moved out of the front end, or deleted from it, is a UI change: without this git names only its new path.
    [Fact]
    public void The_diff_is_the_jobs_own_and_names_both_paths_of_a_rename()
    {
        Skips(Job("a.cs"));

        var (dir, args) = Assert.Single(_git.Ran("diff --name-only"));
        Assert.Equal(Path.Combine(Work, "jobs", "J-001"), dir);
        Assert.EndsWith("diff --name-only --no-renames refs/remotes/factory/base...HEAD", args);
    }

    [Fact]
    public void A_console_app_skips_the_devops_agent() =>
        Assert.Equal([NoPreview, NoUi], Skips(Job("Program.cs", scaffolded: false)));

    [Fact]
    public void The_templates_repo_skips_the_devops_agent_and_still_has_its_ui_reviewed()
    {
        var s = Job("base-project/src/ui/react/src/routes/index.tsx");
        DotEnv.Get("FACTORY_TEMPLATES_REPO").Returns((string?)s.Job("J-001")["target"]);

        Assert.StartsWith("skip devops: the templates have no preview of their own", Assert.Single(Skips(s)));
    }

    // The author pass is what keeps the provider lock file in step, there too.
    [Fact]
    public void The_templates_repo_keeps_the_devops_agent_for_a_change_to_the_infrastructure()
    {
        var s = Job("base-project/IaC/main.tf");
        DotEnv.Get("FACTORY_TEMPLATES_REPO").Returns((string?)s.Job("J-001")["target"]);

        Assert.Equal([NoUi], Skips(s));
    }

    [Fact]
    public void A_review_already_written_this_round_is_kept()
    {
        var s = Job("src/api/Program.cs", stage: "review");
        Files.Put(ReviewUi, "Verdict: CHANGES\n");

        Assert.Equal([NoUi], Skips(s));
        Assert.Equal("Verdict: CHANGES\n", Files.ReadText(ReviewUi));
    }

    [Fact]
    public void It_is_refused_outside_build_and_review() => Assert.Throws<FactoryException>(() => Skips(Job("a.cs", stage: "deploy")));
}
