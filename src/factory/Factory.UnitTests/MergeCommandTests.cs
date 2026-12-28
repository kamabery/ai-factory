using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

public class MergeCommandTests : CommandTestBase
{
    private readonly FakeGit _git = new();
    private readonly IGitHub _gh = Substitute.For<IGitHub>();
    private readonly IJobWork _work = Substitute.For<IJobWork>();
    private static readonly string Wt = Path.Combine(Work, "jobs", "J-001");

    public MergeCommandTests()
    {
        _pause = new FakePause(Clock);
        _work.Fetch(Arg.Any<string>(), Arg.Any<string[]>()).Returns(new GitResult(0, ""));
        // The helpers answer null for "no error"; a substitute would answer "".
        _work.EnsureClone(Arg.Any<JsonObject>(), Arg.Any<string>()).Returns((string?)null);
        _work.Gate(Arg.Any<IBoardSession>(), Arg.Any<string>()).Returns((string?)null);
        _work.GateGreen(Arg.Any<Job>()).Returns(true);
        _work.Publish(Arg.Any<IBoardSession>(), Arg.Any<Job>()).Returns(("u4", (string?)null));
        _git.On("rev-list --count", 0, "2");
        _gh.Send(HttpMethod.Put, Arg.Any<string>(), Arg.Any<JsonNode?>()).Returns(new GitHubResponse(200, JsonNode.Parse("""{"sha":"m123"}"""), null));
    }

    private readonly FakePause _pause;

    private MergeCommand Sut => new(Paths, _git, _gh, _work, _pause, Clock);

    private static FakeSession Ready(params JsonObject[] more) => FakeSession.With([
        Jobs.New("J-001", "ready").With("pr", new JsonObject { ["number"] = 4, ["url"] = "u4" }).With("gate", JsonNode.Parse("""{"build":0,"sha":"g1"}""")), .. more]);

    private string Blocked(FakeSession s, string reason)
    {
        var e = Assert.Throws<FactoryException>(() => Sut.Run(Args("merge", "J-001"), s));
        Assert.Equal(("ready", reason), ((string?)s.Job("J-001")["stage"], (string?)s.Job("J-001")["flag"]!["reason"]));
        _gh.DidNotReceive().Send(HttpMethod.Put, Arg.Any<string>(), Arg.Any<JsonNode?>());
        _work.DidNotReceiveWithAnyArgs().CompleteMerge(default!, default!, default!);
        return e.Message;
    }

    [Fact]
    public void A_green_clean_branch_is_published_and_merged_on_GitHub_at_the_gated_sha()
    {
        var s = Ready();
        _work.CompleteMerge(s, Arg.Any<Job>(), "m123").Returns(["released I-001"]);

        Assert.Equal(["released I-001"], Sut.Run(Args("merge", "J-001"), s).Out);

        _work.Received(1).Fetch(Wt);
        Assert.Equal("-c core.quotepath=false -c core.safecrlf=false diff --name-only HEAD", _git.Calls[0].Args);
        Assert.Equal("rev-list --count origin/main..factory/J-001", _git.Calls[1].Args);
        _work.DidNotReceive().Gate(Arg.Any<IBoardSession>(), Arg.Any<string>());
        _gh.Received(1).Send(HttpMethod.Put, "/repos/o/r/pulls/4/merge", Arg.Is<JsonNode?>(b =>
            b!.ToJsonString() == """{"merge_method":"merge","sha":"g1","commit_title":"Merge factory/J-001: Thing"}"""));
        _gh.DidNotReceive().Send(HttpMethod.Patch, Arg.Any<string>(), Arg.Any<JsonNode?>());
    }

    [Fact]
    public void A_PR_merged_on_GitHub_already_is_recorded_without_merging_again()
    {
        var s = Ready();
        var pr = new JsonObject { ["merged"] = true };
        _work.GitHubMerge(Arg.Any<Job>()).Returns(pr);
        _work.CompleteGitHubMerge(s, Arg.Any<Job>(), pr).Returns([]);

        Assert.Equal(0, Sut.Run(Args("merge", "J-001"), s).ExitCode);

        _work.Received(1).CompleteGitHubMerge(s, Arg.Any<Job>(), pr);
        _work.DidNotReceiveWithAnyArgs().EnsureClone(default!, default!);
    }

