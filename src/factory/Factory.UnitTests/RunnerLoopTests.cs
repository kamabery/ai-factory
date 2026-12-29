using System.Text.Json.Nodes;
using Factory.Core;
using Factory.Runner;
using Factory.Runner.Abstractions;
using Factory.Store.Abstractions;
using NSubstitute;
using NSubstitute.Extensions;

namespace Factory.UnitTests;

public class RunnerLoopTests : CommandTestBase
{
    /// <summary>factory.ps1 as the runner sees it: a queue, each job's stage, and every call recorded.</summary>
    private sealed class FakeFactory : IFactoryCommands
    {
        public readonly List<string> Queue = [];
        public readonly Dictionary<string, JsonObject> Jobs = [];
        public readonly List<string> Calls = [];
        public readonly Dictionary<string, FactoryResult> Answers = [];
        public string? Canary;

        /// <summary>The done jobs whose evaluation is due, oldest first.</summary>
        public readonly List<string> Evals = [];

        /// <summary>The issues whose proposal is due.</summary>
        public readonly List<string> Proposals = [];

        public JsonObject Add(string id, string stage = "approved")
        {
            Queue.Add(id);
            return Jobs[id] = new JsonObject { ["id"] = id, ["stage"] = stage, ["resume"] = null, ["resumeSession"] = null };
        }

        public void Stage(string id, string stage) => Jobs[id]["stage"] = stage;

        public FactoryResult Run(params string[] args)
        {
            lock (Calls) return Answer(args);
        }

        private FactoryResult Answer(string[] args)
        {
            var call = string.Join(' ', args);
            Calls.Add(call);
            // A drain that never ends (say, a canary asked for forever) fails the test instead of eating the machine.
            if (Calls.Count > 1000) throw new InvalidOperationException("runaway drain: over 1000 factory.ps1 calls");
            if (args[0] == "issue" && args[1] is "proposed" or "failed" or "limited" && !Answers.Any(a => call.StartsWith(a.Key, StringComparison.Ordinal) && args[1] != "proposed"))
            {
                if (args[1] == "failed" || !Answers.ContainsKey("issue proposed")) Proposals.Remove(args[2]);
            }
            foreach (var (prefix, answer) in Answers)
                if (call.StartsWith(prefix, StringComparison.Ordinal)) return answer;
            switch (args[0])
            {
                case "next" when args.Contains("-Eval"):
                    return new FactoryResult(0, Evals.FirstOrDefault() ?? "", "");
                case "next" when args.Contains("-Proposal"):
                    return new FactoryResult(0, Proposals.FirstOrDefault() ?? "", "");
                case "eval":
                    Evals.Remove(args[1]);
                    return new FactoryResult(0, "", "");
                case "next":
                    if (Canary is not null && args.Contains("-NeedsCanary")) return new FactoryResult(0, "canary", "");
                    return new FactoryResult(0, Queue.FirstOrDefault(id => (string?)Jobs[id]["stage"] == "approved") ?? "", "");
                case "status":
                    return new FactoryResult(0, new JsonObject { ["jobs"] = new JsonArray([.. Jobs.Values.Select(j => j.DeepClone())]) }.ToJsonString(), "");
                case "set-stage":
                    Stage(args[1], args[2]);
                    return new FactoryResult(0, "", "");
                case "checkout":
                    return new FactoryResult(0, Path.Combine(Path.GetTempPath(), "wt", args[1]), "");
                case "canary":
                    return Canary == "pass" ? new FactoryResult(0, "", "") : new FactoryResult(1, "", $"factory: canary failed: {Canary}");
                default:
                    return new FactoryResult(0, "", "");
            }
        }
    }

    private readonly FakeFactory _factory = new();
    private readonly IRunnerLock _lock = Substitute.For<IRunnerLock>();
    private readonly IClaudeRunner _claude = Substitute.For<IClaudeRunner>();
    private readonly ILlmProvider _provider = Substitute.For<ILlmProvider>();
    private readonly IRunnerStarter _starter = Substitute.For<IRunnerStarter>();
    private readonly List<string> _log = [];
    private readonly IReadOnlyDictionary<string, string?> _childEnv = new Dictionary<string, string?> { ["ANTHROPIC_API_KEY"] = null };

    public RunnerLoopTests()
    {
        _lock.TryTake().Returns(Substitute.For<IDisposable>());
        _provider.ChildEnvironment().Returns(_childEnv);
        Paths.ScriptsDir.Returns(Path.Combine(Path.GetTempPath(), "fac", "factory", "scripts"));
        var log = Substitute.For<IRunnerLog>();
        log.When(l => l.Write(Arg.Any<string>())).Do(c => { lock (_log) _log.Add(c.Arg<string>()); });
        Sut = new RunnerLoop(_lock, _factory, _claude, _provider, log, Paths, Files, _starter, DotEnv, Microsoft.Extensions.Options.Options.Create(new RunnerOptions()));
    }

