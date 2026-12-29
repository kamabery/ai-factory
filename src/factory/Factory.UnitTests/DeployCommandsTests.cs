using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>The deploy set's commands, ported with spec 09: deploy, deploy-log, deploy-fix, block, redeploy, destroy, sweep, qa-login, canary.</summary>
public class DeployCommandsTests : CommandTestBase
{
    private readonly IDeployService _deploy = Substitute.For<IDeployService>();
    private readonly IPreviewState _state = Substitute.For<IPreviewState>();
    private readonly IFactoryLauncher _launcher = Substitute.For<IFactoryLauncher>();
    private readonly DeployOptions _o = new();
    private readonly IPlatform _platform = Substitute.For<IPlatform>();
    private readonly FakePause _pause;
    private readonly IGitClient _git = Substitute.For<IGitClient>();
    private readonly ICanary _canary = Substitute.For<ICanary>();
    private readonly ICanaryService _canaryRun = Substitute.For<ICanaryService>();
    private readonly IGitHub _github = Substitute.For<IGitHub>();

    private static readonly JsonObject Urls = new() { ["frontend"] = "https://web", ["api"] = "https://api", ["health"] = "https://web/api/health" };

    public DeployCommandsTests()
    {
        _pause = new FakePause(Clock);
        _deploy.NotMigrated(default!, default!).ReturnsForAnyArgs((string?)null);
        DotEnv.Get("FACTORY_DEPLOYS").Returns("on");
        _platform.Configured.Returns(true);
        _platform.Status().Returns("awake");
        Diff("src/Api/NotesController.cs", "README.md");
        _canary.Inputs().Returns(new Dictionary<string, string> { ["infra"] = "i", ["templates"] = "t", ["deploy"] = "d" });
        LastPass("i", "t", "d");
        Deployed(3);
        _canaryRun.ForJob(default!, default!, default!).ReturnsForAnyArgs(new CanaryVerdict(true, null, "canary-9.log"));
    }

    /// <summary>What the last canary that passed was run with.</summary>
    private void LastPass(string infra, string templates, string deploy) => Files.Put(Path.Combine(Home, "canary.json"),
        $$$"""{"status":"pass","n":8,"passes":[{"n":8,"inputs":{"infra":"{{{infra}}}","templates":"{{{templates}}}","deploy":"{{{deploy}}}"}}]}""");

    /// <summary>How many successful runs GitHub has of the app's deploy.yml.</summary>
    private void Deployed(int runs) => _github.Send(HttpMethod.Get, "/repos/o/todo/actions/workflows/deploy.yml/runs?status=success&per_page=1")
        .Returns(new GitHubResponse(200, new JsonObject { ["total_count"] = runs }, null));

    /// <summary>The job's changes, as <c>git diff --name-only factory/base...HEAD</c> lists them.</summary>
    private void Diff(params string[] paths)
    {
        _git.Run(Arg.Any<string>(), Arg.Is<string[]>(a => a.Contains("rev-parse"))).Returns(new GitResult(0, ""));
        _git.Run(Arg.Any<string>(), Arg.Is<string[]>(a => a.Contains("diff"))).Returns(new GitResult(0, string.Join("\n", paths)));
    }

    private DeployCommand Deploy => new(_deploy, _platform, _canary, _canaryRun, _github, Paths, Files, DotEnv, _git, _pause, Options.Create(_o), Clock);

    private static FakeSession InDeploy(JsonObject? deploy = null) =>
        FakeSession.With(Jobs.New("J-001", "deploy", target: "o/todo").With("deploy", deploy));

    private void Attempt(DeployAttempt r) => _deploy.Attempt(default!, default!, default, default).ReturnsForAnyArgs(r);

    private static DeployAttempt Failed(string log) => new(false, "sha-2", "https://gh/runs/2", null, "2026-11-11T12:00:00Z", log);

    // --- deploy -----------------------------------------------------------------------------------

    [Fact]
    public void A_passing_attempt_records_the_preview_up_and_moves_the_job_to_sre()
    {
        var s = InDeploy();
        Attempt(new DeployAttempt(true, "sha-1", "https://gh/runs/1", Urls.DeepClone().AsObject(), "2026-11-11T12:00:00Z", ""));

        var r = Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal(["frontend: https://web", "api: https://api"], r.Out);
        var j = s.Job("J-001");
        Assert.Equal("sre", (string?)j["stage"]);
        Assert.Equal("""{"env":"j001","status":"up","attempts":1,"sha":"sha-1","run":"https://gh/runs/1","urls":{"frontend":"https://web","api":"https://api","health":"https://web/api/health"},"appliedAt":"2026-11-10T12:00:00.000Z","destroyAt":"2026-11-11T12:00:00Z","round":1,"code":"d"}""",
            j["deploy"]!.ToJsonString());
        Assert.Equal(["deploy", "stage"], s.Kinds);
        Assert.Equal("up https://web", (string?)s.Events[0]["detail"]);
        _deploy.Received(1).Attempt(s, Arg.Is<Job>(x => x.Id == "J-001"), false, null);
    }

    // Spec 27: the SRE stage needs telemetry to judge and code to judge it on.
    [Fact]
    public void A_pass_whose_telemetry_proof_skipped_goes_to_approve_with_a_note()
    {
        var s = InDeploy();
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", "", TelemetryOutcome.Skipped("no trace_page_path")));

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal("approve", (string?)s.Job("J-001")["stage"]);
        Assert.Equal(["deploy", "stage", "note"], s.Kinds);
        Assert.Equal("sre skipped: telemetry skipped (no trace_page_path)", (string?)s.Events[^1]["detail"]);
    }