    [Fact]
    public void A_stacked_job_retargets_its_PR_to_main_before_the_merge()
    {
        var s = FakeSession.With(Jobs.New("J-009", "done"), Jobs.New("J-001", "ready").With("base", "J-009")
            .With("pr", new JsonObject { ["number"] = 4 }).With("gate", JsonNode.Parse("""{"sha":"g1"}""")));
        _gh.Send(HttpMethod.Patch, "/repos/o/r/pulls/4", Arg.Any<JsonNode?>()).Returns(new GitHubResponse(200, null, null));

        Sut.Run(Args("merge", "J-001"), s);

        _gh.Received(1).Send(HttpMethod.Patch, "/repos/o/r/pulls/4", Arg.Is<JsonNode?>(b => b!.ToJsonString() == """{"base":"main"}"""));
        _work.Received(1).CompleteMerge(s, Arg.Any<Job>(), "m123");
    }

    [Fact]
    public void Refuses_outside_ready_and_a_job_stacked_on_an_unmerged_base()
    {
        Assert.Equal("merge refused: J-001 is in 'gate', needs ready",
            Assert.Throws<FactoryException>(() => Sut.Run(Args("merge", "J-001"), FakeSession.With(Jobs.New("J-001", "gate")))).Message);
        Assert.Equal("merge refused: J-001 is stacked on J-009; merge J-009 first",
            Assert.Throws<FactoryException>(() => Sut.Run(Args("merge", "J-001"), FakeSession.With(Jobs.New("J-009", "ready"), Jobs.New("J-001", "ready").With("base", "J-009")))).Message);
    }

    [Fact]
    public void A_clone_or_fetch_that_fails_blocks_the_merge()
    {
        _work.EnsureClone(Arg.Any<JsonObject>(), "J-001").Returns("clone of o/r failed: x");
        Assert.Equal("merge blocked: clone of o/r failed: x", Blocked(Ready(), "merge-blocked"));

        _work.EnsureClone(Arg.Any<JsonObject>(), "J-001").Returns((string?)null);
        _work.Fetch(Wt).Returns(new GitResult(1, "timeout"));
        var s = Ready();
        Assert.Equal("merge blocked: fetch failed", Blocked(s, "merge-blocked"));
        Assert.Equal("fetch failed: timeout", (string?)s.Job("J-001")["flag"]!["detail"]);
    }

    [Fact]
    public void Uncommitted_changes_or_nothing_to_merge_block_the_merge()
    {
        _git.On("diff --name-only HEAD", 0, "README.md\nsrc/a.cs");
        var s = Ready();
        Assert.Equal("merge blocked: uncommitted changes", Blocked(s, "merge-blocked"));
        Assert.Equal("uncommitted changes in the work dir: README.md, src/a.cs", (string?)s.Job("J-001")["flag"]!["detail"]);
        Assert.Empty(_git.Ran("rev-list"));

        _git.On("diff --name-only HEAD", 0, "").On("rev-list --count", 0, "0");
        Assert.Equal("merge blocked: nothing to merge", Blocked(Ready(), "merge-blocked"));
    }

    [Theory]
    [InlineData("escalated")]
    [InlineData("usage-limit")]
    [InlineData("decision")]
    public void A_job_that_never_built_is_refused_before_the_gate_and_keeps_its_flag(string reason)
    {
        _work.GateGreen(Arg.Any<Job>()).Returns(false);
        // J-061: a GitHub 502 at checkout, so the job left build with nothing built.
        var s = FakeSession.With(Jobs.New("J-001", "ready")
            .With("flag", new JsonObject { ["reason"] = reason, ["detail"] = "work dir: GitHub 502", ["session"] = "s1" })
            .With("history", JsonNode.Parse("""[{"from":"approved","to":"build","by":"runner"},{"from":"build","to":"ready","by":"runner"}]""")));
        var before = s.Board.ToJsonString();

        var e = Assert.Throws<FactoryException>(() => Sut.Run(Args("merge", "J-001"), s));

        Assert.Equal("merge refused: J-001 was never built (work dir: GitHub 502); Rework it", e.Message);
        Assert.Equal((before, 0), (s.Board.ToJsonString(), s.Events.Count));
        _work.DidNotReceiveWithAnyArgs().EnsureClone(default!, default!);
        _work.DidNotReceiveWithAnyArgs().Gate(default!, default!);
    }

    [Theory]
    [InlineData("escalated", "review")]
    [InlineData("out-of-scope", "ready")]
    public void A_flagged_job_that_was_built_can_still_be_merged(string reason, string to)
    {
        var s = Ready();
        s.Job("J-001").With("flag", new JsonObject { ["reason"] = reason, ["detail"] = "x" })
            .With("history", new JsonArray(new JsonObject { ["from"] = "build", ["to"] = to }));

        Assert.Equal(0, Sut.Run(Args("merge", "J-001"), s).ExitCode);
    }