    private RunnerLoop Sut { get; }

    /// <summary>claude, as one pass moves the job: to <paramref name="stage"/>, with <paramref name="result"/> as its result line.</summary>
    private void Claude(string stage, string? result = """{"type":"result","total_cost_usd":0.5,"duration_ms":2000}""", int code = 0) =>
        _claude.Configure().Run(default!, default!, default!, default!, default!, default!).ReturnsForAnyArgs(c =>
        {
            _factory.Stage(c.ArgAt<string>(0), stage);
            return new ClaudeRun(code, result is null ? null : JsonNode.Parse(result)!.AsObject());
        });

    private int Index(string call) => _factory.Calls.IndexOf(call);

    [Fact]
    public void Drains_the_queue_in_order_publishing_each_finished_job_and_sweeps_when_drained()
    {
        _factory.Add("J-001");
        _factory.Add("J-002");
        Claude(Stages.Ready);

        Assert.Equal("drained", Sut.Run());

        Assert.True(Index("set-stage J-001 build -By runner") < Index("checkout J-001"));
        Assert.True(Index("checkout J-001") < Index("set-stage J-002 build -By runner"));
        Assert.Contains("set-cost J-001 0.5 2000", _factory.Calls);
        Assert.Contains("publish J-001", _factory.Calls);
        Assert.Equal("sweep", _factory.Calls[^1]);
        Assert.Equal([$"start pid={Environment.ProcessId}", "take J-001", "claude J-001 exit=0 result=yes", "cost J-001 usd=0.5 ms=2000 in=0 out=0", "stage J-001 ready",
            "take J-002", "claude J-002 exit=0 result=yes", "cost J-002 usd=0.5 ms=2000 in=0 out=0", "stage J-002 ready", "exit drained"], _log);
        _claude.Received(1).Run("J-001", Arg.Is<string>(p => p == $"/factory:factory run J-001 {Paths.Home.Replace('\\', '/')} {Path.Combine(Path.GetTempPath(), "fac", "factory", "templates").Replace('\\', '/')}"),
            Path.Combine(Path.GetTempPath(), "wt", "J-001"), JobFile("J-001", "run-1.jsonl"), Arg.Any<IReadOnlyDictionary<string, string?>>(), "");
    }

    [Fact]
    public void A_job_s_claude_runs_on_the_provider_with_background_tasks_off()
    {
        _factory.Add("J-001");
        Claude(Stages.Ready);
        IReadOnlyDictionary<string, string?>? env = null;
        _claude.WhenForAnyArgs(c => c.Run(default!, default!, default!, default!, default!, default!)).Do(c => env = c.ArgAt<IReadOnlyDictionary<string, string?>>(4));

        Sut.Run();

        Assert.Equal("1", env!["CLAUDE_CODE_DISABLE_BACKGROUND_TASKS"]);
        Assert.True(env.ContainsKey("ANTHROPIC_API_KEY") && env["ANTHROPIC_API_KEY"] is null);
    }

    [Fact]
    public void Does_nothing_while_another_runner_holds_the_lock()
    {
        _lock.TryTake().Returns((IDisposable?)null);

        Assert.Equal("locked", Sut.Run());

        Assert.Empty(_factory.Calls);
        Assert.Empty(_log);
    }

    [Fact]
    public void The_next_run_log_is_numbered_after_the_ones_there()
    {
        _factory.Add("J-001");
        Files.Put(JobFile("J-001", "run-1.jsonl"), "{}");
        Files.Put(JobFile("J-001", "round-1/run-9.jsonl"), "{}");
        Claude(Stages.Ready);

        Sut.Run();

        _claude.Received(1).Run("J-001", Arg.Any<string>(), Arg.Any<string>(), JobFile("J-001", "run-2.jsonl"), Arg.Any<IReadOnlyDictionary<string, string?>>(), "");
    }

    [Fact]
    public void Runs_the_canary_once_before_a_deployable_job_and_logs_how_it_went()
    {
        _factory.Add("J-001");
        _factory.Canary = "pass";
        Claude(Stages.Ready);

        Sut.Run();

        Assert.Equal(["next -NeedsCanary", "canary", "next"], _factory.Calls.Take(3));
        Assert.Equal("canary pass", _log[1]);

        _log.Clear();
        _factory.Calls.Clear();
        _factory.Canary = "Error: boom";
        new RunnerLoop(_lock, _factory, _claude, _provider, LogTo(_log), Paths, Files, _starter, DotEnv, Microsoft.Extensions.Options.Options.Create(new RunnerOptions())).Run();
        Assert.Equal("canary failed: Error: boom", _log[1]);
        Assert.Single(_factory.Calls, c => c == "canary");
    }

