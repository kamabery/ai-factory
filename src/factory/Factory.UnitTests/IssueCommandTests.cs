using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary><c>issue</c>: the list as the evaluations, the person, the runner and GitHub change it (contract, "Issues").</summary>
public class IssueCommandTests : CommandTestBase
{
    private const string Spec = "# Spec: J-000 — Order the pull\n\n## Target\n- Repo: o/templates\n\n## Gate\n- test: `dotnet test`\n\n## Scope\n- In:\n  - `IaC/**`\n";
    private const string Fix = "# Fix: Order them\n- Cause: No order\n- Belongs: `IaC/app.tf`\n- Size: Small\n- Cost: Nothing\n\n## Changes\n- depends_on\n";

    private readonly FakeSession _board = FakeSession.With(Jobs.New("J-070", "done", target: "o/shop"), Jobs.New("J-071", "done"));
    private readonly IBoardMutex _mutex = Substitute.For<IBoardMutex>();
    private readonly IGitHub _gh = Substitute.For<IGitHub>();
    private readonly IGitClient _git = Substitute.For<IGitClient>();

    public IssueCommandTests()
    {
        _mutex.Enter(Arg.Any<int>()).Returns(true);
        DotEnv.Get("FACTORY_TEMPLATES_REPO").Returns("o/templates");
        Paths.WorkRoot.Returns(Work);
        _gh.Lookup(Arg.Any<string>()).Returns(RepoState.Existing);
        _gh.CloneUrl(Arg.Any<string>()).Returns(c => $"https://x/{c.Arg<string>()}.git");
        _gh.GitAuth().Returns([]);
        _gh.Send(Arg.Any<HttpMethod>(), Arg.Any<string>(), Arg.Any<JsonNode?>()).Returns(new GitHubResponse(404, null, null));
        _git.Run(Arg.Any<string>(), Arg.Any<string[]>()).Returns(new GitResult(0, ""));
    }

    private CommandResult Run(params string[] args)
    {
        var options = Options.Create(new FactoryOptions { WorkingDirectory = Home });
        return new IssueCommand(Paths, Files, _mutex, new IssueFix(Paths, Files, _gh, _git, DotEnv, options, Clock), new IssueSync(Paths, Files, _gh, DotEnv), options, Clock)
            .Run(Args(["issue", .. args]), _board);
    }

    private JsonObject Issue(string id = "ISS-1") => IssueList.Parse(Files.ReadText(Path.Combine(Home, "issues.json"))).Find(id);
    private string Status(string id = "ISS-1") => IssueList.Status(Issue(id));
    private string Refused(params string[] args) => Assert.Throws<FactoryException>(() => Run(args)).Message;
    private string? LastEvent => (string?)_board.Events[^1]["detail"];
    private string InIssue(string rel) => Path.Combine(Home, "issues", "ISS-1", rel);

    private void Proposed(string proposal = Fix, string? spec = Spec)
    {
        Run("propose", "ISS-1");
        Run("start", "ISS-1");
        Files.Put(InIssue("proposal.md"), proposal);
        if (spec is not null) Files.Put(InIssue("spec.md"), spec);
        Run("proposed", "ISS-1", "-File", InIssue("proposal.md"), "-Cost", "0.5");
    }

    private void Merged(string repo, string body, string mergedAt) => _gh.Send(HttpMethod.Get, Arg.Is<string>(p => p.StartsWith($"/repos/{repo}/pulls?")), null)
        .Returns(new GitHubResponse(200, new JsonArray(new JsonObject { ["title"] = "x", ["body"] = body, ["merged_at"] = mergedAt, ["html_url"] = $"https://x/{repo}/pull/35" }), null));

    [Fact]
    public void One_that_is_held_is_listed_as_such_until_it_is_said_to_be_serious()
    {
        Files.Put(Path.Combine(Home, "issues.json"), """{"issues":[{"id":"ISS-1","kind":"factory","title":"It stops","by":"J-070","jobs":[{"job":"J-070","note":"n"}],"status":"open"}],"last":1}""");
        Assert.Equal(["ISS-1  open  factory  It stops  (held: 1 of 3 jobs)"], Run().Out);

        Run("serious", "ISS-1", "-Reason", "a merge with no gate");
        Assert.Equal("ISS-1 is serious: a merge with no gate", LastEvent);
        Assert.Equal(["ISS-1  open  factory  It stops"], Run().Out);
    }