    [Fact]
    public void Without_a_green_gate_at_the_head_the_gate_runs_first()
    {
        _work.GateGreen(Arg.Any<Job>()).Returns(false, true);
        var s = Ready();

        Sut.Run(Args("merge", "J-001"), s);

        _work.Received(1).Gate(s, "J-001");
        _work.Received(1).CompleteMerge(s, Arg.Any<Job>(), "m123");
    }

    private static readonly GitHubResponse NotMergeable = new(405, JsonNode.Parse("""{"message":"Pull Request is not mergeable"}"""), "Pull Request is not mergeable");

    private static JsonObject PrThatIs(bool? mergeable) => new() { ["merged"] = false, ["mergeable"] = mergeable };

    [Fact]
    public void A_merge_refused_while_GitHub_still_works_out_the_PR_is_asked_again_once_it_knows()
    {
        _gh.Send(HttpMethod.Put, Arg.Any<string>(), Arg.Any<JsonNode?>()).Returns(NotMergeable, new GitHubResponse(200, JsonNode.Parse("""{"sha":"m123"}"""), null));
        _gh.Pr("o/r", 4).Returns(PrThatIs(null), PrThatIs(null), PrThatIs(true));
        var s = Ready();

        Assert.Equal(0, Sut.Run(Args("merge", "J-001"), s).ExitCode);

        Assert.Equal(2, _pause.Sleeps.Count);
        // Nothing else waits for the board meanwhile.
        Assert.Equal(1, s.Unlocks);
        _gh.Received(2).Send(HttpMethod.Put, "/repos/o/r/pulls/4/merge", Arg.Any<JsonNode?>());
        _work.Received(1).CompleteMerge(s, Arg.Is<Job>(j => ReferenceEquals(j.Node, s.Job("J-001"))), "m123");
    }

    [Theory]
    [InlineData(false, 0, 1)]
    [InlineData(null, 30, 1)]
    [InlineData(true, 0, 2)]
    public void A_merge_GitHub_goes_on_refusing_blocks_the_job(bool? mergeable, int waits, int asked)
    {
        _gh.Send(HttpMethod.Put, Arg.Any<string>(), Arg.Any<JsonNode?>()).Returns(NotMergeable);
        _gh.Pr("o/r", 4).Returns(_ => PrThatIs(mergeable));
        var s = Ready();

        Assert.Contains("not mergeable", Assert.Throws<FactoryException>(() => Sut.Run(Args("merge", "J-001"), s)).Message, StringComparison.Ordinal);

        Assert.Equal(("ready", "merge-blocked"), ((string?)s.Job("J-001")["stage"], (string?)s.Job("J-001")["flag"]!["reason"]));
        Assert.Equal(waits, _pause.Sleeps.Count);
        _gh.Received(asked).Send(HttpMethod.Put, "/repos/o/r/pulls/4/merge", Arg.Any<JsonNode?>());
    }

    [Fact]
    public void A_job_that_left_ready_while_GitHub_was_waited_for_is_not_merged()
    {
        _gh.Send(HttpMethod.Put, Arg.Any<string>(), Arg.Any<JsonNode?>()).Returns(NotMergeable);
        _gh.Pr("o/r", 4).Returns(PrThatIs(null), PrThatIs(true));
        var s = Ready();
        s.WhileUnlocked = b => b["jobs"]![0]!["stage"] = "done";

        Assert.Equal("merge refused: J-001 is in 'done', needs ready", Assert.Throws<FactoryException>(() => Sut.Run(Args("merge", "J-001"), s)).Message);

        _gh.Received(1).Send(HttpMethod.Put, Arg.Any<string>(), Arg.Any<JsonNode?>());
    }

    /// <summary>main has commits the branch does not, until it is merged in.</summary>
    private void MainMoved()
    {
        var behind = true;
        _git.On("merge-base --is-ancestor origin/main factory/J-001", () => new GitResult(behind ? 1 : 0, ""));
        _git.On("merge --no-edit origin/main", () => { behind = false; return new GitResult(0, ""); });
    }