    private static IRunnerLog LogTo(List<string> lines)
    {
        var log = Substitute.For<IRunnerLog>();
        log.When(l => l.Write(Arg.Any<string>())).Do(c => { lock (lines) lines.Add(c.Arg<string>()); });
        return log;
    }

    [Fact]
    public void Logs_what_the_sweep_started_or_why_it_failed_without_failing_the_drain()
    {
        _factory.Answers["sweep"] = new FactoryResult(0, "J-004\ncanary", "");
        Assert.Equal("drained", Sut.Run());
        Assert.Contains("sweep started: J-004 canary", _log);

        _factory.Answers["sweep"] = new FactoryResult(1, "", "factory: hcp down");
        Assert.Equal("drained", Sut.Run());
        Assert.Contains("sweep failed: factory: hcp down", _log);
    }

    [Fact]
    public void A_provider_that_cannot_run_the_job_escalates_it_without_a_checkout_or_claude()
    {
        _factory.Add("J-001");
        _provider.ChildEnvironment().Returns(_ => throw new FactoryException("no FACTORY_FOUNDRY_RESOURCE"));

        Sut.Run();

        Assert.Contains("set-stage J-001 ready -By runner -Reason escalated -Detail provider: no FACTORY_FOUNDRY_RESOURCE", _factory.Calls);
        Assert.DoesNotContain("checkout J-001", _factory.Calls);
        Assert.Contains("provider J-001 failed: provider: no FACTORY_FOUNDRY_RESOURCE", _log);
        _claude.DidNotReceiveWithAnyArgs().Run(default!, default!, default!, default!, default!, default!);
    }

    [Fact]
    public void A_checkout_that_fails_escalates_with_factory_ps1s_reason()
    {
        _factory.Add("J-001");
        _factory.Answers["checkout J-001"] = new FactoryResult(1, "", "factory: clone of o/r failed: x");

        Sut.Run();

        Assert.Contains("set-stage J-001 ready -By runner -Reason escalated -Detail work dir: factory: clone of o/r failed: x", _factory.Calls);
        Assert.Contains("checkout J-001 failed: factory: clone of o/r failed: x", _log);
    }

    [Fact]
    public void A_resumed_job_continues_its_session_in_the_stage_it_stopped_in_and_a_redeployed_one_at_deploy()
    {
        var j = _factory.Add("J-001");
        j["resume"] = "review";
        j["resumeSession"] = "sess-1";
        var k = _factory.Add("J-002");
        k["resume"] = "deploy";
        Claude(Stages.Ready);

        Sut.Run();

        Assert.Contains("set-stage J-001 review -By runner", _factory.Calls);
        Assert.Contains("set-stage J-002 deploy -By runner", _factory.Calls);
        _claude.Received(1).Run("J-001", Arg.Is<string>(p => p.StartsWith("A usage limit stopped this run", StringComparison.Ordinal)), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string?>>(), "sess-1");
    }

    [Fact]
    public void A_usage_limit_flags_the_job_with_its_session_and_stops_the_drain_without_publishing()
    {
        _factory.Add("J-001");
        _factory.Add("J-002");
        Claude(Stages.Build, """{"type":"result","is_error":true,"api_error_status":429,"api_error":"usage_limit_reached","result":"5-hour limit","session_id":"sess-027","total_cost_usd":0.38,"duration_ms":10}""", 1);

        Assert.Equal("usage-limit", Sut.Run());

        Assert.Contains("set-stage J-001 ready -By runner -Reason usage-limit -Detail 5-hour limit -Session sess-027", _factory.Calls);
        Assert.DoesNotContain("publish J-001", _factory.Calls);
        Assert.DoesNotContain("set-stage J-002 build -By runner", _factory.Calls);
        Assert.Equal("exit usage-limit", _log[^1]);
    }

    [Fact]
    public void A_usage_limit_passes_on_the_time_the_run_said_it_resets()
    {
        _factory.Add("J-001");
        _claude.Configure().Run(default!, default!, default!, default!, default!, default!).ReturnsForAnyArgs(_ =>
        {
            _factory.Stage("J-001", Stages.Build);
            return new ClaudeRun(1, JsonNode.Parse("""{"api_error":"usage_limit_reached","result":"limit","session_id":"s-1"}""")!.AsObject(), DateTimeOffset.FromUnixTimeSeconds(1797873600));
        });

        Sut.Run();

        Assert.Contains("set-stage J-001 ready -By runner -Reason usage-limit -Detail limit -Session s-1 -ResetsAt 2026-12-21T17:20:00.000Z", _factory.Calls);
    }