    // Spec 28, step 6a: flags with no store to register them in.
    [Fact]
    public void A_pass_with_a_flags_note_appends_it_after_the_deploy_event()
    {
        var s = InDeploy();
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", "", TelemetryOutcome.Pass,
            "flags register skipped: no flag store (no flags_table in IaC/envs/ephemeral.tfvars)"));

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal(["deploy", "note"], s.Kinds.Take(2));
        Assert.Equal("flags register skipped: no flag store (no flags_table in IaC/envs/ephemeral.tfvars)", (string?)s.Events[1]["detail"]);
    }

    [Fact]
    public void A_pass_whose_changes_are_docs_only_goes_to_approve_with_a_note()
    {
        Diff("README.md", "docs/DESIGN.md", "CHANGELOG.MD");
        var s = InDeploy();
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", "", TelemetryOutcome.Pass));

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal("approve", (string?)s.Job("J-001")["stage"]);
        Assert.Equal("sre skipped: docs only", (string?)s.Events[^1]["detail"]);
        _git.Received().Run(Path.Combine(Work, "jobs", "J-001"), "-c", "core.quotePath=false", "diff", "--name-only", "factory/base...HEAD");
    }

    [Fact]
    public void A_diff_that_cannot_be_read_does_not_skip_the_sre_stage()
    {
        _git.Run(Arg.Any<string>(), Arg.Is<string[]>(a => a.Contains("diff"))).Returns(new GitResult(128, "fatal: bad revision"));
        var s = InDeploy();
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", "", TelemetryOutcome.Pass));

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal("sre", (string?)s.Job("J-001")["stage"]);
    }

    [Fact]
    public void An_api_only_preview_is_announced_by_its_api()
    {
        var s = InDeploy();
        Attempt(new DeployAttempt(true, "sha-1", "r", new JsonObject { ["frontend"] = null, ["api"] = "https://api" }, "t", ""));

        Assert.Equal(["frontend: ", "api: https://api"], Deploy.Run(Args("deploy", "J-001"), s).Out);
        Assert.Equal("up https://api", (string?)s.Events[0]["detail"]);
    }

    [Fact]
    public void Each_attempt_is_counted_and_saved_as_applying_before_it_starts()
    {
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "failed", ["attempts"] = 2 });
        string? during = null;
        _deploy.Attempt(default!, default!, default, default).ReturnsForAnyArgs(_ => { during = s.Saved; return Failed("## GitHub\nError: boom"); });

        Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        Assert.Contains("\"status\":\"applying\",\"attempts\":3", during);
    }

    [Fact]
    public void A_deploy_whose_process_died_resumes_that_attempt_without_counting_it()
    {
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "applying", ["attempts"] = 5 });
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", ""));

        Deploy.Run(Args("deploy", "J-001"), s);

        _deploy.Received(1).Attempt(s, Arg.Any<Job>(), true, null);
        Assert.Equal(5, (int)s.Job("J-001")["deploy"]!["attempts"]!);
    }

    // --- wake (spec 24) ----------------------------------------------------------------------------

    [Fact]
    public void An_awake_platform_is_not_started()
    {
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", ""));
        Deploy.Run(Args("deploy", "J-001"), InDeploy());
        _platform.DidNotReceive().Start();
    }

    [Fact]
    public void Without_a_configured_platform_nothing_is_woken()
    {
        _platform.Configured.Returns(false);
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", ""));
        Deploy.Run(Args("deploy", "J-001"), InDeploy());
        _platform.DidNotReceive().Status();
    }

    [Fact]
    public void A_sleeping_platform_is_woken_within_the_attempt_with_the_lock_released()
    {
        _platform.Status().Returns("asleep");
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "failed", ["attempts"] = 1 });
        string? waking = null, applying = null;
        _platform.Start().Returns(_ => { waking = s.Saved; return "platform: awake"; });
        _deploy.Attempt(default!, default!, default, default).ReturnsForAnyArgs(_ =>
        {
            applying = s.Saved;
            return new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", "");
        });

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Contains("\"status\":\"waking\",\"attempts\":2", waking);
        Assert.Contains("\"status\":\"applying\",\"attempts\":2", applying);
        Assert.Equal(1, s.Unlocks);
        Assert.Equal("up", (string?)s.Job("J-001")["deploy"]!["status"]);
    }

    [Fact]
    public void A_wake_that_fails_is_a_failed_attempt_and_nothing_is_deployed()
    {
        _platform.Status().Returns("asleep");
        _platform.Start().Returns<string>(_ => throw new FactoryException("platform refused: az start failed: ERROR: quota"));
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "up", ["sha"] = "sha-0", ["attempts"] = 0 });

        var e = Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        Assert.StartsWith("deploy attempt 1 failed: platform refused: az start failed: ERROR: quota", e.Message);
        var d = s.Job("J-001")["deploy"]!;
        Assert.Equal(("failed", 1, "sha-0"), ((string?)d["status"], (int)d["attempts"]!, (string?)d["sha"]));
        Assert.Equal("## Platform\nplatform refused: az start failed: ERROR: quota" + Environment.NewLine, Files.Text(JobFile("J-001", "deploy-1.log")));
        _deploy.DidNotReceiveWithAnyArgs().Attempt(default!, default!, default, default);
    }

    [Fact]
    public void A_deploy_that_died_while_waking_resumes_that_attempt_as_a_fresh_run()
    {
        // Nothing was dispatched while waking, so the attempt is resumed without the newest-run rule.
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "waking", ["attempts"] = 5 });
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", ""));

        Deploy.Run(Args("deploy", "J-001"), s);

        _deploy.Received(1).Attempt(s, Arg.Any<Job>(), false, null);
        Assert.Equal(5, (int)s.Job("J-001")["deploy"]!["attempts"]!);
    }

    [Fact]
    public void A_redeploy_over_a_live_preview_offers_the_head_it_was_applied_at_as_since()
    {
        var s = InDeploy(new JsonObject { ["status"] = "up", ["sha"] = "sha-0", ["attempts"] = 0, ["env"] = "j001" });
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", ""));

        Deploy.Run(Args("deploy", "J-001"), s);

        _deploy.Received(1).Attempt(s, Arg.Any<Job>(), false, "sha-0");
    }

    [Fact]
    public void After_a_failed_attempt_a_redeploy_offers_no_since()
    {
        // A failed attempt may have left the preview half applied, so the next one deploys everything.
        var s = InDeploy(new JsonObject { ["status"] = "failed", ["sha"] = "sha-0", ["attempts"] = 1, ["env"] = "j001" });
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", ""));

        Deploy.Run(Args("deploy", "J-001"), s);

        _deploy.Received(1).Attempt(s, Arg.Any<Job>(), false, null);
    }

    [Fact]
    public void A_failed_attempt_writes_its_log_records_the_first_error_and_exits_1_in_deploy()
    {
        var s = InDeploy();
        Attempt(Failed("## GitHub\nrun x: failure\nError: exec: az not found"));

        var e = Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        Assert.Equal("deploy attempt 1 failed: Error: exec: az not found; see deploy-1.log (factory deploy-log J-001)", e.Message);
        Assert.Equal(1, e.ExitCode);
        var j = s.Job("J-001");
        Assert.Equal(("deploy", "failed", "sha-2", "2026-11-11T12:00:00Z"), ((string?)j["stage"], (string?)j["deploy"]!["status"], (string?)j["deploy"]!["sha"], (string?)j["deploy"]!["destroyAt"]));
        Assert.Equal("## GitHub\nrun x: failure\nError: exec: az not found" + Environment.NewLine, Files.Text(JobFile("J-001", "deploy-1.log")));
        Assert.Equal("failed (attempt 1): Error: exec: az not found", (string?)s.Events.Single()["detail"]);
    }

    [Fact]
    public void An_attempt_records_its_round_and_a_failed_one_keeps_the_addresses_it_read()
    {
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "failed", ["attempts"] = 0, ["round"] = 1 });
        s.Job("J-001")["round"] = 2;
        Attempt(Failed("## Sign-in smoke\nError: sign-in smoke: x") with { Urls = new JsonObject { ["frontend"] = "https://fe" } });

        Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        var d = s.Job("J-001")["deploy"]!;
        Assert.Equal(("failed", 2, "https://fe"), ((string?)d["status"], (int?)d["round"], (string?)d["urls"]?["frontend"]));
    }

    [Fact]
    public void The_fifth_failed_attempt_blocks_the_job_deploy_failed_and_a_sixth_is_refused()
    {
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "failed", ["attempts"] = 4 });
        Attempt(Failed("Error: boom"));

        Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        var j = s.Job("J-001");
        Assert.Equal(("blocked", "deploy-failed", "Error: boom"), ((string?)j["stage"], (string?)j["flag"]!["reason"], (string?)j["flag"]!["detail"]));

        j["stage"] = "deploy";
        Assert.Equal("deploy refused: J-001 has used its 5 attempts", Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s)).Message);
    }

    [Fact]
    public void A_missing_GitHub_PAT_permission_gives_the_attempt_back_and_blocks_the_job_naming_it()
    {
        var s = InDeploy();
        Attempt(Failed($"## Factory\nError: cannot create the preview environment: GitHub 403: no; {GitHubErrors.AppNeeds("environments=write")}"));

        var e = Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        Assert.Equal($"deploy refused by GitHub: {GitHubErrors.AppNeeds("environments=write")}; then run: factory redeploy J-001", e.Message);
        var j = s.Job("J-001");
        Assert.Equal(("blocked", "github-permission", 0), ((string?)j["stage"], (string?)j["flag"]!["reason"], (int)j["deploy"]!["attempts"]!));
        Assert.Equal(GitHubErrors.AppNeeds("environments=write"), (string?)j["flag"]!["detail"]);
    }

    [Fact]
    public void A_bootstrap_skips_the_deploy_whatever_its_attempts_and_shows_no_stale_failure()
    {
        // J-018: in deploy with three attempts spent on GitHub's 404 for a deploy.yml not yet on main.
        var s = FakeSession.With(Jobs.New("J-001", "deploy").With("kind", "bootstrap").With("deploy", new JsonObject { ["attempts"] = 3, ["status"] = "failed" }));

        var r = Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal([$"skipped: {Verdicts.BootstrapNoDeploy}"], r.Out);
        Assert.Equal(("approve", "down"), ((string?)s.Job("J-001")["stage"], (string?)s.Job("J-001")["deploy"]!["status"]));
        Assert.Equal(["stage", "note"], s.Kinds);
        _deploy.DidNotReceiveWithAnyArgs().Attempt(default!, default!, default, default);

        var fresh = FakeSession.With(Jobs.New("J-002", "deploy").With("kind", "bootstrap"));
        Deploy.Run(Args("deploy", "J-002"), fresh);
        Assert.Null(fresh.Job("J-002")["deploy"]);
    }

    // Spec 46: it has IaC/, and no deploy workflow a preview could run.
    [Fact]
    public void A_job_on_the_templates_repo_has_no_preview()
    {
        var s = InDeploy();
        DotEnv.Get("FACTORY_TEMPLATES_REPO").Returns((string?)s.Job("J-001")["target"]);
        Files.Put(Path.Combine(Work, "jobs", "J-001", "IaC", "main.tf"), "x");

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal("approve", (string?)s.Job("J-001")["stage"]);
        Assert.Contains(s.Events, e => (string?)e["detail"] == Verdicts.TemplatesNoDeploy);
    }

    [Fact]
    public void A_clone_with_nothing_to_deploy_skips_the_deploy_and_shows_no_stale_failure()
    {
        // Cloud J-001 on ai-factory-hello: a console app, blocked environment on GitHub's 404 for a deploy.yml it never had.
        var s = InDeploy(new JsonObject { ["attempts"] = 0, ["status"] = "failed" });
        Files.Put(Path.Combine(Work, "jobs", "J-001", ".git", "HEAD"), "ref: refs/heads/factory/J-001");
        Files.Put(Path.Combine(Work, "jobs", "J-001", "src", "Hello", "Program.cs"), "x");

        var r = Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal([$"skipped: {Verdicts.NothingToDeploy}"], r.Out);
        Assert.Equal(("approve", "down"), ((string?)s.Job("J-001")["stage"], (string?)s.Job("J-001")["deploy"]!["status"]));
        Assert.Equal(["stage", "note"], s.Kinds);
        _deploy.DidNotReceiveWithAnyArgs().Attempt(default!, default!, default, default);
    }

    // --- deploy: the canary (contract, "Canary", "When one runs") ------------------------------------

    private DeployAttempt Passed() => new(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", "", TelemetryOutcome.Pass);

    [Theory]
    [InlineData("i", 0)]    // a new app on proven infrastructure
    [InlineData("old", 3)]  // an existing app, whatever it changes
    public void Most_deploys_start_without_a_canary(string infra, int runs)
    {
        Diff("IaC/servicebus.tf");
        LastPass(infra, "old", "old");
        Deployed(runs);
        Attempt(Passed());

        Deploy.Run(Args("deploy", "J-001"), InDeploy());

        _canaryRun.DidNotReceiveWithAnyArgs().ForJob(default!, default!, default!);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(404)]
    public void A_new_apps_first_deploy_on_changed_infrastructure_runs_a_canary_then_the_attempt(int status)
    {
        LastPass("old", "t", "d");
        _github.Send(default!, default!).ReturnsForAnyArgs(new GitHubResponse(status, new JsonObject { ["total_count"] = 0 }, null));
        var s = InDeploy();
        (string?, string?, int)? during = null;
        _canaryRun.ForJob(default!, default!, default!).ReturnsForAnyArgs(_ =>
        {
            var d = JsonNode.Parse(s.Saved!)!["jobs"]![0]!["deploy"]!;
            during = ((string?)d["status"], (string?)d["canaryFor"], (int)d["attempts"]!);
            return new CanaryVerdict(true, null, "canary-9.log");
        });
        Attempt(Passed());

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal(("canary", "deploy", 0), during);
        _canaryRun.Received(1).ForJob(s, "J-001", "a new app's first deploy, and the templates' infrastructure changed since pass #8");
        var after = s.Job("J-001");
        Assert.Equal(("sre", "up", 1, false), ((string?)after["stage"], (string?)after["deploy"]!["status"], (int)after["deploy"]!["attempts"]!, after["deploy"]!.AsObject().ContainsKey("canaryFor")));
    }

    [Fact]
    public void A_GitHub_that_cannot_say_whether_it_is_the_first_deploy_starts_no_canary()
    {
        LastPass("old", "t", "d");
        _github.Send(default!, default!).ReturnsForAnyArgs(new GitHubResponse(0, null, null));
        Attempt(Passed());

        Deploy.Run(Args("deploy", "J-001"), InDeploy());

        _canaryRun.DidNotReceiveWithAnyArgs().ForJob(default!, default!, default!);
    }

    [Fact]
    public void A_canary_that_fails_before_the_deploy_blocks_the_job_and_uses_no_attempt()
    {
        LastPass("old", "t", "d");
        Deployed(0);
        _canaryRun.ForJob(default!, default!, default!).ReturnsForAnyArgs(new CanaryVerdict(false, "Error: exec: az not found", "canary-9.log"));
        var s = InDeploy();

        var e = Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        Assert.Equal("deploy stopped, as the canary failed: this is the factory's fault, not the job's: Error: exec: az not found; see canary-9.log, then run: factory redeploy J-001", e.Message);
        var j = s.Job("J-001");
        Assert.Equal(("blocked", "canary-failed", "Error: exec: az not found", "canary-9.log", 0),
            ((string?)j["stage"], (string?)j["flag"]!["reason"], (string?)j["flag"]!["detail"], (string?)j["flag"]!["log"], (int)j["deploy"]!["attempts"]!));
        Assert.Null(j["deploy"]!["status"]);
        Assert.Equal("canary-9.log", (string?)JsonNode.Parse(s.Saved!)!["jobs"]![0]!["flag"]!["log"]);
        _deploy.DidNotReceiveWithAnyArgs().Attempt(default!, default!, default, default);

        new RedeployCommand(Clock).Run(Args("redeploy", "J-001"), s);
        Assert.Equal("approved", (string?)s.Job("J-001")["stage"]);
    }

    [Fact]
    public void A_deploy_that_died_in_the_canary_before_it_runs_the_canary_again_and_counts_one_attempt()
    {
        LastPass("old", "t", "d");
        Deployed(0);
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "canary", ["canaryFor"] = "deploy", ["attempts"] = 0 });
        Attempt(Passed());

        Deploy.Run(Args("deploy", "J-001"), s);

        _canaryRun.ReceivedWithAnyArgs(1).ForJob(default!, default!, default!);
        Assert.Equal(1, (int)s.Job("J-001")["deploy"]!["attempts"]!);
        _deploy.Received(1).Attempt(s, Arg.Any<Job>(), false, null);
    }

    [Theory]
    [InlineData("t", "old", "src/x.cs", 3, "its deploy failed, and the factory's deploy code changed since a deploy last worked")]
    [InlineData("old", "d", "IaC/main.tf", 3, "its deploy failed, and the templates it uses changed since pass #8")]
    [InlineData("old", "d", ".github/workflows/deploy.yml", 3, "its deploy failed, and the templates it uses changed since pass #8")]
    [InlineData("old", "d", "src/x.cs", 0, "its deploy failed, and the templates it uses changed since pass #8")]
    [InlineData("old", "d", "src/x.cs", 3, null)]
    [InlineData("t", "d", "IaC/main.tf", 0, null)]
    public void A_failure_runs_a_canary_only_when_it_may_be_the_factorys(string templates, string deploy, string changed, int runs, string? why)
    {
        LastPass("i", templates, deploy);
        Diff(changed);
        Deployed(runs);
        Attempt(Failed("Error: boom"));
        var s = InDeploy();

        var e = Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        // The canary passed (or none was needed), so the failure is the job's, as before.
        Assert.StartsWith("deploy attempt 1 failed: Error: boom", e.Message);
        var j = s.Job("J-001");
        Assert.Equal(("deploy", "failed", 1), ((string?)j["stage"], (string?)j["deploy"]!["status"], (int)j["deploy"]!["attempts"]!));
        Assert.Equal("failed", (string?)JsonNode.Parse(s.Saved!)!["jobs"]![0]!["deploy"]!["status"]);
        if (why is null) _canaryRun.DidNotReceiveWithAnyArgs().ForJob(default!, default!, default!);
        else _canaryRun.Received(1).ForJob(s, "J-001", why);
    }

    [Fact]
    public void A_failure_whose_canary_fails_too_gives_the_attempt_back_and_blocks_the_job()
    {
        LastPass("i", "t", "old");
        Attempt(Failed("Error: boom"));
        _canaryRun.ForJob(default!, default!, default!).ReturnsForAnyArgs(new CanaryVerdict(false, "Error: exec: az not found", "canary-9.log"));
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "failed", ["attempts"] = 4 });

        Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        var j = s.Job("J-001");
        Assert.Equal(("blocked", "canary-failed", 4, "failed"), ((string?)j["stage"], (string?)j["flag"]!["reason"], (int)j["deploy"]!["attempts"]!, (string?)j["deploy"]!["status"]));
    }

    [Fact]
    public void The_deploy_code_a_job_deployed_with_is_proven_for_the_next()
    {
        LastPass("i", "t", "old");
        Attempt(Passed());
        var s = FakeSession.With(Jobs.New("J-001", "deploy", target: "o/todo"), Jobs.New("J-002", "deploy", target: "o/todo"));
        Deploy.Run(Args("deploy", "J-001"), s);
        Attempt(Failed("Error: boom"));

        Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-002"), s));

        _canaryRun.DidNotReceiveWithAnyArgs().ForJob(default!, default!, default!);
    }

    [Fact]
    public void A_deploy_that_died_in_the_canary_after_a_failure_runs_it_again_and_deploys_nothing()
    {
        LastPass("i", "t", "old");
        Files.Put(JobFile("J-001", "deploy-2.log"), "## GitHub\nError: boom");
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "canary", ["canaryFor"] = "failure", ["attempts"] = 2 });

        var e = Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        Assert.Equal("deploy attempt 2 failed: Error: boom; see deploy-2.log (factory deploy-log J-001)", e.Message);
        _canaryRun.ReceivedWithAnyArgs(1).ForJob(default!, default!, default!);
        _deploy.DidNotReceiveWithAnyArgs().Attempt(default!, default!, default, default);
    }

    [Fact]
    public void Deploy_refuses_outside_deploy_and_with_deploys_off()
    {
        Assert.Equal("deploy refused: J-001 is in 'approved', needs deploy",
            Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), FakeSession.With(Jobs.New("J-001", "approved")))).Message);
        DotEnv.Get("FACTORY_DEPLOYS").Returns((string?)null);
        Assert.Equal("deploy refused: deploys are off (FACTORY_DEPLOYS in .env)",
            Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), InDeploy())).Message);
    }

    [Fact]
    public void A_target_that_still_deploys_through_HCP_blocks_the_job_naming_the_fix_and_spends_no_attempt()
    {
        var s = InDeploy();
        _deploy.NotMigrated("o/todo", Path.Combine(Work, "jobs", "J-001")).Returns("o/todo still deploys through HCP Terraform: adopt");

        var e = Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        Assert.Equal(("deploy refused: o/todo still deploys through HCP Terraform: adopt", 1), (e.Message, e.ExitCode));
        var j = s.Job("J-001");
        Assert.Equal(("blocked", "environment", "o/todo still deploys through HCP Terraform: adopt"), ((string?)j["stage"], (string?)j["flag"]!["reason"], (string?)j["flag"]!["detail"]));
        Assert.Null(j["deploy"]?["attempts"]);
        _deploy.DidNotReceiveWithAnyArgs().Attempt(default!, default!, default, default);
    }

    [Fact]
    public void Deploy_waits_unlocked_while_a_destroy_is_taking_the_preview_down()
    {
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "destroying", ["destroyStartedAt"] = Now, ["attempts"] = 0 });
        _pause.Meanwhile = () => s.Job("J-001")["deploy"]!["status"] = "down";
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", "", TelemetryOutcome.Pass));

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Single(_pause.Sleeps);
        Assert.Equal("up", (string?)s.Job("J-001")["deploy"]!["status"]);
    }

    [Fact]
    public void A_destroy_that_has_run_past_the_stale_limit_is_not_waited_for()
    {
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "destroying", ["destroyStartedAt"] = "2026-11-10T10:29:00.000Z", ["attempts"] = 0 });
        Attempt(new DeployAttempt(true, "sha-1", "r", Urls.DeepClone().AsObject(), "t", "", TelemetryOutcome.Pass));

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Empty(_pause.Sleeps);
    }

    [Fact]
    public void An_attempt_whose_push_failed_keeps_the_commit_last_applied_which_destroy_needs()
    {
        var s = InDeploy(new JsonObject { ["env"] = "j001", ["status"] = "failed", ["sha"] = "sha-0", ["destroyAt"] = "t0", ["attempts"] = 0 });
        Attempt(new DeployAttempt(false, null, null, null, null, "## Push\nError: push failed"));

        Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        Assert.Equal(("sha-0", "t0"), ((string?)s.Job("J-001")["deploy"]!["sha"], (string?)s.Job("J-001")["deploy"]!["destroyAt"]));
    }

    [Fact]
    public void Deploy_runs_in_a_tool_install_since_spec_16()
    {
        Paths.IsToolInstall.Returns(true);

        var e = Record.Exception(() => Deploy.Run(Args("deploy", "J-001"), InDeploy()));

        Assert.DoesNotContain("checkout install", e?.Message ?? "", StringComparison.Ordinal);
    }

    // --- deploy-log -------------------------------------------------------------------------------

    [Fact]
    public void DeployLog_prints_the_last_attempts_log_by_number()
    {
        var s = InDeploy();
        Files.Put(JobFile("J-001", "deploy-2.log"), "two\n");
        Files.Put(JobFile("J-001", "deploy-10.log"), "ten\n");
        Files.Put(JobFile("J-001", "round-1/deploy-99.log"), "elsewhere\n");
        Files.Put(JobFile("J-001", "smoke-11.log"), "smoke\n");

        Assert.Equal(["ten\n"], new DeployLogCommand(Paths, Files).Run(Args("deploy-log", "J-001"), s).Out);
    }

    [Fact]
    public void DeployLog_refuses_a_job_with_no_failed_deploy() =>
        Assert.Equal("J-001 has no failed deploy",
            Assert.Throws<FactoryException>(() => new DeployLogCommand(Paths, Files).Run(Args("deploy-log", "J-001"), InDeploy())).Message);

    // --- deploy-fix and block ---------------------------------------------------------------------

    private static FakeSession FailedDeploy(int fixes = 0) =>
        FakeSession.With(Jobs.New("J-001", "deploy").With("deployFixes", fixes).With("deploy", new JsonObject { ["status"] = "failed", ["attempts"] = 2 })
            .With("reviews", new JsonObject { ["security"] = "pass", ["code"] = "pass", ["ux"] = "pass", ["ui"] = "pass" }));

    private DeployFixCommand Fix => new(Paths, Files, DotEnv, Options.Create(new FactoryOptions { WorkingDirectory = Work }), Clock);

    [Fact]
    public void DeployFix_sends_the_job_back_to_build_as_a_new_round_with_its_diagnosis()
    {
        var s = FailedDeploy();
        Files.Put(Path.Combine(Work, "diag.md"), "The migration fails.\nDrop the duplicate.");

        Assert.Equal(["build"], Fix.Run(Args("deploy-fix", "J-001", "-File", "diag.md"), s).Out);

        var j = s.Job("J-001");
        Assert.Equal((2, 1, 0, "pending"), ((int)j["round"]!, (int)j["deployFixes"]!, (int)j["deploy"]!["attempts"]!, (string?)j["reviews"]!["code"]));
        Assert.Equal("The migration fails.\nDrop the duplicate.", Files.Text(JobFile("J-001", "deploy-fix-2.md")));
    }

    [Fact]
    public void A_deploy_fix_on_the_last_pass_blocks_the_job_with_its_first_line_and_starts_no_round()
    {
        DotEnv.Get("FACTORY_MAX_PASSES").Returns("1");
        var s = FailedDeploy();
        Files.Put(Path.Combine(Work, "diag.md"), "The migration fails.  \nmore");

        Assert.Equal(["blocked"], Fix.Run(Args("deploy-fix", "J-001", "-File", "diag.md"), s).Out);

        var j = s.Job("J-001");
        Assert.Equal(("max-rounds", "the deploy still fails after 1 pass: The migration fails.", 1), ((string?)j["flag"]!["reason"], (string?)j["flag"]!["detail"], (int)j["round"]!));
    }

    /// <summary>Spec 43: deploy fixes share the job's passes and have no limit of their own.</summary>
    [Fact]
    public void A_third_deploy_fix_goes_back_to_build_while_a_pass_is_left()
    {
        var s = FailedDeploy(fixes: 2);
        s.Job("J-001")["round"] = 3;
        Files.Put(Path.Combine(Work, "diag.md"), "The migration fails.");

        Assert.Equal(["build"], Fix.Run(Args("deploy-fix", "J-001", "-File", "diag.md"), s).Out);
    }

    [Fact]
    public void DeployFix_needs_a_diagnosis_file_and_a_failed_attempt()
    {
        Assert.Equal("deploy-fix refused: diagnosis file not found: nope.md", Assert.Throws<FactoryException>(() => Fix.Run(Args("deploy-fix", "J-001", "-File", "nope.md"), FailedDeploy())).Message);
        Assert.Equal("deploy-fix refused: diagnosis file not found: ", Assert.Throws<FactoryException>(() => Fix.Run(Args("deploy-fix", "J-001"), FailedDeploy())).Message);
        Assert.Equal("deploy-fix refused: J-001 has no failed deploy attempt",
            Assert.Throws<FactoryException>(() => Fix.Run(Args("deploy-fix", "J-001", "-File", "x"), InDeploy(new JsonObject { ["status"] = "up" }))).Message);
    }

    [Fact]
    public void Block_parks_the_job_flagged_environment_with_the_reason()
    {
        var s = FailedDeploy();
        var block = new BlockCommand(DotEnv, Clock);

        Assert.Equal(["blocked"], block.Run(Args("block", "J-001", "-Detail", "the region is out of B1ms capacity"), s).Out);
        Assert.Equal(("environment", "the region is out of B1ms capacity"), ((string?)s.Job("J-001")["flag"]!["reason"], (string?)s.Job("J-001")["flag"]!["detail"]));

        Assert.Equal("usage: block <id> -Detail <one line>", Assert.Throws<FactoryException>(() => block.Run(Args("block", "J-001"), FailedDeploy())).Message);
        Assert.Equal("block refused: J-001 has no failed deploy attempt", Assert.Throws<FactoryException>(() => block.Run(Args("block", "J-001", "-Detail", "x"), InDeploy())).Message);
    }

    [Fact]
    public void Block_with_deploys_off_lands_in_ready()
    {
        DotEnv.Get("FACTORY_DEPLOYS").Returns((string?)null);
        Assert.Equal(["ready"], new BlockCommand(DotEnv, Clock).Run(Args("block", "J-001", "-Detail", "x"), FailedDeploy()).Out);
    }

    // --- redeploy ---------------------------------------------------------------------------------

    [Fact]
    public void Redeploy_queues_the_job_to_resume_at_deploy_with_a_fresh_attempt_budget()
    {
        var job = Jobs.New("J-001", "blocked").With("round", 2).With("deployFixes", 1)
            .With("flag", new JsonObject { ["reason"] = "environment", ["detail"] = "quota" })
            .With("deploy", new JsonObject { ["status"] = "failed", ["attempts"] = 5 })
            .With("history", new JsonArray(new JsonObject { ["from"] = "deploy", ["to"] = "blocked" }));
        var s = FakeSession.With(job);

        Assert.Empty(new RedeployCommand(Clock).Run(Args("redeploy", "J-001"), s).Out);

        var j = s.Job("J-001");
        Assert.Equal(("approved", "deploy", 0, 2, 1, Now, null), ((string?)j["stage"], (string?)j["resume"], (int)j["deploy"]!["attempts"]!, (int)j["round"]!, (int)j["deployFixes"]!, (string?)j["approvedAt"], j["flag"]));
        Assert.Equal("human", (string?)s.Events.Single()["by"]);
    }

    [Fact]
    public void Redeploy_takes_a_job_blocked_from_sre_back_to_deploy()
    {
        var job = Jobs.New("J-001", "blocked").With("flag", new JsonObject { ["reason"] = "environment", ["detail"] = "restore failed" })
            .With("deploy", new JsonObject { ["status"] = "up", ["attempts"] = 1 })
            .With("history", new JsonArray(new JsonObject { ["from"] = "sre", ["to"] = "blocked" }));
        var s = FakeSession.With(job);

        new RedeployCommand(Clock).Run(Args("redeploy", "J-001"), s);

        Assert.Equal(("approved", "deploy"), ((string?)s.Job("J-001")["stage"], (string?)s.Job("J-001")["resume"]));
    }

    [Fact]
    public void Redeploy_of_a_job_with_no_deploy_record_and_a_refusal()
    {
        var s = FakeSession.With(Jobs.New("J-001", "ready").With("flag", new JsonObject { ["reason"] = "github-permission" }));
        new RedeployCommand(Clock).Run(Args("redeploy", "J-001"), s);
        Assert.Null(s.Job("J-001")["deploy"]);

        Assert.Throws<FactoryException>(() => new RedeployCommand(Clock).Run(Args("redeploy", "J-001"), FakeSession.With(Jobs.New("J-001", "approved"))));
    }

    // --- deploy: a half-made preview (spec 45) -------------------------------------------------------

    private const string Orphan = "/subscriptions/s/resourceGroups/rg-todo-j001/providers/Microsoft.App/containerApps/ca-todo-j001-api";

    private static string LeftBehind(string id = Orphan) =>
        $"## GitHub\n│ Error: a resource with the ID \"{id}\" already exists - to be managed via Terraform this resource needs to be imported into the State.";

    private static JsonObject FailedOnce() => new() { ["env"] = "j001", ["status"] = "failed", ["attempts"] = 1, ["sha"] = "sha-1", ["appliedAt"] = null };

    [Fact]
    public void A_half_made_preview_is_taken_down_and_deployed_again_in_the_same_call()
    {
        // J-070. The factory's code is unproven here, which without the teardown would have started a canary.
        LastPass("i", "t", "old");
        var s = InDeploy(FailedOnce());
        _deploy.Attempt(default!, default!, default, default).ReturnsForAnyArgs(Failed(LeftBehind()), Passed());
        string? during = null;
        _deploy.Destroy(default!, default!).ReturnsForAnyArgs(_ => { during = s.Saved; return null; });

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Contains("\"status\":\"destroying\"", during);
        var j = s.Job("J-001");
        Assert.Equal(("sre", "up", 3, 1), ((string?)j["stage"], (string?)j["deploy"]!["status"], (int)j["deploy"]!["attempts"]!, (int?)j["deploy"]!["teardownRound"]));
        Assert.Equal(["deploy", "note", "destroy", "deploy", "stage"], s.Kinds);
        Assert.Equal($"taking the half-made preview down before the next attempt: {Orphan} was left behind", (string?)s.Events[1]["detail"]);
        Assert.Contains(Orphan, Files.Text(JobFile("J-001", "deploy-2.log")));
        _deploy.Received(1).Destroy(s, Arg.Any<Job>());
        _canaryRun.DidNotReceiveWithAnyArgs().ForJob(default!, default!, default!);
    }

    [Theory]
    [InlineData("another error")]
    [InlineData("another group")]
    [InlineData("was up")]
    [InlineData("same round")]
    [InlineData("fifth attempt")]
    public void Nothing_is_taken_down_when_one_condition_fails(string which)
    {
        var d = FailedOnce();
        if (which == "was up") d["appliedAt"] = "2026-11-10T11:00:00.000Z";
        if (which == "same round") d["teardownRound"] = 1;
        if (which == "fifth attempt") d["attempts"] = 4;
        var s = InDeploy(d);
        Attempt(Failed(which switch
        {
            "another error" => "Error: flags: ERROR: The specified entity already exists.",
            "another group" => LeftBehind("/subscriptions/s/resourceGroups/rg-factory-platform/providers/x/y"),
            _ => LeftBehind(),
        }));

        Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        _deploy.DidNotReceiveWithAnyArgs().Destroy(default!, default!);
        _deploy.ReceivedWithAnyArgs(1).Attempt(default!, default!, default, default);
        Assert.Equal("failed", (string?)s.Job("J-001")["deploy"]!["status"]);
    }

    [Fact]
    public void A_new_round_may_take_a_half_made_preview_down_again()
    {
        var d = FailedOnce();
        d["teardownRound"] = 1;
        var s = InDeploy(d);
        s.Job("J-001")["round"] = 2;
        _deploy.Attempt(default!, default!, default, default).ReturnsForAnyArgs(Failed(LeftBehind()), Passed());

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal(("up", 2), ((string?)s.Job("J-001")["deploy"]!["status"], (int?)s.Job("J-001")["deploy"]!["teardownRound"]));
    }

    [Fact]
    public void A_preview_that_was_up_and_was_taken_down_since_is_recovered()
    {
        var d = FailedOnce();
        d["status"] = "up";
        d["appliedAt"] = "2026-11-10T11:00:00.000Z";
        var s = InDeploy(d);
        new DestroyCommand(_deploy, Clock).Run(Args("destroy", "J-001"), s);
        _deploy.Attempt(default!, default!, default, default).ReturnsForAnyArgs(Failed(LeftBehind()), Passed());

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Equal("up", (string?)s.Job("J-001")["deploy"]!["status"]);
        _deploy.Received(2).Destroy(s, Arg.Any<Job>());
    }

    [Fact]
    public void A_teardown_that_fails_leaves_the_attempt_failed_as_any_other()
    {
        var s = InDeploy(FailedOnce());
        Attempt(Failed(LeftBehind()));
        _deploy.Destroy(default!, default!).ReturnsForAnyArgs("destroy.yml ended failure: Error: rg");

        var e = Assert.Throws<FactoryException>(() => Deploy.Run(Args("deploy", "J-001"), s));

        Assert.StartsWith("deploy attempt 2 failed: Error: a resource with the ID", e.Message);
        var d = s.Job("J-001")["deploy"]!;
        Assert.Equal(("failed", 2, 1), ((string?)d["status"], (int)d["attempts"]!, (int)d["destroyFailures"]!));
        _deploy.ReceivedWithAnyArgs(1).Attempt(default!, default!, default, default);
    }

    [Fact]
    public void A_deploy_that_died_in_its_own_teardown_finishes_it_without_waiting()
    {
        var d = FailedOnce();
        d["status"] = "destroying";
        d["destroyStartedAt"] = Now;
        d["teardownRound"] = 1;
        var s = InDeploy(d);
        Attempt(Passed());

        Deploy.Run(Args("deploy", "J-001"), s);

        Assert.Empty(_pause.Sleeps);
        _deploy.Received(1).Destroy(s, Arg.Any<Job>());
        Assert.Equal(("up", 2), ((string?)s.Job("J-001")["deploy"]!["status"], (int)s.Job("J-001")["deploy"]!["attempts"]!));
    }

    // --- destroy ----------------------------------------------------------------------------------

    [Fact]
    public void Destroy_records_down_and_clears_the_urls_and_any_last_failure()
    {
        var s = FakeSession.With(Jobs.New("J-001", "done").With("deploy", new JsonObject
        {
            ["status"] = "failed", ["urls"] = Urls.DeepClone(), ["appliedAt"] = "t0", ["destroyStartedAt"] = "x", ["destroyError"] = "old", ["destroyFailures"] = 2,
        }));
        string? during = null;
        _deploy.Destroy(default!, default!).ReturnsForAnyArgs(_ => { during = s.Saved; return null; });

        Assert.Equal(["down"], new DestroyCommand(_deploy, Clock).Run(Args("destroy", "J-001"), s).Out);

        Assert.Contains("\"status\":\"destroying\"", during);
        Assert.Equal("""{"status":"down","urls":null,"appliedAt":null,"destroyStartedAt":"2026-11-10T12:00:00.000Z","destroyError":null,"destroyFailures":0}""", s.Job("J-001")["deploy"]!.ToJsonString());
        Assert.Equal(("destroy", "down"), ((string?)s.Events.Single()["kind"], (string?)s.Events.Single()["detail"]));
        Assert.Equal("done", (string?)s.Job("J-001")["stage"]);
    }

    [Theory]
    [InlineData("up", "up")]
    [InlineData("destroying", "failed")]
    public void A_failed_destroy_puts_the_status_back_counts_it_and_keeps_its_error(string status, string after)
    {
        var s = FakeSession.With(Jobs.New("J-001", "discarded").With("deploy", new JsonObject { ["status"] = status }));
        _deploy.Destroy(default!, default!).ReturnsForAnyArgs("destroy.yml ended failure: Error: rg");

        Assert.Equal("destroy failed: destroy.yml ended failure: Error: rg", Assert.Throws<FactoryException>(() => new DestroyCommand(_deploy, Clock).Run(Args("destroy", "J-001"), s)).Message);

        var d = s.Job("J-001")["deploy"]!;
        Assert.Equal((after, "destroy.yml ended failure: Error: rg", 1), ((string?)d["status"], (string?)d["destroyError"], (int)d["destroyFailures"]!));
        Assert.Equal("failed: destroy.yml ended failure: Error: rg", (string?)s.Events.Single()["detail"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("down")]
    public void Destroy_is_a_no_op_without_a_preview(string? status)
    {
        var s = FakeSession.With(Jobs.New("J-001", "done").With("deploy", status is null ? null : new JsonObject { ["status"] = status }));
        Assert.Equal(["no preview for J-001"], new DestroyCommand(_deploy, Clock).Run(Args("destroy", "J-001"), s).Out);
        Assert.Equal(0, s.Saves);
        _deploy.DidNotReceiveWithAnyArgs().Destroy(default!, default!);
    }

    // --- sweep ------------------------------------------------------------------------------------

    private SweepCommand Sweeper => new(DotEnv, Paths, Files, _launcher, Clock, Options.Create(_o));

    [Fact]
    public void Sweep_starts_a_destroy_for_each_finished_job_whose_preview_is_not_down()
    {
        var s = FakeSession.With(
            Jobs.New("J-001", "done").With("deploy", new JsonObject { ["status"] = "up" }),
            Jobs.New("J-002", "discarded").With("deploy", new JsonObject { ["status"] = "failed", ["destroyFailures"] = 5 }),
            Jobs.New("J-003", "discarded").With("deploy", new JsonObject { ["status"] = "down" }),
            Jobs.New("J-004", "approve").With("deploy", new JsonObject { ["status"] = "up" }),
            Jobs.New("J-005", "done"),
            Jobs.New("J-006", "done").With("deploy", new JsonObject { ["status"] = "destroying", ["destroyStartedAt"] = "2026-11-10T11:30:00.000Z" }));

        Assert.Equal(["J-001"], Sweeper.Run(Args("sweep"), s).Out);

        _launcher.Received(1).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "destroy", "J-001" })));
        _launcher.ReceivedWithAnyArgs(1).StartDetached(default!);
    }

    [Fact]
    public void Sweep_takes_down_a_waiting_jobs_preview_once_its_24_hours_are_over()
    {
        JsonObject Up(string at) => new() { ["status"] = "up", ["destroyAt"] = at };
        var s = FakeSession.With(
            Jobs.New("J-001", "ready").With("deploy", Up("2026-11-10T11:59:59Z")),
            Jobs.New("J-002", "ready").With("deploy", Up("2026-11-10T12:00:01Z")),
            Jobs.New("J-003", "blocked").With("deploy", Up("2026-11-10T11:59:59Z")),
            Jobs.New("J-004", "approve").With("deploy", Up("2026-11-10T11:59:59Z")));

        Assert.Equal(["J-001", "J-003"], Sweeper.Run(Args("sweep"), s).Out);
    }

    [Fact]
    public void Sweep_retries_a_failed_canary_teardown_and_does_nothing_with_deploys_off()
    {
        Files.Put(Path.Combine(Home, "canary.json"), """{"status":"pass","teardown":{"status":"failed","startedAt":"x","failures":1}}""");

        Assert.Equal(["canary"], Sweeper.Run(Args("sweep"), FakeSession.With()).Out);
        _launcher.Received(1).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "canary-destroy" })));

        Files.Put(Path.Combine(Home, "canary.json"), """{"status":"pass","teardown":{"status":"down"}}""");
        Assert.Empty(Sweeper.Run(Args("sweep"), FakeSession.With()).Out);

        DotEnv.Get("FACTORY_DEPLOYS").Returns((string?)null);
        Files.Put(Path.Combine(Home, "canary.json"), """{"teardown":{"status":"failed"}}""");
        Assert.Empty(Sweeper.Run(Args("sweep"), FakeSession.With(Jobs.New("J-001", "done").With("deploy", new JsonObject { ["status"] = "up" }))).Out);
        _launcher.ReceivedWithAnyArgs(1).StartDetached(default!);
    }

    // --- qa-login ---------------------------------------------------------------------------------

    [Fact]
    public void QaLogin_reads_the_QA_user_and_password_from_the_previews_outputs()
    {
        var s = FakeSession.With(Jobs.New("J-001", "approve", target: "o/todo").With("deploy", new JsonObject { ["status"] = "up" }));
        _state.Outputs("o/todo", "j001", Arg.Is<IReadOnlyCollection<string>>(c => c.SequenceEqual(new[] { "qa_password" })))
            .Returns(new Dictionary<string, string?> { ["qa_user"] = "qa@x.test", ["qa_password"] = "pw" });

        Assert.Equal(["user: qa@x.test", "password: pw"], new QaLoginCommand(_state).Run(Args("qa-login", "J-001"), s).Out);
    }

    [Fact]
    public void QaLogin_works_on_a_preview_whose_deploy_failed()
    {
        _state.Outputs("o/r", "j001", Arg.Any<IReadOnlyList<string>>()).Returns(new Dictionary<string, string?> { ["qa_user"] = "qa@x.test", ["qa_password"] = "pw" });
        var s = FakeSession.With(Jobs.New("J-001", "blocked").With("deploy", new JsonObject { ["status"] = "failed" }));

        Assert.Equal(["user: qa@x.test", "password: pw"], new QaLoginCommand(_state).Run(Args("qa-login", "J-001"), s).Out);
    }

    [Fact]
    public void QaLogin_refuses_without_a_live_preview_its_state_or_a_QA_user()
    {
        var sut = new QaLoginCommand(_state);
        Assert.Equal("qa-login refused: J-001 has no live preview",
            Assert.Throws<FactoryException>(() => sut.Run(Args("qa-login", "J-001"), FakeSession.With(Jobs.New("J-001", "ready")))).Message);
        var s = FakeSession.With(Jobs.New("J-001", "ready", target: "o/todo").With("deploy", new JsonObject { ["status"] = "up" }));
        _state.Outputs(default!, default!, default!).ReturnsForAnyArgs((IReadOnlyDictionary<string, string?>?)null);
        Assert.Equal("qa-login refused: the preview has no QA user (no auth add-on)", Assert.Throws<FactoryException>(() => sut.Run(Args("qa-login", "J-001"), s)).Message);

        _state.Outputs(default!, default!, default!).ReturnsForAnyArgs(new Dictionary<string, string?> { ["api_url"] = "x" });
        Assert.Throws<FactoryException>(() => sut.Run(Args("qa-login", "J-001"), s));
    }

    // --- canary -----------------------------------------------------------------------------------

    [Fact]
    public void Canary_and_canary_destroy_run_the_canary_service_with_their_switches()
    {
        var canary = Substitute.For<ICanaryService>();
        var s = FakeSession.With();
        canary.Run(s, true, true).Returns("canary: pass (https://api)");
        canary.Teardown(s).Returns(["down"]);

        Assert.Equal(["canary: pass (https://api)"], new CanaryCommand(canary).Run(Args("canary", "-Force", "-Full"), s).Out);
        Assert.Equal(["down"], new CanaryDestroyCommand(canary).Run(Args("canary-destroy"), s).Out);
        Assert.Equal(["canary", "canary-destroy"], [new CanaryCommand(canary).Name, new CanaryDestroyCommand(canary).Name]);

        canary.Retry().Returns("canary: retry queued");
        Assert.Equal(["canary: retry queued"], new CanaryCommand(canary).Run(Args("canary", "-Retry"), s).Out);
        canary.DidNotReceive().Run(s, false, false);

        // The due chip's read must never start a canary (GET /api/canary calls it every minute).
        canary.ClearReceivedCalls();
        canary.Due().Returns(new System.Text.Json.Nodes.JsonObject { ["due"] = false });
        Assert.Equal(["""{"due":false}"""], new CanaryCommand(canary).Run(Args("canary", "-Due"), s).Out);
        canary.DidNotReceiveWithAnyArgs().Run(default!, default, default);
    }
}