    [Fact]
    public void When_main_has_moved_it_is_merged_in_and_the_gate_runs_on_the_two_together()
    {
        MainMoved();
        // The gate was green at the old head; the merge moves it.
        _work.GateGreen(Arg.Any<Job>()).Returns(_ => _git.Ran("merge --no-edit origin/main").Count == 0 || _work.ReceivedCalls().Any(c => c.GetMethodInfo().Name == "Gate"));
        var s = Ready();

        Assert.Equal(0, Sut.Run(Args("merge", "J-001"), s).ExitCode);

        Assert.Equal(Wt, Assert.Single(_git.Ran("merge --no-edit origin/main")).Dir);
        _work.Received(1).Gate(s, "J-001");
        _work.Received(1).CompleteMerge(s, Arg.Any<Job>(), "m123");
    }

    [Fact]
    public void A_main_that_conflicts_is_undone_and_blocks_the_merge_naming_the_files()
    {
        _git.On("merge-base --is-ancestor", 1).On("merge --no-edit origin/main", 1, "CONFLICT").On("diff --name-only --diff-filter=U", 0, "src/a.tsx\nsrc/b.cs");
        var s = Ready();

        Assert.Equal("merge blocked: conflicts with main", Blocked(s, "merge-blocked"));

        Assert.Equal("conflicts with main in src/a.tsx, src/b.cs; Rework it, and the builder merges main first", (string?)s.Job("J-001")["flag"]!["detail"]);
        Assert.Single(_git.Ran("merge --abort"));
        _work.DidNotReceiveWithAnyArgs().Gate(default!, default!);
    }

    [Fact]
    public void A_main_that_moves_again_while_the_gate_runs_blocks_the_merge()
    {
        var checks = 0;
        _git.On("merge-base --is-ancestor", () => new GitResult(++checks == 1 ? 0 : 1, ""));
        _work.GateGreen(Arg.Any<Job>()).Returns(false, true);

        Assert.Equal("merge blocked: main moved while the gate ran; merge again", Blocked(Ready(), "merge-blocked"));
    }

    [Fact]
    public void A_job_that_left_ready_while_the_gate_ran_is_not_merged()
    {
        _work.GateGreen(Arg.Any<Job>()).Returns(false, true);
        var s = Ready();
        _work.Gate(s, "J-001").Returns(_ => { s.Job("J-001")["stage"] = "done"; return null; });

        Assert.Equal("merge refused: J-001 is in 'done', needs ready", Assert.Throws<FactoryException>(() => Sut.Run(Args("merge", "J-001"), s)).Message);

        _work.DidNotReceiveWithAnyArgs().Publish(default!, default!);
    }

    [Fact]
    public void A_gate_that_cannot_run_or_runs_red_blocks_the_merge()
    {
        _work.GateGreen(Arg.Any<Job>()).Returns(false);
        _work.Gate(Arg.Any<IBoardSession>(), "J-001").Returns("no gate commands in the spec");
        Assert.Equal("merge blocked: no gate commands in the spec", Blocked(Ready(), "merge-blocked"));

        _work.Gate(Arg.Any<IBoardSession>(), "J-001").Returns((string?)null);
        var s = Ready();
        Assert.Equal("merge refused: gate red", Blocked(s, "gate-failed"));
        Assert.Equal("gate", (string?)s.Events.Single()["by"]);
    }

    [Fact]
    public void A_failed_publish_retarget_or_GitHub_merge_blocks_the_merge_with_GitHubs_message()
    {
        _work.Publish(Arg.Any<IBoardSession>(), Arg.Any<Job>()).Returns(((string?)null, "push failed: x"));
        Assert.Equal("merge blocked: push failed: x", Blocked(Ready(), "merge-blocked"));

        _work.Publish(Arg.Any<IBoardSession>(), Arg.Any<Job>()).Returns(("u4", (string?)null));
        _gh.Send(HttpMethod.Patch, Arg.Any<string>(), Arg.Any<JsonNode?>()).Returns(new GitHubResponse(422, JsonNode.Parse("""{"message":"no base"}"""), null));
        Assert.Equal("merge blocked: GitHub 422: no base", Blocked(FakeSession.With(Jobs.New("J-009", "done"), Jobs.New("J-001", "ready").With("base", "J-009").With("pr", new JsonObject { ["number"] = 4 })), "merge-blocked"));

        _gh.Send(HttpMethod.Put, Arg.Any<string>(), Arg.Any<JsonNode?>()).Returns(new GitHubResponse(405, JsonNode.Parse("""{"message":"Pull Request is not mergeable"}"""), null));
        var e = Assert.Throws<FactoryException>(() => Sut.Run(Args("merge", "J-001"), Ready()));
        Assert.Equal("merge blocked: GitHub 405: Pull Request is not mergeable", e.Message);
    }
}