    [Fact]
    public void The_persons_issue_is_added_listed_and_leaves_an_event()
    {
        Assert.Equal(["ISS-1"], Run("add", "-Text", "It jumps", "-Kind", "app", "-App", "o/shop", "-Job", "J-070").Out);

        Assert.Equal(("issue", "added ISS-1 by human"), ((string?)_board.Events[^1]["kind"], LastEvent));
        Assert.Equal(["ISS-1  open  o/shop  It jumps"], Run().Out);
        Assert.Single(JsonNode.Parse(string.Join("\n", Run("-Json").Out))!["issues"]!.AsArray());
        Assert.Contains("J-999", Refused("add", "-Text", "x", "-Kind", "factory", "-Job", "J-999"));
        Assert.Contains("unknown action 'x'", Refused("x"));
        Run("dismiss", "ISS-1", "-Reason", "as designed");
        Assert.Empty(Run().Out);
    }

    [Fact]
    public void An_evaluations_issues_are_recorded_with_what_was_left_out()
    {
        Files.Put(Path.Combine(Home, "eval.md"), "## Issues\n- new factory: A\n  - What: b\n  - Cause: c\n  - Belongs: d\n  - Here: e\n- ISS-9: gone\n- odd\n");

        Assert.Equal(["added ISS-1: A", "skipped: neither an issue nor a new one: odd", "skipped: issue refused: there is no issue ISS-9"], Run("record", "J-070", "-File", "eval.md").Out);
        Assert.Equal("J-070", (string?)_board.Events[^1]["job"]);
        Assert.Contains("issue file not found: gone.md", Refused("record", "J-070", "-File", "gone.md"));
    }

    /// <summary>A database board takes no lock, and in azure only a changed board makes another machine pull the files.</summary>
    [Fact]
    public void A_change_holds_the_machines_lock_and_saves_the_board()
    {
        _mutex.When(m => m.Exit()).Do(_ => Assert.NotNull(Files.ReadText(Path.Combine(Home, "issues.json"))));
        Run("add", "-Text", "x", "-Kind", "factory");
        _mutex.Received(1).Exit();
        Assert.Equal(1, _board.Saves);

        _mutex.Enter(Arg.Any<int>()).Returns(false);
        Assert.Contains("board lock refused", Refused());
    }

    [Fact]
    public void A_proposal_starts_from_a_clone_with_its_history_and_the_facts()
    {
        Run("add", "-Text", "x", "-Kind", "app", "-App", "o/shop");
        Run("propose", "ISS-1");
        Files.Put(InIssue("proposal.md"), "an old one");

        var clone = Assert.Single(Run("start", "ISS-1").Out);

        Assert.Equal(Path.Combine(Work, "issues", "ISS-1"), clone);
        _git.Received().Run(Path.Combine(Work, "issues"), Arg.Is<string[]>(a => a.Contains("https://x/o/shop.git") && !a.Contains("--depth")));
        Assert.Null(Files.Text(InIssue("proposal.md")));
        Assert.Equal("o/shop", (string?)JsonNode.Parse(Files.Text(InIssue("facts.json"))!)!["repo"]);
    }

    [Theory]
    [InlineData(null, "kamabery/ai-factory")]
    [InlineData("me/factory", "me/factory")]
    public void The_factorys_own_is_proposed_from_its_repo_with_no_spec_and_no_job(string? set, string repo)
    {
        DotEnv.Get("FACTORY_SOURCE_REPO").Returns(set);
        DotEnv.Get("FACTORY_TEMPLATES_REPO").Returns((string?)null);
        Run("add", "-Text", "x", "-Kind", "factory");
        Proposed("# Fix: x\n- Cause: c\n- Belongs: b\n- Size: s\n- Cost: n\n\n## Changes\n- y\n", null);

        _git.Received().Run(Arg.Any<string>(), Arg.Is<string[]>(a => a.Contains($"https://x/{repo}.git")));
        Assert.Equal("proposed", Status());
        Assert.Contains("a human session", Refused("approve", "ISS-1"));
        Assert.Empty(_board.Board["ideas"]!.AsArray());
    }

    [Fact]
    public void A_clone_that_fails_has_used_an_attempt()
    {
        Run("add", "-Text", "x", "-Kind", "template");
        Run("propose", "ISS-1");
        _git.Run(Arg.Any<string>(), Arg.Any<string[]>()).Returns(new GitResult(128, "no access"));

        Assert.Contains("clone of o/templates failed: no access", Refused("start", "ISS-1"));
        Assert.Equal(1, (int)Issue()["try"]!["attempts"]!);
    }

