using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary><c>deep-review</c> and what <c>read-reviews</c> does with it: once per job, after every other review passed (contract, "The deep review").</summary>
public class DeepReviewCommandTests : CommandTestBase
{
    private readonly FakeGit _git = new();
    private readonly ITemplateProvenance _provenance = Substitute.For<ITemplateProvenance>();
    private readonly ILlmProvider _provider = Substitute.For<ILlmProvider>();
    private readonly FakeClaude _claude = new();
    private readonly Dictionary<string, string?> _env = [];

    private sealed class FakeClaude : IIdeaClaude
    {
        public JsonObject? Result;
        public readonly List<string> Before = [];
        public (int Code, string Err) Exit = (0, "");
        public Exception? Throws;
        public string File = "", WorkDir = "";
        public IReadOnlyList<string> Args = [];
        public IReadOnlyDictionary<string, string?> Env = new Dictionary<string, string?>();
        public int Runs;
        public TimeSpan Limit;

        public (int Code, string Err) Run(string file, IReadOnlyList<string> args, string workDir, IReadOnlyDictionary<string, string?> env, string stdin, Action<string> line) =>
            throw new InvalidOperationException("a deep review has a time limit");

        public (int Code, string Err) Run(string file, IReadOnlyList<string> args, string workDir, IReadOnlyDictionary<string, string?> env, string stdin, Action<string> line, TimeSpan limit)
        {
            Limit = limit;
            Runs++;
            (File, Args, WorkDir, Env) = (file, args, workDir, env);
            if (Throws is not null) throw Throws;
            line("""{"type":"system","subtype":"init"}""");
            line("not json");
            Before.ForEach(line);
            if (Result is not null) line(Result.ToJsonString());
            return Exit;
        }

        public string After(string option) => Args[Args.ToList().IndexOf(option) + 1];
    }

    public DeepReviewCommandTests()
    {
        _provenance.Of(Arg.Any<JsonObject>(), Arg.Any<Job>(), Arg.Any<IEnumerable<string>>()).Returns([]);
        _provider.ChildEnvironment().Returns(new Dictionary<string, string?> { ["ANTHROPIC_API_KEY"] = null });
        Paths.EnvFile.Returns(Path.Combine(Home, ".env"));
        _git.On("diff --name-only", 0, "README.md\nsrc/a.ts");
        foreach (var role in Stages.Roles) Files.Put(JobFile("J-001", $"round-1/review-{role}.md"), "Verdict: PASS");
        _claude.Result = Answer();
    }

    private static JsonObject Answer(bool blocks = false, string? leaveOut = null) => new()
    {
        ["type"] = "result", ["is_error"] = false, ["total_cost_usd"] = 0.83, ["duration_ms"] = 90000,
        ["structured_output"] = new JsonObject
        {
            ["findings"] = new JsonArray(new JsonObject
            {
                ["file"] = "src/a.ts", ["line"] = 3, ["summary"] = "Typing is lost", ["scenario"] = "Type while it saves", ["fix"] = "Clear on submit",
                ["causedByDiff"] = true, ["normalUse"] = blocks, ["effect"] = "loses-data", ["item"] = "lost-input",
            }),
            ["checklist"] = new JsonObject([.. StandardChecklist.Items.Where(i => i.Name != leaveOut)
                .Select(i => KeyValuePair.Create<string, JsonNode?>(i.Name, new JsonObject { ["result"] = "looked-at", ["read"] = "a.ts" }))]),
        },
    };

    private static FakeSession Board(int round = 1) => FakeSession.With(Jobs.New("J-001", "review", round).With("costUsd", 2.0));

    private CommandResult Deep(FakeSession s) =>
        new DeepReviewCommand(Paths, Files, _git, _provenance, _provider, _claude, new CliEnvironment(_env, Home, "\n", "a", "t", "b"), Clock).Run(Args("deep-review", "J-001"), s);

    private string Read(FakeSession s) => Assert.Single(new ReadReviewsCommand(Paths, Files, DotEnv, Clock).Run(Args("read-reviews", "J-001"), s).Out);
    private static JsonObject Of(FakeSession s) => s.Job("J-001")["deepReview"]!.AsObject();

    [Fact]
    public void A_job_whose_reviews_pass_owes_the_deep_review_before_it_goes_on()
    {
        var s = Board();

        Assert.Equal(("deep-review", "review"), (Read(s), (string?)s.Job("J-001")["stage"]));
        Assert.Empty(s.Events);

        Deep(s);
        Assert.Equal("approve", Read(s));
    }