    [Fact]
    public void A_429_without_a_session_is_an_escalation()
    {
        _factory.Add("J-001");
        Claude(Stages.Review, """{"type":"result","api_error_status":"429","total_cost_usd":0,"duration_ms":1}""", 1);

        Assert.Equal("drained", Sut.Run());

        Assert.Contains("set-stage J-001 ready -By runner -Reason escalated -Detail claude exited with exit 1; see run-1.jsonl", _factory.Calls);
    }

    [Fact]
    public void Runs_the_gate_itself_when_claude_stops_after_the_approver_approved()
    {
        _factory.Add("J-001");
        _factory.Answers["gate J-001"] = new FactoryResult(0, "", "");
        Claude(Stages.Gate, null, 1);

        Sut.Run();

        Assert.Contains("gate J-001", _factory.Calls);
    }

    [Fact]
    public void A_job_left_in_building_is_escalated_with_claudes_error_and_published()
    {
        _factory.Add("J-001");
        Claude(Stages.Review, """{"type":"result","is_error":true,"result":"Credit balance is too low","total_cost_usd":0,"duration_ms":10}""", 1);

        Sut.Run();

        Assert.Contains("set-stage J-001 ready -By runner -Reason escalated -Detail claude exited with exit 1: Credit balance is too low; see run-1.jsonl", _factory.Calls);
        Assert.Contains("publish J-001", _factory.Calls);

        _factory.Calls.Clear();
        _factory.Add("J-002");
        Claude(Stages.Build, null);
        Sut.Run();
        Assert.Contains("set-stage J-002 ready -By runner -Reason escalated -Detail claude finished but the job is still in Building; see run-1.jsonl", _factory.Calls);
        Assert.Contains("claude J-002 exit=0 result=no", _log);
    }

    [Fact]
    public void A_failed_publish_is_logged()
    {
        _factory.Add("J-001");
        _factory.Answers["publish J-001"] = new FactoryResult(1, "", "factory: publish refused: push failed");
        Claude(Stages.Ready);

        Sut.Run();

        Assert.Contains("publish J-001: factory: publish refused: push failed", _log);
    }

    [Fact]
    public void An_error_finishing_one_job_is_logged_with_its_stack_the_job_escalated_and_the_queue_moves_on()
    {
        _factory.Add("J-001");
        _factory.Add("J-002");
        _factory.Answers["set-cost J-001"] = new FactoryResult(1, "", "factory: set-cost refused");
        _claude.Run(default!, default!, default!, default!, default!, default!).ReturnsForAnyArgs(c =>
        {
            // J-001 stays building, so the runner's own error escalates it.
            if (c.ArgAt<string>(0) == "J-002") _factory.Stage("J-002", Stages.Ready);
            return new ClaudeRun(0, JsonNode.Parse("""{"total_cost_usd":"n/a","duration_ms":1}""")!.AsObject());
        });

        Assert.Equal("drained", Sut.Run());

        Assert.Contains(_log, l => l.StartsWith("error J-001: set-cost J-001 refused (exit 1)\n", StringComparison.Ordinal) && l.Contains("RunnerLoop", StringComparison.Ordinal));
        Assert.Contains("set-stage J-001 ready -By runner -Reason escalated -Detail runner error: set-cost J-001 refused (exit 1)", _factory.Calls);
        Assert.Contains("stage J-002 ready", _log);
    }

    [Fact]
    public void A_refused_take_or_a_broken_factory_ends_the_drain_as_fatal()
    {
        _factory.Add("J-001");
        _factory.Answers["set-stage J-001 build"] = new FactoryResult(1, "", "refused");
        Assert.Equal("fatal: set-stage J-001 build refused", Sut.Run());

        var broken = Substitute.For<IFactoryCommands>();
        broken.Run(Arg.Any<string[]>()).Returns(_ => throw new InvalidOperationException("the CLI is gone"));
        var lines = new List<string>();
        Assert.Equal("fatal: the CLI is gone", new RunnerLoop(_lock, broken, _claude, _provider, LogTo(lines), Paths, Files, _starter, DotEnv, Microsoft.Extensions.Options.Options.Create(new RunnerOptions())).Run());
        Assert.Equal("exit fatal: the CLI is gone", lines[^1]);
    }

    [Fact]
    public void Unreadable_status_counts_as_no_stage()
    {
        _factory.Add("J-001");
        _factory.Answers["status"] = new FactoryResult(0, "not json", "");
        Claude(Stages.Ready);

        Sut.Run();

        Assert.Contains("stage J-001 ", _log);
    }
    private RunnerLoop One() =>
        new(_lock, _factory, _claude, _provider, LogTo(_log), Paths, Files, _starter, DotEnv, Microsoft.Extensions.Options.Options.Create(new RunnerOptions { One = true }));

