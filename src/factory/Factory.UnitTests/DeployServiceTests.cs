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

/// <summary>deploy.ps1's attempt, destroy, GitHub preparation, run polling and both smokes, ported to <see cref="DeployService"/>.</summary>
public class DeployServiceTests : CommandTestBase
{
    private readonly FakeActions _gh = new();
    private readonly IPreviewState _state = Substitute.For<IPreviewState>();
    private readonly IToolRunner _tools = Substitute.For<IToolRunner>();
    private readonly IHttpProbe _probe = Substitute.For<IHttpProbe>();
    private readonly FakeGit _git = new FakeGit().On("rev-parse HEAD", 0, "sha-1");
    private readonly FakePause _pause;
    private readonly DeployOptions _o = new();
    private readonly IPlatform _platform = Substitute.For<IPlatform>();
    private readonly ITelemetryProof _telemetry = Substitute.For<ITelemetryProof>();
    private readonly IFlagRegister _flags = Substitute.For<IFlagRegister>();
    private readonly Dictionary<string, string?> _outs = new()
    {
        ["react_url"] = "https://web", ["api_url"] = "https://api", ["qa_user"] = "qa@x.test", ["qa_password"] = "pw-1",
    };

    public DeployServiceTests()
    {
        _pause = new FakePause(Clock);
        _platform.Configured.Returns(true);
        _platform.Status().Returns("awake");
        foreach (var (k, v) in new[] { ("AZURE_GH_CLIENT_ID", "gh-app"), ("AZURE_TENANT_ID", "tenant"), ("AZURE_SUBSCRIPTION_ID", "sub"),
            ("TF_STATE_ACCOUNT", "sttf"), ("AZURE_APPLY_CLIENT_ID", "apply"), ("TF_PLATFORM", "{ id = 1 }"), ("TF_DEPLOYER_OBJECT_ID", "dep") })
            DotEnv.Get(k).Returns(v);
        _tools.Az(default!).ReturnsForAnyArgs(new ToolResult(0, "[]"));
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(0, "step: signed in: Sign out is showing\nstep: /api/me answered 200"));
        _state.Outputs(default!, default!, default!).ReturnsForAnyArgs(_outs);
        _probe.Get(default!, default).ReturnsForAnyArgs(new ProbeResult(200, "Healthy", "Kestrel"));
        _o.SigninRetrySeconds = "30";
        _telemetry.Prove(default!, default, default!, default!).ReturnsForAnyArgs(c => { c.ArgAt<List<string>?>(3)?.Add("pass in 30s"); return TelemetryOutcome.Pass; });
        _flags.Register(default!, default!).ReturnsForAnyArgs(c => { c.ArgAt<List<string>?>(1)?.Add("flags: skipped: no flags.json"); return FlagRegisterOutcome.Skipped("no flags.json"); });
    }

    private DeployService Sut => new(_gh.GitHub, _state, _tools, _probe, _git, Files, Paths, DotEnv, _pause, _platform, _telemetry, _flags, Clock,
        Options.Create(_o), Options.Create(new FactoryOptions { TempPath = Path.Combine(Path.GetTempPath(), "deploy-tmp") }));

    private static (FakeSession Session, Job Job) InDeploy(int attempts = 1)
    {
        var s = FakeSession.With(Jobs.New("J-001", "deploy", target: "o/todo"));
        var j = s.Board.Job("J-001");
        Preview.Record(j)["attempts"] = attempts;
        j.Node["deploy"]!["status"] = "applying";
        return (s, j);
    }

    // --- the attempt ------------------------------------------------------------------------------

    [Fact]
    public void A_passing_attempt_pushes_prepares_applies_and_smoke_tests_then_leaves_its_evidence()
    {
        var (s, j) = InDeploy(attempts: 2);

        var r = Sut.Attempt(s, j, resume: false, since: null);

        Assert.True(r.Ok, r.Log);
        Assert.Equal(("sha-1", "https://gh/runs/100", "2026-11-11T12:00:00Z"), (r.Sha, r.Run, r.DestroyAt));
        Assert.Equal("""{"frontend":"https://web","api":"https://api","health":"https://web/api/health"}""", r.Urls!.ToJsonString());
        Assert.Equal(1, s.Unlocks);
        Assert.Equal((Path.Combine(Work, "jobs", "J-001"), "-c auth push -q -f origin factory/J-001:factory/J-001"), _git.Calls[0]);
        _state.Received(1).Outputs("o/todo", "j001", Arg.Is<IReadOnlyCollection<string>>(c => c.SequenceEqual(new[] { "qa_password" })));
        Assert.Contains("https://web/api/health answered 200 in 0s, server: Kestrel Healthy", Files.Text(JobFile("J-001", "smoke-2.log")));
        var signin = Files.Text(JobFile("J-001", "signin/smoke-2.log"))!;
        Assert.Contains("Sign out is showing", signin);
        Assert.DoesNotContain("pw-1", signin);
        Assert.Equal("""{"environment":"j001"}""", _gh.Runs.Single()["inputs"]!.ToJsonString());
    }

    [Fact]
    public void A_failed_push_is_the_whole_log_and_nothing_else_runs()
    {
        var (s, j) = InDeploy();
        _git.On("push", 1, "rejected");

        var r = Sut.Attempt(s, j, false, null);

        Assert.Equal(new Cli.Abstractions.DeployAttempt(false, null, null, null, null, "## Push\nError: push failed: rejected"), r);
        Assert.Equal(0, s.Unlocks);
        Assert.Empty(_gh.Requests);
    }

    [Fact]
    public void A_failed_run_logs_GitHubs_failed_jobs_and_keeps_when_it_expires()
    {
        var (s, j) = InDeploy();
        _gh.Conclusion = "failure";

        var r = Sut.Attempt(s, j, false, null);

        Assert.False(r.Ok);
        Assert.Equal("## GitHub\nrun https://gh/runs/100: failure\n--- job deploy\nError: boom", r.Log);
        // Failed, its resources may still be there, so sweep must know when to take them down.
        Assert.Equal("2026-11-11T12:00:00Z", r.DestroyAt);
        _probe.DidNotReceiveWithAnyArgs().Get(default!, default);
    }

    // --- step 6a: flags (spec 28) ---------------------------------------------------------------

    [Fact]
    public void Flags_are_registered_in_the_clone_after_the_outputs_and_before_the_smoke_and_leave_their_lines()
    {
        var (s, j) = InDeploy(attempts: 2);

        var r = Sut.Attempt(s, j, false, null);

        Assert.True(r.Ok, r.Log);
        Assert.Null(r.Note);
        Received.InOrder(() =>
        {
            _state.Outputs(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>());
            _flags.Register(Path.Combine(Work, "jobs", "J-001"), Arg.Any<List<string>>());
            _probe.Get("https://web/api/health", Arg.Any<TimeSpan>());
        });
        Assert.Equal("flags: skipped: no flags.json" + Environment.NewLine, Files.Text(JobFile("J-001", "flags-2.log")));
    }

    [Fact]
    public void Flags_with_no_store_pass_the_attempt_and_carry_the_note()
    {
        var (s, j) = InDeploy();
        _flags.Register(default!, default!).ReturnsForAnyArgs(FlagRegisterOutcome.Skipped("no flags_table in IaC/envs/ephemeral.tfvars", "flags register skipped: no flag store"));

        var r = Sut.Attempt(s, j, false, null);

        Assert.True(r.Ok, r.Log);
        Assert.Equal("flags register skipped: no flag store", r.Note);
    }

    [Fact]
    public void A_failed_registration_ends_the_log_with_a_flags_section_and_nothing_is_smoked()
    {
        var (s, j) = InDeploy();
        _flags.Register(default!, default!).ReturnsForAnyArgs(c =>
        {
            c.ArgAt<List<string>>(1).Add("flags: added preview/tags-page = true");
            return FlagRegisterOutcome.Failed("az storage entity insert dev/tags-page failed: ERROR: denied");
        });

        var r = Sut.Attempt(s, j, false, null);

        Assert.False(r.Ok);
        Assert.Equal("## Flags\nError: flags: az storage entity insert dev/tags-page failed: ERROR: denied\nflags: added preview/tags-page = true", r.Log);
        _probe.DidNotReceiveWithAnyArgs().Get(default!, default);
        Assert.Null(Files.Text(JobFile("J-001", "flags-1.log")));
    }

    [Fact]
    public void The_front_end_is_smoked_as_a_browser_navigation_and_each_request_gets_90_seconds()
    {
        var (s, j) = InDeploy();

        Sut.Attempt(s, j, false, null);

        // F1 (template B): the API answers / with the UI only for an HTML navigation, and its first request takes 35-45 s.
        _probe.Received(1).Get("https://web", TimeSpan.FromSeconds(90), "text/html");
        _probe.Received(1).Get("https://web/api/health", TimeSpan.FromSeconds(90), null);
    }

    [Fact]
    public void A_failed_smoke_skips_the_sign_in_and_ends_the_log_with_each_url()
    {
        var (s, j) = InDeploy();
        _o.SmokeSeconds = "0";
        _probe.Get("https://web/api/health", Arg.Any<TimeSpan>()).Returns(new ProbeResult(503, "Unhealthy", "envoy"));

        var r = Sut.Attempt(s, j, false, null);

        Assert.Equal("## Smoke\nError: smoke: https://web/api/health answered 503\nhttps://web/api/health answered 503 in 0s, server: envoy Unhealthy\nhttps://web answered 200 in 0s, server: Kestrel Healthy", r.Log);
        _tools.DidNotReceiveWithAnyArgs().Signin(default!, default!);
        Assert.Null(Files.Text(JobFile("J-001", "smoke-1.log")));
    }

    [Fact]
    public void A_failed_sign_in_ends_the_log_with_its_steps_never_the_password()
    {
        var (s, j) = InDeploy();
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(1, "step: opened\nurl: https://login?pw-1\nerror: AADSTS500011: no api"));

        var r = Sut.Attempt(s, j, false, null);

        Assert.Equal("## Sign-in smoke\nError: sign-in smoke: AADSTS500011: no api\nstep: opened\nurl: https://login?***\nerror: AADSTS500011: no api", r.Log);
        Assert.NotNull(Files.Text(JobFile("J-001", "smoke-1.log")));
    }

    [Fact]
    public void Step_7b_proves_telemetry_after_the_sign_in_and_a_pass_leaves_its_lines()
    {
        var (s, j) = InDeploy(attempts: 2);

        Assert.True(Sut.Attempt(s, j, false, null).Ok);

        Received.InOrder(() =>
        {
            _tools.Signin(Arg.Any<IReadOnlyList<string>>(), Arg.Any<string>());
            _telemetry.Prove(Arg.Is<IReadOnlyDictionary<string, string?>>(o => o["qa_user"] == "qa@x.test"),
                Arg.Is<JsonObject?>(u => (string?)u!["frontend"] == "https://web"), JobFile("J-001", "telemetry"), Arg.Any<List<string>>());
        });
        Assert.Equal("pass in 30s" + Environment.NewLine, Files.Text(JobFile("J-001", "telemetry-2.log")));
    }

    [Fact]
    public void A_telemetry_skip_passes_the_attempt_and_says_why_in_its_log()
    {
        var (s, j) = InDeploy();
        _telemetry.Prove(default!, default, default!, default!).ReturnsForAnyArgs(c =>
        {
            c.ArgAt<List<string>>(3).Add("skipped: no trace_page_path");
            return TelemetryOutcome.Skipped("no trace_page_path");
        });

        var r = Sut.Attempt(s, j, false, null);
        Assert.True(r.Ok);
        // Spec 27: the outcome goes back to deploy, which keeps a skipped job out of the SRE stage.
        Assert.Equal(TelemetryOutcome.Skipped("no trace_page_path"), r.Telemetry);
        Assert.Equal("skipped: no trace_page_path" + Environment.NewLine, Files.Text(JobFile("J-001", "telemetry-1.log")));
    }

    [Fact]
    public void A_telemetry_miss_fails_the_attempt_and_ends_the_log_with_its_section()
    {
        var (s, j) = InDeploy();
        _telemetry.Prove(default!, default, default!, default!).ReturnsForAnyArgs(c =>
        {
            c.ArgAt<List<string>>(3).AddRange(["app: app-1", "poll 1: no request yet", "miss after 0s"]);
            return TelemetryOutcome.Miss("no request reached Application Insights app-1 in 0s");
        });

        var r = Sut.Attempt(s, j, false, null);

        Assert.False(r.Ok);
        Assert.Equal("## Telemetry\nError: telemetry: no request reached Application Insights app-1 in 0s\napp: app-1\npoll 1: no request yet\nmiss after 0s", r.Log);
        Assert.Null(Files.Text(JobFile("J-001", "telemetry-1.log")));
    }

    [Fact]
    public void A_failed_sign_in_never_reaches_the_telemetry_proof()
    {
        var (s, j) = InDeploy();
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(1, "error: AADSTS500011: no api"));

        Assert.False(Sut.Attempt(s, j, false, null).Ok);

        _telemetry.DidNotReceiveWithAnyArgs().Prove(default!, default, default!, default!);
    }

    [Fact]
    public void A_step_that_throws_is_a_Factory_error()
    {
        var (s, j) = InDeploy();
        _gh.Override = (m, p) => p.Contains("/dispatches", StringComparison.Ordinal) ? new GitHubResponse(422, new JsonObject { ["message"] = "No ref" }, null) : null;

        Assert.Equal("## Factory\nError: cannot dispatch deploy.yml: GitHub 422: No ref", Sut.Attempt(s, j, false, null).Log);

        _gh.Override = (m, p) => p.EndsWith("/environments/preview", StringComparison.Ordinal) ? new GitHubResponse(403, new JsonObject { ["message"] = "denied" }, "environments=write") : null;
        var r = Sut.Attempt(s, j, false, null);
        Assert.Equal($"## Factory\nError: cannot create the preview environment: GitHub 403: denied; {GitHubErrors.AppNeeds("environments=write")}", r.Log);
        Assert.Null(r.DestroyAt);
    }

    [Fact]
    public void A_run_that_passes_but_leaves_no_state_is_a_Factory_error()
    {
        var (s, j) = InDeploy();
        _state.Outputs(default!, default!, default!).ReturnsForAnyArgs((IReadOnlyDictionary<string, string?>?)null);

        Assert.Equal("## Factory\nError: deploy.yml passed, but j001 has no Terraform state", Sut.Attempt(s, j, false, null).Log);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Since_goes_out_only_when_the_branchs_deploy_yml_declares_it(bool declared, bool sent)
    {
        var (s, j) = InDeploy();
        Files.Put(Path.Combine(Work, "jobs", "J-001", ".github", "workflows", "deploy.yml"),
            "on:\n  workflow_dispatch:\n    inputs:\n      environment:\n" + (declared ? "      since:\n" : ""));

        Sut.Attempt(s, j, false, "sha-0");

        Assert.Equal(sent, _gh.Runs.Single()["inputs"]!.AsObject().ContainsKey("since"));
    }

    // --- the run ----------------------------------------------------------------------------------

    [Fact]
    public void DeployRun_dispatches_then_polls_the_new_run_until_it_completes()
    {
        _gh.AddRun(5, "old", "completed", "success");
        _gh.Looks = 2;
        _o.PollSeconds = "15";

        var run = Sut.DeployRun("o/todo", "j001", "factory/J-001", "sha-1");

        Assert.Equal((6L, "completed"), ((long)run["id"]!, (string?)run["status"]));
        Assert.Equal("""{"ref":"factory/J-001","inputs":{"environment":"j001"}}""", _gh.To("/dispatches").Single().Body!.ToJsonString());
        Assert.Equal("/repos/o/todo/actions/runs?branch=factory%2FJ-001&event=workflow_dispatch", _gh.Requests[0].Path);
        Assert.All(_pause.Sleeps, t => Assert.Equal(TimeSpan.FromSeconds(15), t));
    }

    [Fact]
    public void DeployRun_hands_each_run_it_sees_to_the_progress_callback_the_completed_one_last()
    {
        _gh.AddRun(5, "old", "completed", "success");
        _gh.Looks = 2;
        var seen = new List<string?>();

        Sut.DeployRun("o/todo", "j000", "main", progress: r => seen.Add((string?)r["status"]));

        Assert.NotEmpty(seen);
        Assert.Equal("completed", seen[^1]);
    }

    [Fact]
    public void A_runs_list_that_fails_before_the_dispatch_fails_the_run_and_dispatches_nothing()
    {
        // Canary 45: the list answered no runs, so an old successful run was taken for the one just dispatched.
        _gh.AddRun(5, "old", "completed", "success");
        _gh.Override = (method, path) => method == "GET" && path.Contains("/actions/runs?", StringComparison.Ordinal)
            ? new GitHubResponse(502, new JsonObject { ["message"] = "Bad Gateway" }, null) : null;

        var e = Assert.Throws<FactoryException>(() => Sut.DeployRun("o/todo", "j000", "main"));

        Assert.StartsWith("cannot list deploy.yml runs: ", e.Message, StringComparison.Ordinal);
        Assert.Empty(_gh.To("/dispatches"));
    }

    [Fact]
    public void DeployRun_waits_on_a_run_of_the_head_that_is_still_going_and_dispatches_none()
    {
        // J-019: each retry of a deploy whose process died dispatched another run and spent an attempt.
        var going = _gh.AddRun(7, "sha-1", "in_progress");
        _gh.AddRun(6, "sha-1", "completed", "failure");
        _pause.Meanwhile = () => { going["status"] = "completed"; going["conclusion"] = "success"; };

        var run = Sut.DeployRun("o/todo", "j001", "factory/J-001", "sha-1");

        Assert.Equal(7L, (long)run["id"]!);
        Assert.Empty(_gh.To("/dispatches"));
    }

    [Fact]
    public void A_resumed_DeployRun_takes_the_newest_run_of_the_head_even_when_it_has_finished()
    {
        // J-023: the run succeeded 7 minutes after the shell waiting on it died; resuming dispatched a second, needless one.
        _gh.AddRun(8, "sha-1", "completed", "success");
        _gh.AddRun(9, "sha-1", "completed", "failure");
        _gh.AddRun(10, "sha-2", "completed", "success");

        Assert.Equal(9L, (long)Sut.DeployRun("o/todo", "j001", "factory/J-001", "sha-1", resume: true)["id"]!);
        Assert.Empty(_gh.To("/dispatches"));
        Assert.Equal(10L + 1, (long)Sut.DeployRun("o/todo", "j001", "factory/J-001", "sha-1")["id"]!);
    }

    [Fact]
    public void DeployRun_gives_up_at_the_timeout_naming_the_run_when_there_is_one()
    {
        _o.TimeoutMinutes = "1";
        _gh.Looks = 1000;
        Assert.Equal("deploy.yml did not finish in time: https://gh/runs/100",
            Assert.Throws<FactoryException>(() => Sut.DeployRun("o/todo", "j001", "factory/J-001")).Message);

        _gh.Override = (m, p) => p.Contains("/actions/runs?", StringComparison.Ordinal) ? new GitHubResponse(200, new JsonObject(), null)
            : p.Contains("/dispatches", StringComparison.Ordinal) ? new GitHubResponse(204, null, null) : null;
        Assert.Equal("deploy.yml did not finish in time", Assert.Throws<FactoryException>(() => Sut.DeployRun("o/todo", "j001", "main")).Message);
    }

    [Fact]
    public void RunLog_has_the_failed_jobs_logs_only()
    {
        Assert.Equal("run https://gh/runs/3: failure\n--- job deploy\nError: boom", Sut.RunLog("o/todo", _gh.AddRun(3, "s", "completed", "failure")));

        _gh.Override = (m, p) => p.EndsWith("/logs", StringComparison.Ordinal) ? new GitHubResponse(200, new JsonObject { ["x"] = 1 }, null) : null;
        Assert.EndsWith("--- job deploy\n{\"x\":1}", Sut.RunLog("o/todo", _gh.AddRun(4, "s", "completed", "failure")));
    }

    // --- GitHub and Azure preparation -------------------------------------------------------------

    [Fact]
    public void PrepareGitHub_sets_the_previews_and_the_repos_variables_and_creates_the_federated_credential()
    {
        _gh.Override = (m, p) => m == "POST" && p.EndsWith("/actions/variables", StringComparison.Ordinal) ? new GitHubResponse(409, null, null) : null;

        Sut.PrepareGitHub("o/todo");

        Assert.Equal(["AZURE_CLIENT_ID=gh-app", "AZURE_TENANT_ID=tenant", "AZURE_SUBSCRIPTION_ID=sub"],
            _gh.To("/environments/preview/variables").Select(r => $"{r.Body!["name"]}={r.Body!["value"]}"));
        // The repo's: a job that calls a reusable workflow cannot name an environment.
        Assert.Equal(["TF_STATE_ACCOUNT=sttf", "AZURE_APPLY_CLIENT_ID=apply", "AZURE_TENANT_ID=tenant", "AZURE_SUBSCRIPTION_ID=sub", "TF_PLATFORM={ id = 1 }", "TF_DEPLOYER_OBJECT_ID=dep"],
            _gh.To("/actions/variables/").Select(r => $"{r.Body!["name"]}={r.Body!["value"]}"));
        Assert.All(_gh.To("/actions/variables/"), r => Assert.Equal("PATCH", r.Method));
        _tools.Received(1).Az(Arg.Is<IReadOnlyList<string>>(a => string.Join(' ', a).StartsWith("ad app federated-credential create --id gh-app --parameters @", StringComparison.Ordinal)));
        Assert.DoesNotContain(Files.Writes, w => Files.Text(w) is not null);
    }

    [Fact]
    public void The_credential_file_holds_the_repos_immutable_subject()
    {
        _gh.Oidc = JsonNode.Parse("""{"use_immutable_subject":true,"sub_claim_prefix":"repo:o@1/todo@2"}""")!;
        string? written = null;
        _tools.Az(default!).ReturnsForAnyArgs(c =>
        {
            var a = c.Arg<IReadOnlyList<string>>();
            if (a[3] == "list") return new ToolResult(0, "[]");
            written = Files.Text(a[^1][1..]);
            return new ToolResult(0, "{}");
        });

        Sut.PrepareGitHub("o/todo");

        var cred = JsonNode.Parse(written!)!;
        Assert.Equal(("preview-o-todo", "https://token.actions.githubusercontent.com", "repo:o@1/todo@2:environment:preview", "api://AzureADTokenExchange"),
            ((string?)cred["name"], (string?)cred["issuer"], (string?)cred["subject"], (string?)cred["audiences"]![0]));
    }

    [Fact]
    public void A_credential_of_that_name_with_a_stale_subject_is_updated_and_one_with_the_subject_is_left_alone()
    {
        _tools.Az(Arg.Is<IReadOnlyList<string>>(a => a[3] == "list"))
            .Returns(new ToolResult(0, """[{"name":"preview-o-todo","subject":"repo:o/old:environment:preview"}]"""));
        Sut.PrepareGitHub("o/todo");
        _tools.Received(1).Az(Arg.Is<IReadOnlyList<string>>(a => string.Join(' ', a).StartsWith("ad app federated-credential update --id gh-app --federated-credential-id preview-o-todo --parameters @", StringComparison.Ordinal)));

        _tools.ClearReceivedCalls();
        _tools.Az(Arg.Is<IReadOnlyList<string>>(a => a[3] == "list"))
            .Returns(new ToolResult(0, """[{"name":"other","subject":"repo:o/todo:environment:preview"}]"""));
        Sut.PrepareGitHub("o/todo");
        _tools.Received(1).Az(Arg.Any<IReadOnlyList<string>>());
    }

    [Fact]
    public void PrepareGitHub_refuses_each_failure_on_the_way()
    {
        string Refusal() => Assert.Throws<FactoryException>(() => Sut.PrepareGitHub("o/todo")).Message;

        _gh.Override = (m, p) => p.EndsWith("/environments/preview/variables", StringComparison.Ordinal) ? new GitHubResponse(403, new JsonObject { ["message"] = "no" }, "variables=write") : null;
        Assert.Equal($"cannot set AZURE_CLIENT_ID: GitHub 403: no; {GitHubErrors.AppNeeds("variables=write")}", Refusal());

        _gh.Override = (m, p) => p.EndsWith("/oidc/customization/sub", StringComparison.Ordinal) ? new GitHubResponse(500, new JsonObject { ["message"] = "x" }, null) : null;
        Assert.Equal("cannot read the OIDC subject format: GitHub 500: x", Refusal());

        _gh.Override = null;
        _tools.Az(Arg.Is<IReadOnlyList<string>>(a => a[3] == "list")).Returns(new ToolResult(1, "az login first"));
        Assert.Equal("az federated-credential list failed: az login first", Refusal());

        _tools.Az(Arg.Is<IReadOnlyList<string>>(a => a[3] == "list")).Returns(new ToolResult(0, "[]"));
        _tools.Az(Arg.Is<IReadOnlyList<string>>(a => a[3] == "create")).Returns(new ToolResult(1, "Insufficient privileges"));
        Assert.Equal("az federated-credential create failed: Insufficient privileges", Refusal());
        Assert.DoesNotContain(Files.Writes, w => Files.Text(w) is not null);

        DotEnv.Get("TF_PLATFORM").Returns((string?)null);
        Assert.Equal("TF_PLATFORM is not set in .env; run factory previews-env", Refusal());
    }

    [Fact]
    public void PrepareGitHub_sets_the_External_tenants_apply_identity_when_there_is_one()
    {
        DotEnv.Get("ENTRA_APPLY_CLIENT_ID").Returns("ext");

        Sut.PrepareGitHub("o/todo");

        Assert.Equal("ENTRA_APPLY_CLIENT_ID=ext", _gh.To("/actions/variables").Select(r => $"{r.Body!["name"]}={r.Body!["value"]}").Last());
    }

    // --- step 0a ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("    uses: kamabery/ai-factory/.github/workflows/preview-terraform.yml@main\n", 200, true)]
    [InlineData("    uses: kamabery/ai-factory/.github/workflows/preview-terraform.yml@main\n", 404, false)]
    [InlineData("    uses: hashicorp/setup-terraform@v3\n", 200, false)]
    [InlineData(null, 200, false)]
    public void A_target_is_migrated_when_its_branch_calls_the_locked_workflow_and_its_main_has_destroy_yml(string? yml, int status, bool migrated)
    {
        var wt = Path.Combine(Work, "jobs", "J-001");
        if (yml is not null) Files.Put(Path.Combine(wt, ".github", "workflows", "deploy.yml"), yml);
        _gh.Override = (m, p) => p == "/repos/o/todo/actions/workflows/destroy.yml" ? new GitHubResponse(status, new JsonObject(), null) : null;

        Assert.Equal(migrated ? null : "o/todo still deploys through HCP Terraform: run aspire-addon infra adopt in it and merge that to main (docs/DEPLOY.md, \"Moving a target off HCP Terraform\")",
            Sut.NotMigrated("o/todo", wt));
    }

    // --- smokes -----------------------------------------------------------------------------------

    [Fact]
    public void Smoke_retries_each_url_every_10_seconds_until_it_answers_200()
    {
        var answers = new Queue<int>([500, 500, 200, 200]);
        _probe.Get(default!, default).ReturnsForAnyArgs(_ => new ProbeResult(answers.Dequeue(), "", "-"));
        var lines = new List<string>();

        Assert.Null(Sut.Smoke(new JsonObject { ["health"] = "https://api/health", ["frontend"] = "https://web" }, lines));

        Assert.Equal([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10)], _pause.Sleeps);
        Assert.Equal(["https://api/health answered 200 in 0s, server: - ", "https://web answered 200 in 0s, server: - "], lines);
    }

    [Fact]
    public void Smoke_with_no_health_url_fails_at_once_and_an_api_only_preview_probes_health_alone()
    {
        var lines = new List<string>();
        Assert.Equal("smoke: the preview has no api_url output", Sut.Smoke(new JsonObject { ["health"] = null }, lines));
        Assert.Equal(["no api_url output"], lines);
        Assert.Equal("smoke: the preview has no api_url output", Sut.Smoke(null, lines));

        lines.Clear();
        _probe.Get(default!, default).ReturnsForAnyArgs(new ProbeResult(200, new string('x', 300), "Kestrel"));
        Assert.Null(Sut.Smoke(new JsonObject { ["health"] = "https://api/health", ["frontend"] = null }, lines));
        Assert.Equal($"https://api/health answered 200 in 0s, server: Kestrel {new string('x', 200)}", Assert.Single(lines));
    }

    [Fact]
    public void Smoke_reports_the_first_url_that_never_answered_200_and_still_checks_the_rest()
    {
        _o.SmokeSeconds = "25";
        _probe.Get("https://api/health", Arg.Any<TimeSpan>()).Returns(new ProbeResult(0, "connection refused", "-"));
        _probe.Get("https://web", Arg.Any<TimeSpan>()).Returns(new ProbeResult(500, "Backend call failure", "-"));
        var lines = new List<string>();

        Assert.Equal("smoke: https://api/health answered 0", Sut.Smoke(new JsonObject { ["health"] = "https://api/health", ["frontend"] = "https://web" }, lines));

        Assert.Equal(3, _pause.Sleeps.Count);
        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public void SigninSmoke_is_skipped_without_a_QA_user_or_a_front_end()
    {
        var urls = new JsonObject { ["frontend"] = "https://web" };
        Assert.Null(Sut.SigninSmoke(new Dictionary<string, string?> { ["qa_user"] = "u" }, urls, "shots", []));
        Assert.Null(Sut.SigninSmoke(_outs, new JsonObject { ["frontend"] = null }, "shots", []));
        Assert.Null(Sut.SigninSmoke(_outs, null, "shots", []));
        _tools.DidNotReceiveWithAnyArgs().Signin(default!, default!);
    }

    [Fact]
    public void SigninSmoke_signs_in_as_the_QA_user_with_the_password_on_stdin_only()
    {
        _o.SigninSeconds = "45";
        var lines = new List<string>();

        Assert.Null(Sut.SigninSmoke(_outs, new JsonObject { ["frontend"] = "https://web" }, "shots", lines));

        _tools.Received(1).Signin(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "--url", "https://web", "--user", "qa@x.test", "--shots", "shots", "--seconds", "45" })), "pw-1");
        Assert.Contains("shots", Files.Directories);
        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public void SigninSmoke_rides_out_Entras_replication_of_a_new_app()
    {
        // J-025: the smoke failed on AADSTS9002326 and passed about 90 s later.
        var tries = 0;
        _tools.Signin(default!, default!).ReturnsForAnyArgs(_ => ++tries < 3
            ? new ToolResult(1, "error: AADSTS9002326: Cross-origin token redemption")
            : new ToolResult(0, "step: signed in"));
        var lines = new List<string>();

        Assert.Null(Sut.SigninSmoke(_outs, new JsonObject { ["frontend"] = "https://web" }, "shots", lines));

        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30)], _pause.Sleeps);
        Assert.Contains("step: try 2 hit Entra replication; retrying in 30 s", lines);
    }

    [Fact]
    public void SigninSmoke_gives_up_after_five_tries_and_fails_at_once_on_any_other_error()
    {
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(1, "error: AADSTS9002326: still"));
        Assert.Equal("sign-in smoke: AADSTS9002326: still", Sut.SigninSmoke(_outs, new JsonObject { ["frontend"] = "https://web" }, "s", []));
        _tools.ReceivedWithAnyArgs(5).Signin(default!, default!);

        _tools.ClearReceivedCalls();
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(2, "step: opened"));
        Assert.Equal("sign-in smoke: exited 2", Sut.SigninSmoke(_outs, new JsonObject { ["frontend"] = "https://web" }, "s", []));
        _tools.ReceivedWithAnyArgs(1).Signin(default!, default!);
    }

    // --- destroy ----------------------------------------------------------------------------------

    private string? Remove(string? commit = "sha-0") => Sut.RemovePreview("o/todo", "j001", commit);

    [Fact]
    public void RemovePreview_dispatches_destroy_yml_on_main_at_the_commit_last_applied()
    {
        Assert.Null(Remove());

        var sent = _gh.To("/dispatches").Single();
        Assert.Equal("/repos/o/todo/actions/workflows/destroy.yml/dispatches", sent.Path);
        Assert.Equal("""{"ref":"main","inputs":{"environment":"j001","commit":"sha-0"}}""", sent.Body!.ToJsonString());
    }

    [Fact]
    public void RemovePreview_of_a_preview_with_no_state_dispatches_nothing_and_wakes_nothing()
    {
        // J-018: no apply ever reached it.
        _platform.Status().Returns("asleep");
        _state.Outputs("o/todo", "j001", Arg.Any<IReadOnlyCollection<string>>()).Returns((IReadOnlyDictionary<string, string?>?)null);

        Assert.Null(Remove(commit: null));

        Assert.Empty(_gh.Requests);
        _platform.DidNotReceive().Start();
    }

    [Fact]
    public void RemovePreview_with_state_but_no_commit_says_so()
    {
        Assert.Equal("no commit is recorded for j001, so there is nothing to destroy it with", Remove(commit: null));
        Assert.Empty(_gh.Requests);
    }

    [Fact]
    public void RemovePreview_waits_on_this_previews_destroy_that_is_still_going_and_not_on_anothers()
    {
        var other = _gh.AddRun(6, "m", "in_progress", branch: "main");
        other["display_title"] = "destroy j002";
        var going = _gh.AddRun(5, "m", "in_progress", branch: "main");
        going["display_title"] = "destroy j001";
        _pause.Meanwhile = () => { going["status"] = "completed"; going["conclusion"] = "success"; };

        Assert.Null(Remove());

        Assert.Empty(_gh.To("/dispatches"));
        Assert.Equal("/repos/o/todo/actions/workflows/destroy.yml/runs?branch=main&event=workflow_dispatch", _gh.Requests[0].Path);
    }

    [Fact]
    public void A_destroy_that_already_finished_is_not_taken_for_this_one()
    {
        // The preview was redeployed since, so there is something to destroy again.
        _gh.AddRun(5, "m", "completed", "success", "main")["display_title"] = "destroy j001";

        Assert.Null(Remove());

        Assert.Single(_gh.To("/dispatches"));
    }

    [Fact]
    public void RemovePreview_takes_the_run_named_for_this_preview_as_the_one_it_dispatched()
    {
        // Another preview's destroy, dispatched at the same moment, must not answer for this one.
        _gh.Override = (m, p) =>
        {
            if (m == "POST" && p.EndsWith("/dispatches", StringComparison.Ordinal))
                _gh.AddRun(50, "m", "completed", "failure", "main")["display_title"] = "destroy j002";
            return null;
        };
        Assert.Null(Remove());
    }

    [Fact]
    public void RemovePreview_wakes_a_sleeping_platform_before_the_destroy_run()
    {
        // Spec 24: a destroy drops the preview's database and role on the platform server, which must be running.
        _platform.Status().Returns("asleep");
        var dispatched = -1;
        _platform.Start().Returns(_ => { dispatched = _gh.To("/dispatches").Count(); return "awake"; });
        Assert.Null(Remove());
        Assert.Equal(0, dispatched);
    }

    [Fact]
    public void RemovePreview_with_an_awake_platform_does_not_start_it()
    {
        Assert.Null(Remove());
        _platform.DidNotReceive().Start();
    }

    [Fact]
    public void RemovePreview_whose_wake_fails_answers_the_refusal_and_dispatches_nothing()
    {
        _platform.Status().Returns("asleep");
        _platform.Start().Returns<string>(_ => throw new FactoryException("platform refused: az start failed: ERROR: quota"));
        Assert.Equal("platform refused: az start failed: ERROR: quota", Remove());
        Assert.Empty(_gh.Requests);
    }

    [Fact]
    public void A_destroy_that_fails_gives_its_runs_first_error()
    {
        _gh.Conclusion = "failure";
        Assert.Equal("destroy.yml ended failure: Error: boom", Remove());
    }

    [Fact]
    public void A_destroy_that_outlives_the_timeout_is_thrown()
    {
        _o.TimeoutMinutes = "1";
        _o.PollSeconds = "40";
        _gh.Looks = 1000;
        Assert.Equal("destroy.yml did not finish in time: https://gh/runs/100", Assert.Throws<FactoryException>(() => Remove()).Message);
    }

    [Fact]
    public void Destroy_uses_the_recorded_commit_unlocked_and_returns_any_error()
    {
        var (s, j) = InDeploy();
        j.Node["deploy"]!["sha"] = "sha-9";
        Assert.Null(Sut.Destroy(s, j));
        Assert.Equal("sha-9", (string?)_gh.To("/dispatches").Single().Body!["inputs"]!["commit"]);
        Assert.Equal(1, s.Unlocks);

        _state.Outputs(default!, default!, default!).ReturnsForAnyArgs(_ => throw new FactoryException("TF_STATE_ACCOUNT is not set in .env; run factory previews-env"));
        Assert.Equal("TF_STATE_ACCOUNT is not set in .env; run factory previews-env", Sut.Destroy(s, j));
    }
}