    [Fact]
    public void A_job_another_review_sends_back_is_not_deep_reviewed_yet()
    {
        Files.Put(JobFile("J-001", "round-1/review-ux.md"), "Verdict: CHANGES");

        Assert.Equal("build", Read(Board()));
    }

    [Fact]
    public void A_bootstrap_and_a_board_with_it_off_go_straight_on()
    {
        var bootstrap = Board();
        bootstrap.Job("J-001")["kind"] = "bootstrap";
        Assert.Equal("approve", Read(bootstrap));

        DotEnv.Get("FACTORY_DEEP_REVIEW").Returns("off");
        Assert.Equal("approve", Read(Board()));
    }

    [Fact]
    public void What_a_user_would_hit_sends_the_job_back_once_and_the_next_round_is_not_deep_reviewed_again()
    {
        _claude.Result = Answer(blocks: true);
        var s = Board();

        Assert.Equal(["Verdict: CHANGES"], Deep(s).Out);
        Assert.Equal("build", Read(s));
        Assert.Equal(2, (int)s.Job("J-001")["round"]!);

        s.Job("J-001")["stage"] = "review";
        foreach (var role in Stages.Roles) Files.Put(JobFile("J-001", $"round-2/review-{role}.md"), "Verdict: PASS");
        Assert.Equal("approve", Read(s));
        Assert.Contains("already had its deep review", Assert.Throws<FactoryException>(() => { s.Job("J-001")["stage"] = "review"; Deep(s); }).Message);
        Assert.Equal(1, _claude.Runs);
    }

    [Fact]
    public void With_no_pass_left_its_findings_are_what_the_human_reads()
    {
        _claude.Result = Answer(blocks: true);
        foreach (var role in Stages.Roles) Files.Put(JobFile("J-001", $"round-5/review-{role}.md"), "Verdict: PASS");
        var s = Board(round: 5);
        Deep(s);

        Assert.Equal("ready", Read(s));
        Assert.Equal("CHANGES from deep after 5 passes", (string?)s.Job("J-001")["flag"]!["detail"]);
        Assert.Contains("Typing is lost", (string?)s.Job("J-001")["flag"]!["why"]);
    }

    [Fact]
    public void It_leaves_the_file_the_record_the_cost_and_the_agents_time()
    {
        _provenance.Of(Arg.Any<JsonObject>(), Arg.Any<Job>(), Arg.Any<IEnumerable<string>>()).Returns(["src/a.ts"]);
        var s = Board();

        Assert.Equal(["Verdict: PASS"], Deep(s).Out);

        var md = Files.Text(JobFile("J-001", "round-1/review-deep.md"));
        Assert.StartsWith("Verdict: PASS\n", md);
        Assert.StartsWith("- `src/a.ts:3`", SpecText.Section(md, "Template gaps")!.Trim());
        Assert.Equal(("done", 1, "PASS", 0.83, Now), ((string?)Of(s)["status"], (int)Of(s)["round"]!, (string?)Of(s)["verdict"], (double)Of(s)["costUsd"]!, (string?)Of(s)["at"]));
        Assert.Equal(2.83, (double)s.Job("J-001")["costUsd"]!);
        Assert.Equal(["agent-start", "agent-stop"], s.Kinds);
        Assert.All(s.Events, e => Assert.Equal(("deep-reviewer", 1), ((string?)e["agent"], (int)e["round"]!)));
        Assert.Contains("\"structured_output\"", Files.Text(JobFile("J-001", "deep-review.jsonl")));
        Assert.Equal(1, s.Unlocks);
    }