    [Fact]
    public void One_takes_a_single_job_starts_the_runner_again_while_the_queue_is_not_empty_and_exits()
    {
        _factory.Add("J-001");
        _factory.Add("J-002");
        Claude(Stages.Ready);
        _starter.Start().Returns("started runner execution r-2");

        Assert.Equal("one", One().Run());

        Assert.Contains("publish J-001", _factory.Calls);
        Assert.DoesNotContain("checkout J-002", _factory.Calls);
        Assert.DoesNotContain("sweep", _factory.Calls);
        _starter.Received(1).Start();
        Assert.Equal(["stage J-001 ready", "started runner execution r-2", "exit one"], _log.TakeLast(3));
    }

    [Fact]
    public void One_with_nothing_left_starts_nothing_and_an_empty_queue_still_drains_and_sweeps()
    {
        _factory.Add("J-001");
        Claude(Stages.Ready);

        Assert.Equal("one", One().Run());
        _starter.DidNotReceive().Start();

        Assert.Equal("drained", One().Run());
        Assert.Equal("sweep", _factory.Calls[^1]);
    }

    [Fact]
    public void The_cost_line_carries_the_result_lines_token_usage()
    {
        _factory.Add("J-001");
        Claude(Stages.Ready, """{"type":"result","total_cost_usd":1.25,"duration_ms":90000,"usage":{"input_tokens":1200,"output_tokens":340}}""");

        Sut.Run();

        Assert.Contains("cost J-001 usd=1.25 ms=90000 in=1200 out=340", _log);
    }

    // --- the factory's evaluation (spec 36) --------------------------------------------------------

    private const string EvalResult = """{"type":"result","total_cost_usd":0.6,"duration_ms":2000}""";

    /// <summary>The evaluator's pass: writes <paramref name="md"/> as eval.md, if any.</summary>
    private void Evaluator(string? md, string? result = EvalResult, int code = 0, DateTimeOffset? resetsAt = null) =>
        _claude.Configure().Evaluate(default!, default!, default!, default!, default!, default!).ReturnsForAnyArgs(c =>
        {
            if (md is not null) Files.Put(JobFile(c.ArgAt<string>(0), "eval.md"), md);
            return new ClaudeRun(code, result is null ? null : JsonNode.Parse(result)!.AsObject(), resetsAt);
        });

    private void Owed(string id)
    {
        _factory.Evals.Add(id);
        _factory.Jobs[id] = new JsonObject { ["id"] = id, ["stage"] = "done", ["idea"] = "I-009" };
    }

    [Fact]
    public void An_evaluation_runs_after_the_approved_jobs_and_is_recorded_as_the_factorys_with_its_cost()
    {
        Owed("J-001");
        _factory.Add("J-002");
        Claude(Stages.Ready);
        Evaluator("Rating: good\n\n## Issues\nNone.\n");
        Files.Put(JobFile("J-001", "eval-1.jsonl"), "{}");

        Assert.Equal("drained", Sut.Run());

        Assert.True(Index("publish J-002") < Index("eval-mark J-001 running"));
        Assert.Contains($"eval J-001 -File {JobFile("J-001", "eval.md")} -By factory -Cost 0.6", _factory.Calls);
        Assert.DoesNotContain(_factory.Calls, c => c.StartsWith("set-cost J-001", StringComparison.Ordinal));
        var jobDir = Paths.JobDir("J-001");
        _claude.Received(1).Evaluate("J-001", Arg.Any<string>(), jobDir, Path.Combine(Home, "ideas", "I-009"), JobFile("J-001", "eval-2.jsonl"),
            Arg.Any<IReadOnlyDictionary<string, string?>>());
        Assert.Contains("eval J-001 recorded usd=0.6", _log);
    }

    [Fact]
    public void The_issues_it_met_are_recorded_and_what_was_left_out_is_logged()
    {
        Owed("J-001");
        Evaluator("Rating: mixed\n\n## Issues\n- ISS-4: again\n");
        _factory.Answers["issue record"] = new FactoryResult(0, "ISS-4 met again\nskipped: x\n", "");

        Sut.Run();

        Assert.Contains($"issue record J-001 -File {JobFile("J-001", "eval.md")}", _factory.Calls);
        Assert.Contains("issues J-001: ISS-4 met again; skipped: x", _log);
    }

    // --- the fix of an issue (spec 46) ---------------------------------------------------------------

    private string IssueFile(string rel) => Path.Combine(Home, "issues", "ISS-1", rel);