    [Fact]
    public void An_approved_fix_becomes_an_approved_job_on_its_repo_and_its_idea_is_done()
    {
        Run("add", "-Text", "It cannot pull", "-Kind", "template");
        Files.Put(Path.Combine(Work, "issues", "ISS-1", "README.md"), "clone");
        Proposed();
        Assert.Equal("proposed", Status());
        Assert.Null(Files.Text(Path.Combine(Work, "issues", "ISS-1", "README.md")));

        Assert.Equal(["J-072"], Run("approve", "ISS-1").Out);

        var job = _board.Job("J-072");
        Assert.Equal(("approved", "o/templates"), ((string?)job["stage"], (string?)job["target"]));
        Assert.Equal("done", (string?)_board.Board["ideas"]![0]!["status"]);
        Assert.Equal(("fixing", "J-072"), (Status(), (string?)Issue()["job"]));
        Assert.Contains("Order the pull", Files.Text(JobFile("J-072", "spec.md")));
    }

    [Theory]
    [InlineData(null, "no spec.md")]
    [InlineData("# Spec: x\n\n## Target\n- Repo: o/other\n\n## Gate\n- test: `dotnet test`\n", "its spec is for 'o/other'")]
    [InlineData("# Spec: x\n\n## Target\n- Repo: o/templates\n", "no '- <name>: `<command>`' lines")]
    [InlineData("# Spec: x\n\n## Target\n- Repo: o/templates\n\n## Gate\n- test: `cd x && dotnet test`\n", "runs with no shell")]
    [InlineData("Spec", "no '# Spec: <title>' line")]
    public void A_spec_that_could_not_be_approved_is_refused_before_the_person_sees_it(string? spec, string why)
    {
        Run("add", "-Text", "x", "-Kind", "template");

        Assert.Contains(why, Assert.Throws<FactoryException>(() => Proposed(spec: spec)).Message);
        Assert.Equal("writing", Status());
    }

    [Theory]
    [InlineData("# Ask: Which page?\n", "asking")]
    [InlineData("# Fixed: PR #35\n\nline 40\n", "proposed")]
    [InlineData("# Dismiss: as designed\n\nline 40\n", "proposed")]
    [InlineData("# Fix: x\n- Cause: c\n- Belongs: b\n- Person: it is in .claude/\n- Size: s\n- Cost: n\n\n## Changes\n- y\n", "proposed")]
    public void A_question_or_a_fix_for_a_person_needs_no_spec(string proposal, string status)
    {
        Run("add", "-Text", "x", "-Kind", "template");
        Proposed(proposal, null);

        Assert.Equal(status, Status());
        Assert.Contains("issue refused", Refused("approve", "ISS-1"));
        Assert.Empty(_board.Board["ideas"]!.AsArray());
    }

    [Fact]
    public void A_failure_and_a_limit_are_kept_and_next_says_what_is_due()
    {
        CommandResult Next(FakeSession s) => new NextCommand(Paths, Files, DotEnv, Substitute.For<ICanary>(), Clock).Run(Args("next", "-Proposal"), s);
        Run("add", "-Text", "x", "-Kind", "template");
        Run("propose", "ISS-1");
        Assert.Equal(["ISS-1"], Next(_board).Out);
        Assert.Empty(Next(FakeSession.With(Jobs.New("J-002", "ready").With("flag", new JsonObject { ["reason"] = "usage-limit" }))).Out);

        Run("start", "ISS-1");
        Run("limited", "ISS-1", "-Detail", "limit");
        Assert.Equal("2026-11-10T13:00:00.000Z", (string?)Issue()["try"]!["resetsAt"]);
        Assert.Empty(Next(_board).Out);
        Run("start", "ISS-1");
        Run("failed", "ISS-1", "-Detail", "no file", "-Cost", "0.1");
        Assert.Equal("ISS-1: no proposal, tried once more: no file", LastEvent);
        Run("start", "ISS-1");
        Run("failed", "ISS-1", "-Detail", "no file");
        Assert.Equal(("open", "ISS-1: no proposal: no file"), (Status(), LastEvent));
    }

