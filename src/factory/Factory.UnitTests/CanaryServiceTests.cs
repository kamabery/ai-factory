using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Factory.UnitTests;

/// <summary>canary.ps1's canary and canary-destroy, ported to <see cref="CanaryService"/>.</summary>
public class CanaryServiceTests : CommandTestBase
{
    private readonly IDeployService _deploy = Substitute.For<IDeployService>();
    private readonly IPreviewState _state = Substitute.For<IPreviewState>();
    private readonly ICanary _canary = Substitute.For<ICanary>();
    private readonly ICanaryLock _lock = Substitute.For<ICanaryLock>();
    private readonly IGitHub _github = Substitute.For<IGitHub>();
    private readonly FakeGit _git = new FakeGit().On("rev-parse HEAD", 0, "scaffold-sha");
    private readonly IToolRunner _tools = Substitute.For<IToolRunner>();
    private readonly IFactoryLauncher _launcher = Substitute.For<IFactoryLauncher>();
    private readonly FakePause _pause;
    private readonly DeployOptions _o = new();
    private readonly IPlatform _platform = Substitute.For<IPlatform>();
    private readonly ITelemetryProof _telemetry = Substitute.For<ITelemetryProof>();
    private readonly IDisposable _held = Substitute.For<IDisposable>();
    private readonly FakeSession _session = FakeSession.With();
    private static readonly string Tfvars = Path.Combine(Work, "canary", "IaC", "envs", "ephemeral.tfvars");
    private string CanaryJson => Path.Combine(Home, "canary.json");

    public CanaryServiceTests()
    {
        _pause = new FakePause(Clock);
        _platform.Configured.Returns(true);
        _platform.Status().Returns("awake");
        Paths.WorkRoot.Returns(Work);
        DotEnv.Get("FACTORY_DEPLOYS").Returns("on");
        _canary.Fingerprint().Returns("sha256:fp");
        _canary.Repo().Returns("me/factory-canary");
        _canary.Options().Returns(_ => new JsonObject
        {
            ["name"] = "canary", ["resource"] = "Item", ["db"] = "postgres", ["ui"] = "react", ["events"] = false, ["auth"] = true,
            ["entra"] = new JsonObject { ["entra_external_tenant_id"] = "t", ["entra_external_subdomain"] = "s", ["entra_external_user_flow_id"] = "f" },
        });
        _lock.TryTake(out Arg.Any<bool>()).Returns(_held);
        _tools.Run(default!, default!, default!).ReturnsForAnyArgs(c => { Files.Put(Tfvars, "project_name = \"canary\"\nentra_external_subdomain = \"old\"\n"); return new ToolResult(0, ""); });
        _github.Lookup(Arg.Any<string>()).Returns(RepoState.Existing);
        _github.GitAuth().Returns(["-c", "auth"]);
        _github.CloneUrl(Arg.Any<string>()).Returns("https://git/me/factory-canary.git");
        _state.Outputs(default!, default!, default!).ReturnsForAnyArgs(new Dictionary<string, string?> { ["react_url"] = "https://web", ["api_url"] = "https://api" });
        _deploy.DeployRun("me/factory-canary", "j000", "main", Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<string?>(), Arg.Any<Action<JsonObject>?>()).Returns(new JsonObject { ["id"] = 1, ["conclusion"] = "success" });
        _deploy.Smoke(Arg.Any<JsonObject?>(), Arg.Any<List<string>>()).Returns(c => { c.Arg<List<string>>().Add("https://web/api/health answered 200"); return null; });
        _deploy.SigninSmoke(default!, default, default!, default!).ReturnsForAnyArgs((string?)null);
        _telemetry.Prove(default!, default, default!, default!).ReturnsForAnyArgs(c => { c.ArgAt<List<string>?>(3)?.Add("pass in 30s"); return TelemetryOutcome.Pass; });
    }

    private CanaryService Sut => new(_deploy, _state, _canary, _lock, _github, _git, _tools, Files, Paths, DotEnv, _launcher, _pause, _platform, _telemetry, Clock, Options.Create(_o));

    private JsonObject Canary => JsonNode.Parse(Files.Text(CanaryJson)!)!.AsObject();

    // --- canary -----------------------------------------------------------------------------------