    /// <summary>The issue-fixer's pass: writes <paramref name="md"/> as proposal.md, if any.</summary>
    private void Fixer(string? md, string? result = EvalResult, int code = 0) =>
        _claude.Configure().Propose(default!, default!, default!, default!, default!, default!).ReturnsForAnyArgs(_ =>
        {
            if (md is not null) Files.Put(IssueFile("proposal.md"), md);
            return new ClaudeRun(code, result is null ? null : JsonNode.Parse(result)!.AsObject(), null);
        });

    [Fact]
    public void A_proposal_is_written_after_the_evaluations_in_a_clone_and_recorded_with_its_cost()
    {
        Owed("J-001");
        Evaluator("Rating: good");
        _factory.Proposals.Add("ISS-1");
        _factory.Answers["issue start"] = new FactoryResult(0, "/work/issues/ISS-1", "");
        Files.Put(IssueFile("propose-1.jsonl"), "{}");
        Fixer("# Fix: x");

        Assert.Equal("drained", Sut.Run());

        Assert.True(Index("eval J-001 -File") < Index("issue start ISS-1"));
        _claude.Received(1).Propose("ISS-1", Arg.Is<string>(p => p.Contains("facts.json") && p.Contains("/templates/spec.md")), "/work/issues/ISS-1", Path.Combine(Home, "issues", "ISS-1"),
            IssueFile("propose-2.jsonl"), Arg.Any<IReadOnlyDictionary<string, string?>>());
        Assert.Contains($"issue proposed ISS-1 -File {IssueFile("proposal.md")} -Cost 0.6", _factory.Calls);
    }

    [Theory]
    [InlineData(null, "", "claude finished without writing proposal.md; see propose-1.jsonl", "0.6")]
    [InlineData("# Fix: x", "factory: issue refused: no spec.md", "factory: issue refused: no spec.md", "0.6")]
    [InlineData("start", "factory: clone failed", "factory: clone failed", "0")]
    public void One_that_was_not_written_or_was_refused_is_marked_failed_with_why(string? md, string refusal, string why, string usd)
    {
        _factory.Proposals.Add("ISS-1");
        if (md == "start") _factory.Answers["issue start"] = new FactoryResult(2, "", refusal);
        else if (refusal.Length > 0) _factory.Answers["issue proposed"] = new FactoryResult(2, "", refusal);
        Fixer(md);

        Assert.Equal("drained", Sut.Run());

        Assert.Contains($"issue failed ISS-1 -Detail {why} -Cost {usd}", _factory.Calls);
    }

    [Fact]
    public void A_usage_limit_leaves_the_proposal_owed_and_ends_the_drain()
    {
        _factory.Proposals.Add("ISS-1");
        Fixer(null, """{"api_error":"usage_limit_reached","result":"limit","total_cost_usd":0.1}""", 1);

        Assert.Equal("usage-limit", Sut.Run());

        Assert.Contains("issue limited ISS-1 -Detail limit -Cost 0.1", _factory.Calls);
        Assert.DoesNotContain(_factory.Calls, c => c.StartsWith("issue failed", StringComparison.Ordinal));
    }

    [Fact]
    public void One_that_cannot_even_be_marked_failed_is_not_asked_for_again_in_this_drain()
    {
        _factory.Proposals.Add("ISS-1");
        _factory.Answers["issue failed"] = new FactoryResult(1, "", "locked");
        _claude.Configure().Propose(default!, default!, default!, default!, default!, default!).ReturnsForAnyArgs(ClaudeRun (_) => throw new InvalidOperationException("no claude"));

        Assert.Equal("drained", Sut.Run());

        Assert.Single(_factory.Calls, c => c == "issue start ISS-1");
        Assert.Contains("issue failed ISS-1 -Detail runner error: no claude -Cost 0", _factory.Calls);
    }

    /// <summary>Spec 44: what an evaluation recommends for the checklist, recorded apart from the evaluation itself.</summary>
    [Fact]
    public void Its_checklist_changes_are_recorded_and_what_was_left_out_is_logged()
    {
        Owed("J-001");
        Evaluator("Rating: good\n\n## Checklist\n- add `money` (every app): A double. Why: J-001.\n");
        _factory.Answers["checklist record"] = new FactoryResult(0, "added money\nskipped: no reason given: x\n", "");

        Sut.Run();

        Assert.Contains($"checklist record J-001 -File {JobFile("J-001", "eval.md")}", _factory.Calls);
        Assert.Contains("checklist J-001: added money; skipped: no reason given: x", _log);

        Owed("J-002");
        _factory.Answers["checklist record"] = new FactoryResult(2, "", "factory: boom");
        Evaluator("Rating: good\n");
        Sut.Run();
        Assert.Contains("checklist J-002: factory: boom", _log);
        Assert.DoesNotContain(_factory.Calls, c => c.StartsWith("eval-mark J-002 failed", StringComparison.Ordinal));
    }