    [Fact]
    public void Say_not_now_and_by_hand_changes_are_saved()
    {
        Run("add", "-Text", "x", "-Kind", "template");
        Proposed();
        Run("say", "ISS-1", "-Text", "Smaller");
        Assert.Equal(("writing", "ISS-1: Smaller"), (Status(), LastEvent));
        Run("start", "ISS-1");
        Files.Put(InIssue("proposal.md"), "# Ask: What?");
        Run("proposed", "ISS-1", "-File", InIssue("proposal.md"));
        Run("reject", "ISS-1");
        Assert.Equal("open", Status());
        Run("fixed", "ISS-1", "-Text", "PR #3");
        Assert.Equal("fixed", Status());
        Run("reopen", "ISS-1");
        Run("add", "-Text", "y", "-Kind", "template");
        Run("join", "ISS-2", "ISS-1");
        Assert.Equal("ISS-2 is the same as ISS-1", LastEvent);
    }

    [Fact]
    public void While_a_job_builds_the_fix_only_the_job_closes_the_issue()
    {
        Fixing();

        Assert.Contains("J-072 is building its fix", Refused("fixed", "ISS-1", "-Text", "PR #3"));
        Assert.Contains("J-072 is building its fix", Refused("dismiss", "ISS-1", "-Reason", "no"));
        Assert.Equal("fixing", Status());

        // A person's PR that names it still does.
        Merged("o/templates", "Fixes ISS-1", "2026-11-10T13:00:00Z");
        Run("sync");
        Assert.Equal("fixed", Status());
    }

    [Theory]
    [InlineData("done", "fixed", "https://x/pull/9")]
    [InlineData("discarded", "open", null)]
    [InlineData("ready", "fixing", null)]
    public void Its_jobs_end_closes_or_opens_it(string stage, string status, string? by)
    {
        Fixing();
        _board.Job("J-072")["stage"] = stage;
        _board.Job("J-072")["pr"] = new JsonObject { ["url"] = "https://x/pull/9" };

        Run("sync");

        Assert.Equal((status, by), (Status(), (string?)Issue()["fix"]));
    }

    [Theory]
    [InlineData("""{"merged":"abc"}""", "fixed")]
    [InlineData("""{"merged":null}""", "open")]
    [InlineData(null, "open")]
    public void A_job_purged_from_the_board_is_known_by_its_evaluation(string? eval, string status)
    {
        Fixing();
        _board.Board["jobs"]!.AsArray().Remove(_board.Job("J-072"));
        if (eval is not null) Files.Put(Path.Combine(Home, "evals", "J-072.json"), eval);

        Run("sync");

        Assert.Equal(status, Status());
    }

    private void Fixing()
    {
        Run("add", "-Text", "x", "-Kind", "template");
        Proposed();
        Run("approve", "ISS-1");
    }

    [Theory]
    [InlineData("kamabery/ai-factory", "Text.\n\nFixes ISS-1.", "2026-11-10T13:00:00Z", "fixed")]
    [InlineData("o/templates", "fixed iss-1", "2026-11-10T13:00:00Z", "fixed")]
    [InlineData("o/templates", "Fixes ISS-12", "2026-11-10T13:00:00Z", "open")]
    [InlineData("o/templates", "Fixes ISS-1", "2026-11-10T11:00:00Z", "open")]
    [InlineData("o/templates", "Fixes ISS-1", null, "open")]
    [InlineData("o/elsewhere", "Fixes ISS-1", "2026-11-10T13:00:00Z", "open")]
    public void A_merged_PR_that_names_it_fixes_it_unless_it_came_before(string repo, string body, string? mergedAt, string status)
    {
        Run("add", "-Text", "x", "-Kind", "factory");
        Merged(repo, body, mergedAt!);

        Run("sync");

        Assert.Equal(status, Status());
        if (status == "fixed") Assert.Equal($"https://x/{repo}/pull/35", (string?)Issue()["fix"]);
    }

    [Fact]
    public void An_apps_own_repo_is_looked_at_while_it_has_an_issue_and_with_none_open_nothing_is_asked()
    {
        Run("sync");
        _gh.DidNotReceiveWithAnyArgs().Send(default!, default!);

        DotEnv.Get("FACTORY_SOURCE_REPO").Returns("me/factory");
        Run("add", "-Text", "x", "-Kind", "app", "-App", "o/shop");
        Merged("o/shop", "Fixes ISS-1", "2026-11-10T13:00:00Z");
        Run("sync");
        Assert.Equal("fixed", Status());
        _gh.Received().Send(HttpMethod.Get, Arg.Is<string>(p => p.StartsWith("/repos/me/factory/")), null);
    }