    [Fact]
    public void Claude_gets_the_skill_the_apps_checklist_a_cap_and_nothing_it_could_write_with()
    {
        Files.Put(Path.Combine(Home, "checklist.json"), """{"items":[{"name":"money","lookFor":"A price held as a double","app":"o/r","on":true},{"name":"tax","lookFor":"x","app":"o/other","on":true}]}""");
        _claude.Result!["structured_output"]!["checklist"]!["money"] = new JsonObject { ["result"] = "looked-at", ["read"] = "a.ts" };
        var s = Board();

        Assert.Equal(["Verdict: PASS"], Deep(s).Out);

        Assert.StartsWith("/code-review medium refs/remotes/factory/base...HEAD", _claude.After("-p"));
        Assert.Contains("spec.md", _claude.After("-p"));
        Assert.Equal(("3", "sonnet", "Skill,Read,Grep,Glob,Bash", "", "default"),
            (_claude.After("--max-budget-usd"), _claude.After("--model"), _claude.After("--tools"), _claude.After("--setting-sources"), _claude.After("--permission-mode")));
        Assert.Contains("--strict-mcp-config", _claude.Args);
        Assert.Contains("\"money\"", _claude.After("--json-schema"));
        Assert.DoesNotContain("\"tax\"", _claude.After("--json-schema"));
        Assert.Contains("- `money`: A price held as a double", Files.Text(JobFile("J-001", "deep-review-checklist.md")));
        Assert.Equal(Path.Combine(Work, "jobs", "J-001"), _claude.WorkDir);
        Assert.True(_claude.Env.TryGetValue("ANTHROPIC_API_KEY", out var key) && key is null);

        var rules = JsonNode.Parse(Files.Text(_claude.After("--settings"))!)!["permissions"]!;
        var allow = rules["allow"]!.AsArray().Select(a => (string)a!).ToList();
        Assert.Contains("Bash(git diff*)", allow);
        Assert.DoesNotContain(allow, a => a.Contains("factory") || a.Contains("npm") || a.Contains("commit") || a.Contains("Edit") || a.Contains("Write"));
        var deny = rules["deny"]!.AsArray().Select(a => (string?)a).ToList();
        Assert.Contains("Edit", deny);
        // The factory's .env holds its GitHub credentials: no rule may open it, and git must not read or write around that.
        Assert.Contains($"Read({ClaudeCli.RulePath(Paths.EnvFile!)})", deny);
        Assert.DoesNotContain(allow, a => new[] { "cat", "head", "tail", "grep" }.Any(c => a.Contains($"({c} ")));
        Assert.Contains("Bash(*--no-index*)", deny);
        Assert.Contains("Bash(*--output*)", deny);
    }