    [Fact]
    public void An_evaluation_that_wrote_nothing_or_was_refused_is_marked_failed_with_why()
    {
        Owed("J-001");
        Files.Put(JobFile("J-001", "eval.md"), "from an earlier attempt");
        Evaluator(null, """{"type":"result","is_error":true,"result":"Reached maximum budget","total_cost_usd":5}""", 1);
        _claude.WhenForAnyArgs(c => c.Evaluate(default!, default!, default!, default!, default!, default!)).Do(_ => _factory.Evals.Clear());

        Assert.Equal("drained", Sut.Run());
        Assert.Contains("eval-mark J-001 failed -Detail claude exited with exit 1: Reached maximum budget; see eval-1.jsonl -Cost 5", _factory.Calls);

        Owed("J-002");
        _factory.Answers["eval J-002"] = new FactoryResult(2, "", "factory: no 'Rating: good|mixed|poor' first line");
        Evaluator("# Eval");
        Sut.Run();
        Assert.Contains("eval-mark J-002 failed -Detail factory: no 'Rating: good|mixed|poor' first line -Cost 0.6", _factory.Calls);
    }

    [Fact]
    public void A_usage_limit_leaves_the_evaluation_owed_and_ends_the_drain()
    {
        Owed("J-001");
        Evaluator(null, """{"api_error":"usage_limit_reached","result":"limit","total_cost_usd":0.1}""", 1, DateTimeOffset.FromUnixTimeSeconds(1797873600));

        Assert.Equal("usage-limit", Sut.Run());

        Assert.Contains("eval-mark J-001 limited -Detail limit -Cost 0.1 -ResetsAt 2026-12-21T17:20:00.000Z", _factory.Calls);
        Assert.DoesNotContain(_factory.Calls, c => c.StartsWith("eval-mark J-001 failed", StringComparison.Ordinal));
    }

    [Fact]
    public void An_evaluation_refused_its_start_is_left_and_the_drain_ends()
    {
        Owed("J-001");
        _factory.Answers["eval-mark J-001 running"] = new FactoryResult(1, "", "no");

        Assert.Equal("drained", Sut.Run());

        _claude.DidNotReceiveWithAnyArgs().Evaluate(default!, default!, default!, default!, default!, default!);
    }

    [Fact]
    public void An_evaluators_error_is_logged_and_marked_failed()
    {
        Owed("J-001");
        _claude.Configure().Evaluate(default!, default!, default!, default!, default!, default!).ReturnsForAnyArgs(ClaudeRun (_) =>
        {
            _factory.Evals.Clear();
            throw new InvalidOperationException("no claude");
        });

        Assert.Equal("drained", Sut.Run());

        Assert.Contains("eval-mark J-001 failed -Detail runner error: no claude", _factory.Calls);
        Assert.Contains(_log, l => l.StartsWith("error eval J-001: no claude", StringComparison.Ordinal));
    }

    [Fact]
    public void Two_slots_run_one_evaluation_at_a_time_and_a_job_approved_meanwhile_starts_beside_it()
    {
        Owed("J-001");
        Owed("J-002");
        using var building = new ManualResetEventSlim();
        int now = 0, most = 0;
        var beside = false;
        Passes(id => { building.Set(); return Ends(id, Stages.Ready); });
        _claude.Configure().Evaluate(default!, default!, default!, default!, default!, default!).ReturnsForAnyArgs(c =>
        {
            most = Math.Max(most, Interlocked.Increment(ref now));
            if (c.ArgAt<string>(0) == "J-001")
            {
                lock (_factory.Calls) _factory.Add("J-003");
                beside = building.Wait(TimeSpan.FromSeconds(2));
            }
            Files.Put(JobFile(c.ArgAt<string>(0), "eval.md"), "Rating: good");
            Interlocked.Decrement(ref now);
            return new ClaudeRun(0, JsonNode.Parse(EvalResult)!.AsObject());
        });

        Assert.Equal("drained", Two().Run());

        Assert.True(beside);
        Assert.Equal(1, most);
        Assert.Empty(_factory.Evals);
    }

    [Fact]
    public void One_takes_a_single_evaluation_and_starts_the_runner_again_for_the_next()
    {
        Owed("J-001");
        Owed("J-002");
        Evaluator("Rating: good");
        _starter.Start().Returns("started runner execution r-2");

        Assert.Equal("one", One().Run());

        Assert.Equal(["J-002"], _factory.Evals);
        _starter.Received(1).Start();
    }