    /// <summary>Clear takes a merged job off the board; its evaluation says it was one.</summary>
    [Fact]
    public void A_job_that_was_cleared_from_the_board_can_still_be_named()
    {
        Files.Put(Path.Combine(Home, "evals", "J-050.json"), "{}");

        Run("add", "-Text", "x", "-Kind", "template", "-Job", "j-050");

        Assert.Equal("J-050", (string?)Assert.Single(IssueList.Jobs(Issue()))["job"]);
        Assert.Contains("J-051", Refused("add", "-Text", "x", "-Kind", "template", "-Job", "J-051"));
        Assert.Contains("../x", Refused("add", "-Text", "x", "-Kind", "template", "-Job", "../x"));
    }

    [Fact]
    public void With_GitHub_away_a_job_that_is_done_still_closes_its_issue_and_no_other_repo_is_asked()
    {
        Fixing();
        Run("add", "-Text", "y", "-Kind", "factory");
        _board.Job("J-072")["stage"] = "done";
        _gh.ClearReceivedCalls();
        _gh.Send(Arg.Any<HttpMethod>(), Arg.Any<string>(), Arg.Any<JsonNode?>()).Returns(new GitHubResponse(0, null, null));

        Run("sync");

        Assert.Equal(("fixed", "J-072"), (Status(), (string?)Issue()["fix"]));
        _gh.ReceivedWithAnyArgs(1).Send(default!, default!);
    }

    /// <summary>A clone or a GitHub that is slow must not hold up a drag, or another command's lock.</summary>
    [Fact]
    public void The_clone_and_the_GitHub_reads_are_made_with_the_board_released_and_the_list_read_again()
    {
        var held = 0;
        _mutex.When(m => m.Enter(Arg.Any<int>())).Do(_ => held++);
        _mutex.When(m => m.Exit()).Do(_ => held--);
        Run("add", "-Text", "x", "-Kind", "factory");
        Run("add", "-Text", "y", "-Kind", "template");
        Run("propose", "ISS-2");
        _git.Run(Arg.Any<string>(), Arg.Any<string[]>()).Returns(_ => { Assert.Equal(0, held); return new GitResult(0, ""); });
        Run("start", "ISS-2");
        Assert.Equal(1, _board.Unlocks);

        Merged("kamabery/ai-factory", "Fixes ISS-1", "2026-11-10T13:00:00Z");
        _gh.When(g => g.Send(Arg.Any<HttpMethod>(), Arg.Any<string>(), Arg.Any<JsonNode?>())).Do(_ => Assert.Equal(0, held));
        var added = false;
        _board.WhileUnlocked = _ =>
        {
            if (added) return;
            added = true;
            var list = IssueList.Parse(Files.ReadText(Path.Combine(Home, "issues.json")));
            list.Add("meanwhile", "factory", null, null, "2026-11-10T12:00:00.000Z");
            Files.Put(Path.Combine(Home, "issues.json"), list.ToJson());
        };
        Run("sync");
        Assert.Equal(("fixed", "open", 0), (Status(), Status("ISS-3"), held));
    }

    [Fact]
    public void Only_an_unsure_issue_can_be_found_to_be_the_factorys_without_a_spec()
    {
        const string factorys = "# Fix: x\n- Cause: c\n- Belongs: b\n- Kind: factory\n- Size: s\n- Cost: n\n\n## Changes\n- y\n";
        Run("add", "-Text", "x", "-Kind", "template");
        Assert.Contains("no spec.md", Assert.Throws<FactoryException>(() => Proposed(factorys, null)).Message);
        Assert.Equal("writing", Status());
    }

    /// <summary>A job's agent can write in the state folder, and the person approved the spec that was checked.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("# Spec: J-000 — Something else\n")]
    public void A_spec_that_changed_after_it_was_proposed_is_refused_before_anything_is_made(string? changed)
    {
        Run("add", "-Text", "x", "-Kind", "template");
        Proposed();
        if (changed is null) Files.DeleteFile(InIssue("spec.md")); else Files.Put(InIssue("spec.md"), changed);

        Assert.Contains("changed since it was proposed", Refused("approve", "ISS-1"));
        Assert.Empty(_board.Board["ideas"]!.AsArray());
        Assert.Equal("proposed", Status());
    }

    [Fact]
    public void A_proposal_whose_runner_dies_every_time_is_given_up_after_its_attempts()
    {
        Run("add", "-Text", "x", "-Kind", "template");
        Run("propose", "ISS-1");
        Run("start", "ISS-1");
        Run("start", "ISS-1");

        Assert.Equal(1, Run("start", "ISS-1").ExitCode);

        Assert.Equal(("open", "the runner stopped during its last attempt"), (Status(), (string?)Issue()["try"]!["detail"]));
    }