    public static TheoryData<string, string> Failures => new()
    {
        { """{"type":"result","is_error":true,"subtype":"error_max_budget_usd","result":"Reached maximum budget","total_cost_usd":3.01}""", "Reached maximum budget" },
        { """{"type":"result","is_error":true,"subtype":"error_max_budget_usd","total_cost_usd":3.01}""", "error_max_budget_usd" },
        { """{"type":"result","is_error":false,"result":"done","total_cost_usd":0.4}""", "claude handed in no answer: done" },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void A_review_that_does_not_finish_lets_the_job_go_on_and_says_so(string result, string why)
    {
        _claude.Result = JsonNode.Parse(result)!.AsObject();
        var s = Board();

        Assert.StartsWith("unfinished: ", Assert.Single(Deep(s).Out));

        Assert.Equal(("unfinished", null), ((string?)Of(s)["status"], (string?)Of(s)["verdict"]));
        Assert.Contains(why, (string?)Of(s)["detail"]);
        Assert.StartsWith("the deep review did not finish: ", (string?)s.Events[^1]["detail"]);
        Assert.Equal(2 + (double)_claude.Result["total_cost_usd"]!, (double)s.Job("J-001")["costUsd"]!, 4);
        Assert.Null(Files.ReadText(JobFile("J-001", "round-1/review-deep.md")));
        Assert.Equal("approve", Read(s));
    }

    /// <summary>Seen live on 2026-12-29: the skill's forked agent handed its answer in and stopped, so the result line had none.</summary>
    [Fact]
    public void An_answer_only_the_skills_own_agent_handed_in_counts()
    {
        var answer = Answer(blocks: true)["structured_output"]!;
        JsonObject Call(JsonNode input) => new()
        {
            ["type"] = "assistant", ["parent_tool_use_id"] = "forked-command-code-review",
            ["message"] = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "x" }, new JsonObject { ["type"] = "tool_use", ["name"] = "StructuredOutput", ["input"] = input }) },
        };
        _claude.Before.Add(Call(new JsonObject()).ToJsonString());
        _claude.Before.Add(Call(answer.DeepClone()).ToJsonString());
        _claude.Result!.Remove("structured_output");

        Assert.Equal(["Verdict: CHANGES"], Deep(Board()).Out);

        // What the result line says still comes first.
        _claude.Result = Answer();
        Assert.Equal(["Verdict: PASS"], Deep(Board()).Out);
    }

    [Fact]
    public void A_checklist_item_left_out_a_crash_and_a_claude_that_will_not_start_do_not_finish_either()
    {
        _claude.Result = Answer(leaveOut: "async");
        var s = Board();
        Deep(s);
        Assert.Equal("the review left out async", (string?)Of(s)["detail"]);

        (_claude.Result, _claude.Exit) = (null, (1, "boom"));
        s = Board();
        Deep(s);
        Assert.Equal("claude exited with exit 1: boom", (string?)Of(s)["detail"]);

        _claude.Throws = new System.ComponentModel.Win32Exception("no such file");
        s = Board();
        Deep(s);
        Assert.Contains("no such file", (string?)Of(s)["detail"]);
        Assert.Equal(["agent-start", "agent-stop", "note"], s.Kinds);
    }

    /// <summary>Killed with its shell, it leaves no result: asked for again, it must not be paid for again.</summary>
    [Fact]
    public void One_that_was_stopped_half_way_does_not_run_again()
    {
        var s = Board();
        s.Job("J-001")["deepReview"] = new JsonObject { ["status"] = "running", ["round"] = 1, ["at"] = Now };

        Assert.Equal("deep-review", Read(s));
        Assert.Equal(["unfinished: it was stopped before it finished"], Deep(s).Out);

        Assert.Equal(0, _claude.Runs);
        Assert.Equal("unfinished", (string?)Of(s)["status"]);
        Assert.Equal("approve", Read(s));
    }

    [Fact]
    public void It_is_on_record_before_claude_starts_and_has_half_an_hour()
    {
        var s = Board();
        string? during = null;
        s.WhileUnlocked = b => during = (string?)b["jobs"]![0]!["deepReview"]!["status"];

        Deep(s);

        Assert.Equal(("running", TimeSpan.FromMinutes(30)), (during, _claude.Limit));
    }

    /// <summary>The job went on as unfinished meanwhile: its cost still counts, its verdict no longer does.</summary>
    [Fact]
    public void An_answer_that_comes_after_the_job_went_on_only_adds_its_cost()
    {
        var s = Board();
        s.WhileUnlocked = b => b["jobs"]![0]!["deepReview"]!["status"] = "unfinished";

        Deep(s);

        Assert.Equal(("unfinished", 2.83), ((string?)Of(s)["status"], (double)s.Job("J-001")["costUsd"]!));
    }

    [Fact]
    public void Whatever_stops_it_the_job_goes_on()
    {
        _claude.Throws = new UnauthorizedAccessException("denied");
        var s = Board();
        Deep(s);
        Assert.Equal(("unfinished", "denied"), ((string?)Of(s)["status"], (string?)Of(s)["detail"]));

        Files.Put(Path.Combine(Home, "checklist.json"), "{ not json");
        s = Board();
        Deep(s);
        Assert.Contains("checklist.json cannot be read", (string?)Of(s)["detail"]);
        Assert.Equal("approve", Read(s));
    }

    [Fact]
    public void A_change_that_is_only_documentation_is_skipped_with_a_note_and_no_claude()
    {
        _git.On("diff --name-only", 0, "README.md\ndocs/a.png");
        var s = Board();

        Assert.Equal(["skipped: the change is only documentation"], Deep(s).Out);

        Assert.Equal(("skipped", 0), ((string?)Of(s)["status"], _claude.Runs));
        Assert.Equal("deep review skipped: the change is only documentation", (string?)Assert.Single(s.Events)["detail"]);
        Assert.Equal("approve", Read(s));
    }

    [Fact]
    public void It_runs_only_for_a_job_in_review()
    {
        var s = FakeSession.With(Jobs.New("J-001", "build"));

        Assert.Throws<FactoryException>(() => Deep(s));
        Assert.Equal(0, _claude.Runs);
    }

    [Fact]
    public void A_job_that_left_review_while_it_ran_keeps_its_place()
    {
        var s = Board();
        s.WhileUnlocked = b => b["jobs"]![0]!["stage"] = "ready";

        Deep(s);

        Assert.Equal(("ready", "done"), ((string?)s.Job("J-001")["stage"], (string?)Of(s)["status"]));
    }

    /// <summary>It is started from the orchestrator's shell, whose session it must not take for its own; the provider's variables stay.</summary>
    [Fact]
    public void Its_claude_does_not_get_the_orchestrators_session()
    {
        _provider.ChildEnvironment().Returns(new Dictionary<string, string?> { ["CLAUDE_CODE_USE_FOUNDRY"] = "1" });

        Deep(Board());

        foreach (var name in new[] { "CLAUDECODE", "CLAUDE_CODE_SESSION_ID", "CLAUDE_CODE_CHILD_SESSION", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_EFFORT" })
            Assert.True(_claude.Env.TryGetValue(name, out var v) && v is null, name);
        Assert.Equal("1", _claude.Env["CLAUDE_CODE_USE_FOUNDRY"]);
    }

    [Fact]
    public void Tests_can_stand_in_for_claude()
    {
        _env["FACTORY_CLAUDE_CMD"] = """["fake","one"]""";

        Deep(Board());

        Assert.Equal(("fake", "one", "-p"), (_claude.File, _claude.Args[0], _claude.Args[1]));
    }
}