    /// <summary>A runner with two slots that asks for the next job every few milliseconds.</summary>
    private RunnerLoop Two(bool one = false)
    {
        DotEnv.Get("FACTORY_MAX_JOBS").Returns("2");
        return new(_lock, _factory, _claude, _provider, LogTo(_log), Paths, Files, _starter, DotEnv,
            Microsoft.Extensions.Options.Options.Create(new RunnerOptions { One = one, Poll = TimeSpan.FromMilliseconds(5) }));
    }

    /// <summary>claude, one pass per job, each by its own script.</summary>
    private void Passes(Func<string, ClaudeRun> pass) =>
        _claude.Configure().Run(default!, default!, default!, default!, default!, default!).ReturnsForAnyArgs(c => pass(c.ArgAt<string>(0)));

    private ClaudeRun Ends(string id, string stage, string result = """{"total_cost_usd":0,"duration_ms":1}""")
    {
        lock (_factory.Calls) _factory.Stage(id, stage);
        return new ClaudeRun(0, JsonNode.Parse(result)!.AsObject());
    }

    [Fact]
    public void Two_slots_run_two_jobs_side_by_side_and_the_third_waits_for_a_slot()
    {
        foreach (var id in new[] { "J-001", "J-002", "J-003" }) _factory.Add(id);
        using var both = new CountdownEvent(2);
        var met = 0;
        int now = 0, most = 0;
        Passes(id =>
        {
            lock (both) most = Math.Max(most, ++now);
            if (id != "J-003") { both.Signal(); if (both.Wait(TimeSpan.FromSeconds(2))) Interlocked.Increment(ref met); }
            lock (both) now--;
            return Ends(id, Stages.Ready);
        });

        Assert.Equal("drained", Two().Run());

        Assert.Equal((2, 2), (met, most));
        foreach (var id in new[] { "J-001", "J-002", "J-003" }) Assert.Contains($"publish {id}", _factory.Calls);
    }

    [Fact]
    public void A_job_approved_while_another_runs_starts_beside_it()
    {
        _factory.Add("J-001");
        using var second = new ManualResetEventSlim();
        var beside = false;
        Passes(id =>
        {
            if (id == "J-002") second.Set();
            else { lock (_factory.Calls) _factory.Add("J-002"); beside = second.Wait(TimeSpan.FromSeconds(2)); }
            return Ends(id, Stages.Ready);
        });

        Assert.Equal("drained", Two().Run());

        Assert.True(beside);
    }

    [Fact]
    public void A_usage_limit_starts_nothing_new_and_lets_the_running_job_finish()
    {
        foreach (var id in new[] { "J-001", "J-002", "J-003" }) _factory.Add(id);
        using var started = new ManualResetEventSlim();
        Passes(id =>
        {
            if (id == "J-001")
            {
                started.Wait(TimeSpan.FromSeconds(2));
                return Ends(id, Stages.Build, """{"api_error_status":429,"result":"limit","session_id":"s-1"}""");
            }
            started.Set();
            // J-002 ends only after the limit has flagged J-001.
            SpinWait.SpinUntil(() => { lock (_factory.Calls) return _factory.Calls.Any(c => c.Contains("-Reason usage-limit", StringComparison.Ordinal)); }, TimeSpan.FromSeconds(2));
            return Ends(id, Stages.Ready);
        });

        Assert.Equal("usage-limit", Two().Run());

        Assert.Contains("publish J-002", _factory.Calls);
        Assert.DoesNotContain("set-stage J-003 build -By runner", _factory.Calls);
        Assert.Equal("exit usage-limit", _log[^1]);
    }

    [Fact]
    public void A_take_refused_while_another_job_runs_is_asked_again()
    {
        _factory.Add("J-001");
        Passes(id =>
        {
            if (id == "J-001")
            {
                lock (_factory.Calls) { _factory.Answers["set-stage J-002 build"] = new FactoryResult(1, "", "refused"); _factory.Add("J-002"); }
                SpinWait.SpinUntil(() => { lock (_factory.Calls) return _factory.Calls.Contains("set-stage J-002 build -By runner"); }, TimeSpan.FromSeconds(2));
                lock (_factory.Calls) _factory.Answers.Clear();
            }
            return Ends(id, Stages.Ready);
        });

        Assert.Equal("drained", Two().Run());

        Assert.Contains("take J-002 refused", _log);
        Assert.Contains("publish J-002", _factory.Calls);
    }

    [Fact]
    public void One_has_a_single_slot_whatever_the_setting()
    {
        _factory.Add("J-001");
        _factory.Add("J-002");
        Claude(Stages.Ready);

        Assert.Equal("one", Two(one: true).Run());

        Assert.DoesNotContain("checkout J-002", _factory.Calls);
    }
}