    [Fact]
    public void A_canary_scaffolds_deploys_j000_from_main_records_a_pass_and_starts_its_teardown()
    {
        Assert.Equal("canary: pass (https://api)", Sut.Run(_session, force: false, full: false));

        var c = Canary;
        Assert.Equal(("sha256:fp", "pass", null, "me/factory-canary", "scaffold-sha", "canary-1.log", 1, false),
            ((string?)c["fingerprint"], (string?)c["status"], (string?)c["error"], (string?)c["repo"], (string?)c["sha"], (string?)c["log"], (int)c["n"]!, (bool)c["full"]!));
        Assert.Equal("""{"status":"destroying","error":null,"startedAt":"2026-11-10T12:00:00.000Z","failures":0}""", c["teardown"]!.ToJsonString());
        Assert.Equal("https://web/api/health", (string?)c["urls"]!["health"]);
        Assert.Equal("## Smoke\nhttps://web/api/health answered 200\n\n## Telemetry\npass in 30s" + Environment.NewLine, Files.Text(Path.Combine(Home, "canary-1.log")));
        Assert.Equal(("canary", "pass"), ((string?)_session.Events.Single()["kind"], (string?)_session.Events.Single()["detail"]));
        Assert.False(_session.Events.Single().ContainsKey("job"));
        Received.InOrder(() => { _held.Dispose(); _launcher.StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "canary-destroy" }))); });
        _deploy.Received(1).PrepareGitHub("me/factory-canary");
        Assert.Equal(1, _session.Unlocks);
    }

    private static readonly Dictionary<string, string> Inputs = new() { ["deploy"] = "d", ["templates"] = "t", ["varset"] = "v", ["settings"] = "s" };

    private void Record(string status, int n, int passes)
    {
        var list = new JsonArray();
        for (var i = 0; i < passes; i++)
            list.Add(new JsonObject { ["n"] = n - i, ["version"] = "0.4.1", ["inputs"] = new JsonObject { ["deploy"] = "old", ["templates"] = "t", ["varset"] = "v", ["settings"] = "s" }, ["startedAt"] = "a", ["finishedAt"] = "b" });
        Files.Put(CanaryJson, new JsonObject { ["fingerprint"] = "sha256:old", ["status"] = status, ["n"] = n, ["passes"] = list }.ToJsonString());
    }

    [Fact]
    public void A_run_records_its_version_and_inputs_and_a_pass_is_prepended_to_the_last_five_passes()
    {
        _canary.Inputs().Returns(Inputs);
        _canary.Version.Returns("0.4.2");
        Record("pass", 6, 5);

        Sut.Run(_session, force: false, full: false);

        var c = Canary;
        Assert.Equal(("0.4.2", """{"deploy":"d","templates":"t","varset":"v","settings":"s"}"""), ((string?)c["version"], c["inputs"]!.ToJsonString()));
        var passes = c["passes"]!.AsArray();
        Assert.Equal([7, 6, 5, 4, 3], passes.Select(p => (int)p!["n"]!));
        Assert.Equal("""{"n":7,"version":"0.4.2","inputs":{"deploy":"d","templates":"t","varset":"v","settings":"s"},"startedAt":"2026-11-10T12:00:00.000Z","finishedAt":"2026-11-10T12:00:00.000Z"}""", passes[0]!.ToJsonString());
    }

    [Fact]
    public void Each_phase_is_saved_and_shared_as_it_starts_and_the_deploy_counts_the_runs_jobs()
    {
        var jobs = 0;
        _github.Send(HttpMethod.Get, "/repos/me/factory-canary/actions/runs/1/jobs", null).Returns(_ => new GitHubResponse(200, new JsonObject
        {
            ["jobs"] = new JsonArray([.. Enumerable.Range(0, 3).Select(i => (JsonNode)new JsonObject { ["status"] = i < jobs ? "completed" : "in_progress" })]),
        }, null));
        _deploy.DeployRun("me/factory-canary", "j000", "main", Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<string?>(), Arg.Any<Action<JsonObject>?>())
            .Returns(c =>
            {
                var progress = c.ArgAt<Action<JsonObject>?>(6)!;
                var run = new JsonObject { ["id"] = 1, ["status"] = "in_progress", ["html_url"] = "https://gh/run/1" };
                progress(run);
                progress(run);
                jobs = 2;
                progress(run);
                jobs = 3;
                var done = new JsonObject { ["id"] = 1, ["status"] = "completed", ["conclusion"] = "success", ["html_url"] = "https://gh/run/1" };
                progress(done);
                return done;
            });
        var seen = new List<string>();
        _session.OnShare = path =>
        {
            Assert.Equal("canary.json", path);
            var c = Canary;
            seen.Add($"{(string?)c["phase"] ?? "-"} {c["deploy"]?.ToJsonString() ?? "-"} {(string?)c["run"] ?? "-"}");
        };

        Sut.Run(_session, false, false);

        Assert.Equal([
            "scaffold - -",
            "deploy - -",
            """deploy {"done":0,"total":3} https://gh/run/1""",
            """deploy {"done":2,"total":3} https://gh/run/1""",
            """deploy {"done":3,"total":3} https://gh/run/1""",
            """smoke {"done":3,"total":3} https://gh/run/1""",
            """signin {"done":3,"total":3} https://gh/run/1""",
            """telemetry {"done":3,"total":3} https://gh/run/1""",
            """- {"done":3,"total":3} https://gh/run/1""",
        ], seen);
    }

    [Fact]
    public void A_scaffold_without_sign_in_has_no_signin_phase()
    {
        _canary.Options().Returns(_ => new JsonObject { ["name"] = "canary", ["resource"] = "Item", ["db"] = "sqlite", ["ui"] = "react", ["events"] = false, ["auth"] = false });
        var phases = new List<string?>();
        _session.OnShare = _ => phases.Add((string?)Canary["phase"]);

        Sut.Run(_session, false, false);

        Assert.Equal(["scaffold", "deploy", "smoke", "telemetry", null], phases);
    }

    // --- wake (spec 24) ----------------------------------------------------------------------------

    private List<string?> Phases()
    {
        _canary.Options().Returns(_ => new JsonObject { ["name"] = "canary", ["resource"] = "Item", ["db"] = "sqlite", ["ui"] = "react", ["events"] = false, ["auth"] = false });
        var phases = new List<string?>();
        _session.OnShare = _ => phases.Add((string?)Canary["phase"]);
        return phases;
    }

    [Fact]
    public void A_sleeping_platform_is_woken_first_as_the_wake_phase()
    {
        _platform.Status().Returns("asleep");
        var runsBeforeStart = -1;
        _platform.Start().Returns(_ => { runsBeforeStart = _tools.ReceivedCalls().Count(); return "platform: awake"; });
        var phases = Phases();

        Sut.Run(_session, false, false);

        Assert.Equal(["wake", "scaffold", "deploy", "smoke", "telemetry", null], phases);
        Assert.Equal(0, runsBeforeStart);
    }

    [Fact]
    public void An_awake_platform_has_no_wake_phase_and_is_not_started()
    {
        var phases = Phases();
        Sut.Run(_session, false, false);
        Assert.Equal(["scaffold", "deploy", "smoke", "telemetry", null], phases);
        _platform.DidNotReceive().Start();
    }

    [Fact]
    public void A_wake_that_fails_fails_the_canary_before_anything_is_scaffolded()
    {
        _platform.Status().Returns("asleep");
        _platform.Start().Returns<string>(_ => throw new FactoryException("platform refused: az start failed: ERROR: quota"));

        var e = Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false));

        Assert.Equal("canary failed: platform refused: az start failed: ERROR: quota; see canary-1.log", e.Message);
        Assert.Equal(("failed", null), ((string?)Canary["status"], (string?)Canary["phase"]));
        Assert.StartsWith("## Platform", Files.Text(Path.Combine(Home, "canary-1.log")));
        _tools.DidNotReceiveWithAnyArgs().Run(default!, default!, default!);
    }

    [Fact]
    public void A_run_leaves_the_approved_jobs_where_they_are()
    {
        var session = FakeSession.With(Jobs.New("J-001", "approved"));

        Sut.Run(session, false, false);

        Assert.Equal("approved", (string?)session.Job("J-001")["stage"]);
        Assert.True(Canary.ContainsKey("job"));
        Assert.Null(Canary["job"]);
    }

    private const string Why = "a new app's first deploy, and no canary has passed yet";

    [Fact]
    public void A_canary_for_a_job_runs_once_and_names_the_job_and_why()
    {
        _canary.Inputs().Returns(Inputs);

        Assert.Equal(new CanaryVerdict(true, null, "canary-1.log"), Sut.ForJob(_session, "J-001", Why));

        Assert.Equal(("pass", "J-001", Why), ((string?)Canary["status"], (string?)Canary["job"], (string?)Canary["why"]));
        _launcher.Received(1).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "canary-destroy" })));
    }

    [Fact]
    public void A_canary_for_a_job_answers_its_failure_or_its_refusal_instead_of_throwing()
    {
        _deploy.Smoke(Arg.Any<JsonObject?>(), Arg.Any<List<string>>()).Returns("smoke: no answer");
        Assert.Equal(new CanaryVerdict(false, "smoke: no answer", "canary-1.log"), Sut.ForJob(_session, "J-001", Why));

        Files.Remove(CanaryJson);
        _canary.Options().Throws(new FactoryException("canary refused: no ids"));
        Assert.Equal(new CanaryVerdict(false, "canary refused: no ids"), Sut.ForJob(_session, "J-001", Why));
    }

    [Theory]
    [InlineData("pass", true)]
    [InlineData("failed", false)]
    public void A_job_that_needs_a_canary_while_one_runs_takes_that_runs_result(string status, bool ok)
    {
        _canary.Inputs().Returns(Inputs);
        var inputs = """{"deploy":"d","templates":"t","varset":"v","settings":"s"}""";
        Files.Put(CanaryJson, $$"""{"status":"running","n":7,"log":"canary-7.log","inputs":{{inputs}} }""");
        _lock.TryTake(out Arg.Any<bool>()).Returns((IDisposable?)null);
        _pause.Meanwhile = () => Files.Put(CanaryJson, $$"""{"status":"{{status}}","error":{{(ok ? "null" : "\"boom\"")}},"n":7,"log":"canary-7.log","inputs":{{inputs}},"teardown":{"status":"destroying","startedAt":"2026-11-10T12:00:00.000Z"} }""");

        Assert.Equal(new CanaryVerdict(ok, ok ? null : "boom", "canary-7.log"), Sut.ForJob(_session, "J-002", Why));
        _deploy.DidNotReceiveWithAnyArgs().DeployRun(default!, default!, default!, default, default, default, default);
    }

    [Fact]
    public void A_running_canary_whose_process_died_is_run_again()
    {
        Files.Put(CanaryJson, """{"status":"running","n":7,"log":"canary-7.log"}""");

        Assert.Equal(new CanaryVerdict(true, null, "canary-8.log"), Sut.ForJob(_session, "J-001", Why));
    }

    [Fact]
    public void A_failure_from_before_the_wait_is_not_the_answer()
    {
        // Retry deploy while the failed canary's teardown still holds the lock: a new run, not the old failure.
        Files.Put(CanaryJson, """{"status":"failed","error":"old","n":7,"log":"canary-7.log","inputs":{}}""");
        var tries = 0;
        _lock.TryTake(out Arg.Any<bool>()).Returns(_ => ++tries == 1 ? null : _held);

        Assert.Equal(new CanaryVerdict(true, null, "canary-8.log"), Sut.ForJob(_session, "J-001", Why));
    }

    [Fact]
    public void A_failed_run_carries_the_passes_over_unchanged()
    {
        _canary.Inputs().Returns(Inputs);
        Record("pass", 2, 2);
        _deploy.DeployRun("me/factory-canary", "j000", "main", Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<string?>(), Arg.Any<Action<JsonObject>?>()).Returns(new JsonObject { ["id"] = 1, ["conclusion"] = "failure" });

        Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false));

        Assert.Equal([2, 1], Canary["passes"]!.AsArray().Select(p => (int)p!["n"]!));
    }

    [Fact]
    public void Due_reports_whether_a_canary_is_due_why_and_how_long_one_takes()
    {
        _canary.Inputs().Returns(new Dictionary<string, string> { ["infra"] = "i" });
        Record("pass", 3, 1);

        Assert.Equal("""{"due":true,"reasons":["the templates' infrastructure changed since pass #3"],"typicalMinutes":15}""", Sut.Due().ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

        DotEnv.Get("FACTORY_DEPLOYS").Returns((string?)null);
        Assert.Equal("""{"due":false,"reasons":[],"typicalMinutes":15}""", Sut.Due().ToJsonString());
    }

    [Fact]
    public void The_scaffold_is_the_bootstrap_commands_with_the_External_ID_ids_in_its_tfvars_and_force_pushed_to_main()
    {
        string? committed = null;
        _git.On("commit", () => { committed = Files.Text(Tfvars); return new Core.Abstractions.GitResult(0, ""); });

        Sut.Run(_session, false, false);

        _tools.Received(1).Run(Path.Combine(Work, "canary"), "dotnet", Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual("new aspire-base -n canary -o . --dbProvider postgres --resource Item".Split(' '))));
        _tools.Received(1).Run(Arg.Any<string>(), "aspire-addon", Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "add", "auth" })));
        _tools.DidNotReceive().Run(Arg.Any<string>(), "dotnet", Arg.Is<IReadOnlyList<string>>(a => a.Contains("scaffold")));
        _tools.DidNotReceive().Run(Arg.Any<string>(), "factory", Arg.Any<IReadOnlyList<string>>());
        Assert.Equal(string.Concat(new[] { "project_name = \"canary\"", "entra_external_tenant_id    = \"t\"", "entra_external_subdomain    = \"s\"", "entra_external_user_flow_id = \"f\"" }
            .Select(l => l + Environment.NewLine)), committed);
        Assert.False(Files.DirectoryExists(Path.Combine(Work, "canary")));
        Assert.Equal(["init -q -b main", "add -A", "-c user.name=factory -c user.email=factory@localhost commit -q -m canary scaffold", "rev-parse HEAD",
            "-c auth push -q -f https://git/me/factory-canary.git HEAD:main"], _git.Calls.Select(c => c.Args));
        _github.DidNotReceiveWithAnyArgs().CreateRepo(default!);
    }

    [Fact]
    public void A_stub_scaffold_is_handed_the_commands_and_Full_builds_the_whole_stack()
    {
        _o.CanaryScaffoldCmd = """["dotnet", "th.dll", "scaffold"]""";
        _canary.Options().Returns(new JsonObject { ["name"] = "canary", ["resource"] = "Item", ["db"] = "sqlite", ["ui"] = "none" });
        _github.Lookup(Arg.Any<string>()).Returns(RepoState.Missing);
        string? committed = null;
        _git.On("commit", () => { committed = Files.Text(Tfvars); return new Core.Abstractions.GitResult(0, ""); });

        Sut.Run(_session, false, full: true);

        _tools.Received(1).Run(Arg.Any<string>(), "dotnet", Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "th.dll", "scaffold", "dotnet new aspire-base -n canary -o . --dbProvider sqlite --resource Item" })));
        Assert.EndsWith("use_platform = false" + Environment.NewLine, committed);
        Assert.True((bool)Canary["full"]!);
        _github.Received(1).CreateRepo("me/factory-canary");
    }

    [Fact]
    public void It_is_up_to_date_while_canary_json_records_a_pass_for_the_fingerprint_unless_forced_or_full()
    {
        Files.Put(CanaryJson, """{"fingerprint":"SHA256:FP","status":"pass","n":4}""");

        Assert.Equal("canary: up to date", Sut.Run(_session, false, false));
        _lock.DidNotReceiveWithAnyArgs().TryTake(out _);

        Sut.Run(_session, force: true, full: false);
        Assert.Equal(5, (int)Canary["n"]!);
    }

    [Fact]
    public void It_refuses_with_deploys_off_and_while_another_canary_holds_the_lock()
    {
        _lock.TryTake(out Arg.Any<bool>()).Returns(x => { x[0] = false; return null; });
        Assert.Equal("canary refused: another canary is running (canary.lock)", Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false)).Message);
        _lock.TryTake(out Arg.Any<bool>()).Returns(x => { x[0] = true; return null; });
        Assert.Equal("canary refused: another canary is running on another machine (locks/canary)", Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false)).Message);
        Assert.Null(Files.Text(CanaryJson));

        DotEnv.Get("FACTORY_DEPLOYS").Returns((string?)null);
        Assert.Equal("canary refused: deploys are off (FACTORY_DEPLOYS in .env)", Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false)).Message);
        _launcher.DidNotReceiveWithAnyArgs().StartDetached(default!);
    }

    [Fact]
    public void Refused_settings_release_the_lock_and_start_no_teardown()
    {
        _canary.Options().Throws(new FactoryException("canary refused: the canary scaffold has auth, and .env lacks FACTORY_ENTRA_TENANT_ID"));

        Assert.StartsWith("canary refused: the canary scaffold has auth", Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false)).Message);

        _held.Received(1).Dispose();
        _launcher.DidNotReceiveWithAnyArgs().StartDetached(default!);
    }

    [Fact]
    public void A_new_canary_waits_for_the_last_ones_teardown_which_still_holds_j000()
    {
        Files.Put(CanaryJson, """{"fingerprint":"old","status":"pass","n":1,"teardown":{"status":"destroying","startedAt":"2026-11-10T11:59:00.000Z","failures":0}}""");
        _o.PollSeconds = "0";
        var looks = 0;
        _pause.Meanwhile = () => { if (++looks == 3) Files.Put(CanaryJson, """{"fingerprint":"old","status":"pass","n":1,"teardown":{"status":"down"}}"""); };

        Sut.Run(_session, false, false);

        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)], _pause.Sleeps);
        Assert.Equal(4, _session.Unlocks);
        Assert.Equal(2, (int)Canary["n"]!);
    }

    [Fact]
    public void A_failed_run_records_its_first_error_logs_GitHub_and_still_starts_the_teardown()
    {
        _deploy.DeployRun("me/factory-canary", "j000", "main", Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<string?>(), Arg.Any<Action<JsonObject>?>()).Returns(new JsonObject { ["id"] = 1, ["conclusion"] = "failure" });
        _deploy.RunLog("me/factory-canary", Arg.Any<JsonObject>()).Returns("run x: failure\nError: exec: \"az\": executable file not found");

        Assert.Equal("canary failed: Error: exec: \"az\": executable file not found; see canary-1.log",
            Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false)).Message);

        Assert.Equal(("failed", "Error: exec: \"az\": executable file not found"), ((string?)Canary["status"], (string?)Canary["error"]));
        Assert.StartsWith("## GitHub\nrun x: failure", Files.Text(Path.Combine(Home, "canary-1.log")));
        Assert.Equal("failed: Error: exec: \"az\": executable file not found", (string?)_session.Events.Single()["detail"]);
        _launcher.Received(1).StartDetached(Arg.Any<IReadOnlyList<string>>());
    }

    [Fact]
    public void A_failed_smoke_or_sign_in_fails_the_canary_with_its_section_in_the_log()
    {
        _deploy.Smoke(Arg.Any<JsonObject?>(), Arg.Any<List<string>>()).Returns("smoke: https://web/api/health answered 503");
        Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false));
        Assert.Equal("smoke: https://web/api/health answered 503", (string?)Canary["error"]);
        _deploy.DidNotReceiveWithAnyArgs().SigninSmoke(default!, default, default!, default!);

        _deploy.Smoke(Arg.Any<JsonObject?>(), Arg.Any<List<string>>()).Returns((string?)null);
        _deploy.SigninSmoke(default!, default, default!, default!).ReturnsForAnyArgs(c => { c.ArgAt<List<string>>(3).Add("error: AADSTS500011"); return "sign-in smoke: AADSTS500011"; });
        Assert.Throws<FactoryException>(() => Sut.Run(_session, true, false));
        Assert.EndsWith("## Sign-in smoke\nError: sign-in smoke: AADSTS500011\nerror: AADSTS500011" + Environment.NewLine, Files.Text(Path.Combine(Home, "canary-2.log")));
        _deploy.Received().SigninSmoke(Arg.Any<IReadOnlyDictionary<string, string?>>(), Arg.Any<JsonObject?>(), Path.Combine(Home, "canary-signin"), Arg.Any<List<string>>());
    }

    [Fact]
    public void The_canary_proves_telemetry_on_j000_after_its_sign_in_with_its_own_shots_folder()
    {
        Sut.Run(_session, false, false);

        Received.InOrder(() =>
        {
            _deploy.SigninSmoke(Arg.Any<IReadOnlyDictionary<string, string?>>(), Arg.Any<JsonObject?>(), Arg.Any<string>(), Arg.Any<List<string>>());
            _telemetry.Prove(Arg.Is<IReadOnlyDictionary<string, string?>>(o => o["react_url"] == "https://web"),
                Arg.Is<JsonObject?>(u => (string?)u!["frontend"] == "https://web"), Path.Combine(Home, "canary-telemetry"), Arg.Any<List<string>>());
        });
    }

    [Fact]
    public void A_telemetry_miss_fails_the_canary_with_its_section_in_the_log()
    {
        _telemetry.Prove(default!, default, default!, default!).ReturnsForAnyArgs(c =>
        {
            c.ArgAt<List<string>>(3).Add("miss after 600s");
            return TelemetryOutcome.Miss("no request reached Application Insights app-1 in 600s");
        });

        var e = Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false));

        Assert.Equal("telemetry: no request reached Application Insights app-1 in 600s", (string?)Canary["error"]);
        Assert.Contains("canary failed: telemetry: no request", e.Message, StringComparison.Ordinal);
        Assert.EndsWith("## Telemetry\nError: telemetry: no request reached Application Insights app-1 in 600s\nmiss after 600s" + Environment.NewLine,
            Files.Text(Path.Combine(Home, "canary-1.log")));
    }

    [Fact]
    public void A_telemetry_skip_fails_the_canary_since_the_templates_always_output_what_it_needs()
    {
        _telemetry.Prove(default!, default, default!, default!).ReturnsForAnyArgs(TelemetryOutcome.Skipped("no trace_page_path"));

        Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false));

        Assert.Equal("telemetry: skipped: no trace_page_path", (string?)Canary["error"]);
    }

    [Fact]
    public void A_failed_sign_in_never_reaches_the_telemetry_proof()
    {
        _deploy.SigninSmoke(default!, default, default!, default!).ReturnsForAnyArgs("sign-in smoke: AADSTS500011");

        Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false));

        _telemetry.DidNotReceiveWithAnyArgs().Prove(default!, default, default!, default!);
    }

    [Fact]
    public void A_step_that_throws_is_a_Factory_section()
    {
        _deploy.DeployRun("me/factory-canary", "j000", "main", Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<string?>(), Arg.Any<Action<JsonObject>?>()).Throws(new FactoryException("cannot dispatch deploy.yml: GitHub 422: no"));

        Assert.Throws<FactoryException>(() => Sut.Run(_session, false, false));

        Assert.Equal("Error: cannot dispatch deploy.yml: GitHub 422: no", (string?)Canary["error"]);
        Assert.Equal("## Factory\nError: cannot dispatch deploy.yml: GitHub 422: no" + Environment.NewLine, Files.Text(Path.Combine(Home, "canary-1.log")));
    }

    [Fact]
    public void Scaffold_and_GitHub_failures_stop_the_canary_before_anything_deploys()
    {
        string Error(bool force = true) { Assert.Throws<FactoryException>(() => Sut.Run(_session, force, false)); return (string)Canary["error"]!; }

        _tools.Run(default!, default!, default!).ReturnsForAnyArgs(new ToolResult(1, "template not installed"));
        Assert.Equal("scaffold: dotnet new aspire-base -n canary -o . --dbProvider postgres --resource Item exited 1", Error());
        Assert.StartsWith("## Scaffold\ndotnet new aspire-base", Files.Text(Path.Combine(Home, "canary-1.log")));

        _tools.Run(default!, default!, default!).ReturnsForAnyArgs(new ToolResult(0, ""));
        Assert.Equal("scaffold: no IaC/envs/ephemeral.tfvars to put the Entra ids in", Error());

        _tools.Run(default!, default!, default!).ReturnsForAnyArgs(c => { Files.Put(Tfvars, "x\n"); return new ToolResult(0, ""); });
        _git.On("commit", 1, "nothing to commit");
        Assert.Equal("scaffold: commit failed: nothing to commit", Error());

        _git.On("commit", 0);
        Func<RepoState> lookup = () => throw new FactoryException("GitHub 401: Bad credentials");
        _github.Lookup(Arg.Any<string>()).Returns(_ => lookup());
        Assert.Equal("github: GitHub 401: Bad credentials", Error());

        lookup = () => RepoState.Missing;
        _github.CreateRepo(Arg.Any<string>()).Returns("cannot create me/factory-canary: GitHub 403: no");
        Assert.Equal("github: cannot create me/factory-canary: GitHub 403: no", Error());

        lookup = () => RepoState.Empty;
        _git.On("push", 1, "denied");
        Assert.Equal("github: push failed: denied", Error());
        _deploy.DidNotReceiveWithAnyArgs().PrepareGitHub(default!);
    }

    [Fact]
    public void Appservice_free_hosting_is_set_in_process_not_by_running_factory()
    {
        _canary.Options().Returns(_ => new JsonObject { ["name"] = "canary", ["resource"] = "Item", ["db"] = "none", ["ui"] = "react", ["hosting"] = "appservice-free" });
        string? committed = null;
        _git.On("commit", () => { committed = Files.Text(Tfvars); return new Factory.Core.Abstractions.GitResult(0, ""); });

        Sut.Run(_session, true, false);

        Assert.Contains("hosting = \"appservice-free\"", committed);
        Assert.Contains("location = \"westus2\"", committed);
        _tools.DidNotReceive().Run(Arg.Any<string>(), "factory", Arg.Any<IReadOnlyList<string>>());
    }

    [Fact]
    public void Events_are_turned_on_in_process_and_a_scaffold_without_env_tfvars_stops_the_canary()
    {
        _canary.Options().Returns(_ => new JsonObject { ["name"] = "canary", ["resource"] = "Item", ["db"] = "postgres", ["ui"] = "react", ["events"] = true });
        string? committed = null;
        _git.On("commit", () => { committed = Files.Text(Tfvars); return new Factory.Core.Abstractions.GitResult(0, ""); });

        Sut.Run(_session, true, false);

        Assert.Contains("include_events = true", committed);
        _tools.DidNotReceive().Run(Arg.Any<string>(), "factory", Arg.Any<IReadOnlyList<string>>());

        _tools.Run(default!, default!, default!).ReturnsForAnyArgs(new ToolResult(0, ""));
        Assert.Throws<FactoryException>(() => Sut.Run(_session, true, false));
        Assert.Equal("scaffold: factory scaffold-events: no IaC/envs/*.tfvars here; run it in the scaffold's root after dotnet new", (string?)Canary["error"]);
    }

    [Fact]
    public void A_failed_hosting_step_stops_the_canary_before_anything_deploys()
    {
        _canary.Options().Returns(_ => new JsonObject { ["name"] = "canary", ["resource"] = "Item", ["db"] = "none", ["ui"] = "react", ["hosting"] = "appservice-free" });
        _tools.Run(default!, default!, default!).ReturnsForAnyArgs(new ToolResult(0, ""));

        Assert.Throws<FactoryException>(() => Sut.Run(_session, true, false));

        Assert.Equal("scaffold: factory scaffold-hosting appservice-free: no IaC/envs/*.tfvars here; run it in the scaffold's root after dotnet new", (string?)Canary["error"]);
    }

    [Fact]
    public void Full_needs_the_tfvars_to_set_use_platform_in()
    {
        _canary.Options().Returns(new JsonObject { ["name"] = "canary", ["resource"] = "Item", ["db"] = "sqlite", ["ui"] = "none" });
        _tools.Run(default!, default!, default!).ReturnsForAnyArgs(new ToolResult(0, ""));

        Assert.Throws<FactoryException>(() => Sut.Run(_session, false, full: true));

        Assert.Equal("scaffold: no IaC/envs/ephemeral.tfvars to set use_platform in", (string?)Canary["error"]);
    }

    // --- canary-destroy ---------------------------------------------------------------------------

    private void NoState() => _state.Outputs("me/factory-canary", "j000", Arg.Any<IReadOnlyCollection<string>>()).Returns((IReadOnlyDictionary<string, string?>?)null);

    private void Recorded(string teardown = "") =>
        Files.Put(CanaryJson, $$"""{"fingerprint":"fp","status":"pass","repo":"me/factory-canary","sha":"sha-c","log":"canary-3.log","n":3{{teardown}}}""");

    [Fact]
    public void Teardown_destroys_j000_records_down_appends_to_the_log_and_prints_down()
    {
        Recorded(""","teardown":{"status":"failed","error":"x","startedAt":null,"failures":2}""");
        Files.Put(Path.Combine(Home, "canary-3.log"), "## Smoke\n");
        NoState();

        Assert.Equal(["down"], Sut.Teardown(_session));

        Assert.Equal("""{"status":"down","error":null,"startedAt":"2026-11-10T12:00:00.000Z","failures":0}""", Canary["teardown"]!.ToJsonString());
        Assert.Equal("## Smoke\n\n\n## Destroy\nj000 destroyed" + Environment.NewLine, Files.Text(Path.Combine(Home, "canary-3.log")));
        Assert.Equal("""{"ts":"2026-11-10T12:00:00.000Z","job":"canary","kind":"destroy","detail":"down"}""", _session.Events.Single().ToJsonString());
        _deploy.Received(1).RemovePreview("me/factory-canary", "j000", "sha-c");
        _held.Received(1).Dispose();
    }

    [Fact]
    public void A_teardown_that_fails_counts_it_and_keeps_its_error()
    {
        Recorded();
        _deploy.RemovePreview("me/factory-canary", "j000", "sha-c").Returns("destroy.yml ended failure: Error: rg still has resources");

        Assert.Equal(["failed"], Sut.Teardown(_session));

        Assert.Equal(("failed", "destroy.yml ended failure: Error: rg still has resources", 1),
            ((string?)Canary["teardown"]!["status"], (string?)Canary["teardown"]!["error"], (int)Canary["teardown"]!["failures"]!));
        Assert.Equal("failed: destroy.yml ended failure: Error: rg still has resources", (string?)_session.Events.Single()["detail"]);
    }

    [Fact]
    public void State_still_there_after_its_destroy_or_an_error_on_the_way_is_a_failed_teardown()
    {
        Recorded();
        Assert.Equal(["failed"], Sut.Teardown(_session));
        Assert.Equal("j000's Terraform state is still there", (string?)Canary["teardown"]!["error"]);

        _deploy.RemovePreview(default!, default!, default).ReturnsForAnyArgs(_ => throw new FactoryException("cannot dispatch destroy.yml: x"));
        Sut.Teardown(_session);
        Assert.Equal(("cannot dispatch destroy.yml: x", 2), ((string?)Canary["teardown"]!["error"], (int)Canary["teardown"]!["failures"]!));
    }

    [Fact]
    public void A_teardown_with_no_canary_has_nothing_to_do()
    {
        Assert.Empty(Sut.Teardown(_session));
        Assert.Empty(_session.Events);

        _deploy.DidNotReceiveWithAnyArgs().RemovePreview(default!, default!, default);
    }

    [Fact]
    public void Teardown_waits_up_to_30_seconds_for_canary_lock_and_refuses_another_machines_lease_at_once()
    {
        _lock.TryTake(out Arg.Any<bool>()).Returns(x => { x[0] = false; return null; });
        Assert.Equal("canary-destroy refused: another canary is running (canary.lock)", Assert.Throws<FactoryException>(() => Sut.Teardown(_session)).Message);
        Assert.Equal(31, _pause.Sleeps.Count);

        _pause.Sleeps.Clear();
        _lock.TryTake(out Arg.Any<bool>()).Returns(x => { x[0] = true; return null; });
        Assert.Equal("canary-destroy refused: another canary is running on another machine (locks/canary)", Assert.Throws<FactoryException>(() => Sut.Teardown(_session)).Message);
        Assert.Empty(_pause.Sleeps);
    }
    [Fact]
    public void Retry_marks_a_recorded_failure_retry_so_the_canary_is_wanted_again_and_runs_nothing()
    {
        var path = Path.Combine(Home, "canary.json");
        Files.Put(path, """{"fingerprint":"sha256:f","status":"failed","error":"boom","n":2}""");

        Assert.Equal("canary: retry queued", Sut.Retry());
        Assert.Equal("retry", (string?)System.Text.Json.Nodes.JsonNode.Parse(Files.Text(path)!)!["status"]);
        Assert.Equal("boom", (string?)System.Text.Json.Nodes.JsonNode.Parse(Files.Text(path)!)!["error"]);
        Assert.Equal("canary: nothing to retry", Sut.Retry());

        Files.Put(path, """{"fingerprint":"sha256:f","status":"pass"}""");
        Assert.Equal("canary: nothing to retry", Sut.Retry());
        _launcher.DidNotReceiveWithAnyArgs().StartDetached(default!);
    }
}