    [Fact]
    public void What_a_runner_says_of_an_issue_that_was_closed_meanwhile_changes_nothing()
    {
        Run("add", "-Text", "x", "-Kind", "template");
        Run("propose", "ISS-1");
        Run("start", "ISS-1");
        Run("dismiss", "ISS-1", "-Reason", "not ours");

        Assert.Equal(0, Run("failed", "ISS-1", "-Detail", "refused").ExitCode);
        Assert.Equal(0, Run("limited", "ISS-1", "-Detail", "limit").ExitCode);
        Assert.Equal("dismissed", Status());
    }

    [Fact]
    public void A_joined_issue_is_still_known_by_its_old_id()
    {
        foreach (var t in new[] { "x", "y", "z" }) Run("add", "-Text", t, "-Kind", "factory");
        Run("join", "ISS-3", "ISS-2");
        Run("join", "ISS-2", "ISS-1");
        Files.Put(Path.Combine(Home, "eval.md"), "## Issues\n- ISS-3: again\n");
        Assert.Equal(["ISS-1 met again"], Run("record", "J-070", "-File", "eval.md").Out);
        Merged("kamabery/ai-factory", "Fixes ISS-3", "2026-11-10T13:00:00Z");

        Run("sync");

        Assert.Equal("fixed", Status());
    }

    /// <summary>The PR it came back after names the old id, and is older than the problem.</summary>
    [Fact]
    public void A_joined_issue_that_came_back_is_not_closed_by_the_PR_from_before()
    {
        Run("add", "-Text", "x", "-Kind", "factory");
        Run("add", "-Text", "y", "-Kind", "factory");
        Run("fixed", "ISS-2", "-Text", "PR #1");
        Clock.Advance(TimeSpan.FromDays(10));
        Run("reopen", "ISS-2");
        Run("join", "ISS-2", "ISS-1");
        Merged("kamabery/ai-factory", "Fixes ISS-2", "2026-11-12T13:00:00Z");

        Run("sync");
        Assert.Equal("open", Status());

        Merged("kamabery/ai-factory", "Fixes ISS-2", "2026-11-25T13:00:00Z");
        Run("sync");
        Assert.Equal("fixed", Status());
    }

    /// <summary>With shared files, what this command saved must be there before another machine can write its own.</summary>
    [Fact]
    public void The_list_is_shared_before_the_board_is_released()
    {
        Run("add", "-Text", "x", "-Kind", "template");
        Run("propose", "ISS-1");
        _git.Run(Arg.Any<string>(), Arg.Any<string[]>()).Returns(_ => { Assert.Equal(["issues.json"], _board.Shared); return new GitResult(0, ""); });

        Run("start", "ISS-1");

        Assert.Equal(1, _board.Unlocks);
    }

    [Fact]
    public void A_job_cleared_without_an_evaluation_is_known_by_its_merge()
    {
        Fixing();
        _board.Board["jobs"]!.AsArray().Remove(_board.Job("J-072"));
        Files.Put(Paths.EventsPath, """{"job":"J-072","kind":"merge","detail":"abc"}""" + "\n");

        Run("sync");

        Assert.Equal(("fixed", "J-072"), (Status(), (string?)Issue()["fix"]));
    }

    [Fact]
    public void An_import_is_all_or_nothing()
    {
        Files.Put(Path.Combine(Home, "a.json"), """[{"kind":"factory","title":"t","what":"w"},{"kind":"factory","title":"t"}]""");
        Assert.Contains("has no what", Refused("import", "-File", "a.json"));
        Assert.Null(Files.Text(Path.Combine(Home, "issues.json")));
        Files.Put(Path.Combine(Home, "a.json"), """[{"kind":"factory","title":"t","what":"w"}]""");
        Assert.Equal(["ISS-1"], Run("import", "-File", "a.json").Out);
        Files.Put(Path.Combine(Home, "a.json"), "{");
        Assert.Contains("not a JSON array", Refused("import", "-File", "a.json"));
    }

    [Fact]
    public void A_template_fix_needs_the_templates_repo_named()
    {
        Run("add", "-Text", "x", "-Kind", "template");
        DotEnv.Get("FACTORY_TEMPLATES_REPO").Returns((string?)null);

        Assert.Contains("set FACTORY_TEMPLATES_REPO", Refused("propose", "ISS-1"));
    }
}
