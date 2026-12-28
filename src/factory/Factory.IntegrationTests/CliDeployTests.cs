using System.Text.Json.Nodes;
using Factory.Cli;
using Microsoft.Extensions.DependencyInjection;

namespace Factory.IntegrationTests;

/// <summary>
/// deploy, deploy-log, qa-login and destroy end to end, in process, against the GitHub stub,
/// real git, and az and the sign-in smoke as Factory.TestHost's tool and signin fakes.
/// </summary>
[Collection(GitHubStubCollection.Name)]
public sealed class CliDeployTests(GitHubStub gh) : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _repo = "test/deploy-" + Guid.NewGuid().ToString("N")[..8];

    public void Dispose() => _dir.Dispose();

    private string Home => _dir["state"];
    private string Wt => Path.Combine(_dir["work"], "jobs", "J-001");
    private string Name => _repo.Split('/')[1];

    /// <summary>What az's <c>rest</c> answers (the Application Insights query API, spec 26), and the telemetry wait.</summary>
    private string? _rest;
    private string? _telemetrySeconds;

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var stdout = new StringWriter { NewLine = "\n" };
        var stderr = new StringWriter { NewLine = "\n" };
        var code = CliHost.Run(args, Env(), _dir.Path, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private Dictionary<string, string?> Env()
    {
        var envFile = _dir["deploy.env"];
        File.WriteAllLines(envFile, File.ReadAllLines(gh.EnvFile(_dir)).Concat([
            "FACTORY_DEPLOYS=on", "TF_STATE_ACCOUNT=sttf", "AZURE_APPLY_CLIENT_ID=apply", "TF_PLATFORM={ id = 1 }", "TF_DEPLOYER_OBJECT_ID=dep", "AZURE_GH_CLIENT_ID=gh-app",
            "AZURE_TENANT_ID=tenant", "AZURE_SUBSCRIPTION_ID=sub"]));
        var tool = Fakes.Command("tool", "--state-dir", gh.StateDir, "--");
        var env = new Dictionary<string, string?>
        {
            ["FACTORY_HOME"] = Home, ["FACTORY_ENV_FILE"] = envFile, ["FACTORY_WORK"] = _dir["work"], ["FACTORY_SECRET_DIR"] = _dir["secrets"], ["FACTORY_LOCAL_DIR"] = _dir["local"], ["FACTORY_SCRIPTS"] = GitHubStub.RepoFile("factory", "scripts"),
            ["FACTORY_AZ_CMD"] = tool, ["FACTORY_DEPLOY_POLL_SECONDS"] = "0", ["FACTORY_SMOKE_SECONDS"] = "0",
            // The password arrives on stdin; the fake proves it by printing it, and the log must show it masked.
            ["FACTORY_SIGNIN_CMD"] = Fakes.Command("signin"),
        };
        if (_rest is not null) env["FACTORY_AZ_CMD"] = Fakes.Command("tool", "--rest", _rest, "--state-dir", gh.StateDir, "--");
        if (_telemetrySeconds is not null) env["FACTORY_TELEMETRY_SECONDS"] = _telemetrySeconds;
        return env;
    }

    /// <summary>A canary that passed with what this machine has now, so no deploy here needs one (spec 41).</summary>
    private void CanaryPassed()
    {
        using var sp = Composition.Build(new ServiceCollection().AddFactoryCli(new CliEnvironment(Env(), _dir.Path, "\n", _dir["appdata"], Path.GetTempPath(), AppContext.BaseDirectory)));
        var inputs = sp.GetRequiredService<Factory.Store.Abstractions.ICanary>().Inputs().Select(i => KeyValuePair.Create(i.Key, (JsonNode?)i.Value));
        File.WriteAllText(Path.Combine(Home, "canary.json"),
            new JsonObject { ["status"] = "pass", ["n"] = 1, ["passes"] = new JsonArray(new JsonObject { ["n"] = 1, ["inputs"] = new JsonObject([.. inputs]) }) }.ToJsonString());
    }

    private JsonObject Job => JsonNode.Parse(File.ReadAllText(Path.Combine(Home, "board.json")))!["jobs"]![0]!.AsObject();

    private JsonObject State => JsonNode.Parse(File.ReadAllText(Path.Combine(gh.GitBase, "deploy-state.json")))!.AsObject();

    private static string Git(string dir, params string[] args) => new Factory.Store.GitClient(new Factory.Store.ProcessRunner()).Run(dir, args).Out;

    /// <summary>
    /// A job in deploy, its work dir cloned by checkout with one commit on the branch (plus <paramref name="file"/>), and
    /// with <paramref name="infra"/> an <c>IaC/</c> folder: something to preview (contract, "Nothing to preview").
    /// </summary>
    private void InDeploy(string? file = null, bool infra = true, bool migrated = true, bool canary = true)
    {
        gh.NewRemote(_repo, _dir);
        Directory.CreateDirectory(Path.Combine(Home, "jobs", "J-001"));
        File.WriteAllText(Path.Combine(Home, "jobs", "J-001", "spec.md"), $"# Spec: Ship it\n\n## Target\n- Repo: {_repo}\n");
        File.WriteAllText(Path.Combine(Home, "board.json"), new JsonObject
        {
            ["version"] = 2, ["ideas"] = new JsonArray(),
            ["jobs"] = new JsonArray(new JsonObject
            {
                ["id"] = "J-001", ["kind"] = "feature", ["title"] = "Ship it", ["stage"] = "deploy", ["round"] = 1, ["target"] = _repo,
                ["flag"] = null, ["history"] = new JsonArray(),
            }),
        }.ToJsonString());
        if (canary) CanaryPassed();
        Assert.Equal(0, Run("checkout", "J-001").Code);
        File.WriteAllText(Path.Combine(Wt, file ?? "feature.txt"), "work\n");
        if (infra)
        {
            Directory.CreateDirectory(Path.Combine(Wt, "IaC"));
            File.WriteAllText(Path.Combine(Wt, "IaC", "main.tf"), "# preview\n");
        }
        if (migrated)
        {
            var yml = Path.Combine(Wt, ".github", "workflows", "deploy.yml");
            Directory.CreateDirectory(Path.GetDirectoryName(yml)!);
            File.WriteAllText(yml, "jobs:\n  terraform:\n    uses: kamabery/ai-factory/.github/workflows/preview-terraform.yml@main\n");
        }
        Git(Wt, "add", "-A");
        Git(Wt, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "work");
    }

    [Fact]
    public void A_clone_with_nothing_to_deploy_moves_to_approve_without_pushing_or_dispatching()
    {
        InDeploy(infra: false);

        var (code, output, err) = Run("deploy", "J-001");

        Assert.True(code == 0, err);
        Assert.Equal($"skipped: {Factory.Core.Verdicts.NothingToDeploy}\n", output);
        Assert.Equal("approve", (string?)Job["stage"]);
        Assert.Equal("", Git(Wt, "ls-remote", "origin", "factory/J-001"));
    }

    [Fact]
    public void Deploy_applies_the_preview_smoke_tests_it_moves_the_job_on_and_destroy_takes_it_down()
    {
        InDeploy();

        var (code, output, err) = Run("deploy", "J-001");

        Assert.True(code == 0, err);
        Assert.Contains($"frontend: http://localhost:{gh.Port}/preview/{_repo}/j001/web\n", output);
        var d = Job["deploy"]!;
        Assert.Equal(("approve", "up", 1, Git(Wt, "rev-parse", "HEAD")), ((string?)Job["stage"], (string?)d["status"], (int)d["attempts"]!, (string?)d["sha"]));
        var signin = File.ReadAllText(Path.Combine(Home, "jobs", "J-001", "signin", "smoke-1.log"));
        Assert.Contains("step: typed ***", signin);
        Assert.DoesNotContain("pw-j001", signin);
        Assert.Contains("/j001/web/api/health answered 200", File.ReadAllText(Path.Combine(Home, "jobs", "J-001", "smoke-1.log")));

        Assert.Equal((0, $"user: qa-j001@{Name}.test\npassword: pw-j001\n", ""), Run("qa-login", "J-001"));

        Assert.Equal((0, "down\n", ""), Run("destroy", "J-001"));
        Assert.Equal("down", (string?)Job["deploy"]!["status"]);
        var dispatched = State["runs"]!.AsObject().Select(r => r.Value!).Single(r => (string?)r["repo"] == _repo && (string?)r["display_title"] == "destroy j001");
        Assert.Equal((string?)d["sha"], (string?)dispatched["inputs"]!["commit"]);
        Assert.Equal((0, "no preview for J-001\n", ""), Run("destroy", "J-001"));
    }

    [Fact]
    public void A_failed_run_is_a_failed_attempt_whose_log_deploy_log_prints()
    {
        InDeploy("deploy-fail.txt");

        var (code, _, err) = Run("deploy", "J-001");

        Assert.Equal(1, code);
        Assert.StartsWith("factory: deploy attempt 1 failed: Error: work; see deploy-1.log", err);
        Assert.Equal(("deploy", "failed"), ((string?)Job["stage"], (string?)Job["deploy"]!["status"]));
        var log = Run("deploy-log", "J-001").Out;
        Assert.StartsWith("## GitHub\nrun https://github.test/", log);

        // No apply reached it, so there is nothing to destroy (J-018).
        Assert.Equal((0, "down\n", ""), Run("destroy", "J-001"));
    }

    // Spec 45: J-070's second attempt, which could not have worked, and what a person did about it.
    [Fact]
    public void A_half_made_preview_is_taken_down_and_the_job_reaches_its_preview_with_no_human()
    {
        InDeploy();
        var state = Path.Combine(gh.GitBase, "tfstate", Name, "j001.tfstate");
        Directory.CreateDirectory(Path.GetDirectoryName(state)!);
        File.WriteAllText(state, """{"version":4,"outputs":{}}""");
        var orphan = Path.Combine(gh.GitBase, _repo + ".orphan");
        File.WriteAllText(orphan, $"/subscriptions/s/resourceGroups/rg-{Name}-j001/providers/Microsoft.App/containerApps/ca-api");

        var (code, _, err) = Run("deploy", "J-001");

        Assert.True(code == 0, err);
        Assert.Equal(("approve", "up", 2), ((string?)Job["stage"], (string?)Job["deploy"]!["status"], (int)Job["deploy"]!["attempts"]!));
        Assert.Contains("needs to be imported", File.ReadAllText(Path.Combine(Home, "jobs", "J-001", "deploy-1.log")));
        Assert.False(File.Exists(orphan));
    }

    // Spec 41. The canary itself is refused here (no External ID settings), which stops the job as its failure would.
    [Fact]
    public void A_new_apps_first_deploy_with_no_canary_passed_stops_at_the_canary_and_an_app_that_deployed_before_does_not()
    {
        InDeploy(canary: false);

        var (code, _, err) = Run("deploy", "J-001");

        Assert.Equal(1, code);
        Assert.StartsWith("factory: deploy stopped, as the canary failed", err);
        Assert.Equal(("blocked", "canary-failed", 0), ((string?)Job["stage"], (string?)Job["flag"]!["reason"], (int)Job["deploy"]!["attempts"]!));
        Assert.Equal("", Git(Wt, "ls-remote", "origin", "factory/J-001"));

        File.WriteAllText(Path.Combine(gh.GitBase, _repo.Replace('/', Path.DirectorySeparatorChar) + ".deployed"), "");
        Assert.Equal(0, Run("redeploy", "J-001").Code);
        Assert.Equal("J-001\n", Run("next").Out);
        Assert.Equal(0, Run("set-stage", "J-001", "deploy", "-By", "runner").Code);

        Assert.Equal(0, Run("deploy", "J-001").Code);
        Assert.Equal(("up", 1), ((string?)Job["deploy"]!["status"], (int)Job["deploy"]!["attempts"]!));
    }

    // Spec 34: refused before a push or an attempt, naming the fix.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_target_still_on_HCP_blocks_its_job(bool branch, bool main)
    {
        InDeploy(migrated: branch);
        if (!main) File.WriteAllText(Path.Combine(gh.GitBase, _repo.Replace('/', Path.DirectorySeparatorChar) + ".unmigrated"), "");

        var (code, _, err) = Run("deploy", "J-001");

        Assert.Equal(1, code);
        Assert.StartsWith($"factory: deploy refused: {_repo} still deploys through HCP Terraform: run aspire-addon infra adopt", err);
        Assert.Equal(("blocked", "environment"), ((string?)Job["stage"], (string?)Job["flag"]!["reason"]));
        Assert.Equal("", Git(Wt, "ls-remote", "origin", "factory/J-001"));
    }

    // --- the telemetry proof (spec 26) --------------------------------------------------------------------

    private const string Columns = """[{"name":"timestamp"},{"name":"operation_Id"},{"name":"name"},{"name":"resultCode"},{"name":"cloud_RoleName"}]""";
    private const string Row = $$"""{"tables":[{"name":"PrimaryResult","columns":{{Columns}},"rows":[["2026-11-30T12:00:00Z","op-1","GET Items/Index","200","api"]]}]}""";
    private const string NoRow = $$"""{"tables":[{"name":"PrimaryResult","columns":{{Columns}},"rows":[]}]}""";

    [Fact]
    public void A_preview_with_the_proof_outputs_proves_telemetry_and_check_telemetry_re_runs_it()
    {
        InDeploy();
        File.WriteAllText(Path.Combine(gh.GitBase, _repo.Replace('/', Path.DirectorySeparatorChar) + ".telemetry"), "");
        _rest = Row;

        var (code, _, err) = Run("deploy", "J-001");

        Assert.True(code == 0, err);
        var proof = File.ReadAllText(Path.Combine(Home, "jobs", "J-001", "telemetry-1.log"));
        Assert.Contains("app: app-j001", proof);
        Assert.Contains("poll 1: request op-1 GET Items/Index 200 (api)", proof);
        Assert.DoesNotContain("pw-j001", proof);

        var check = Run("check", "telemetry", "J-001");
        Assert.Equal(0, check.Code);
        Assert.EndsWith("telemetry: pass\n", check.Out);

        (_rest, _telemetrySeconds) = (NoRow, "0");
        Assert.Equal((1, "telemetry: miss: no request reached Application Insights app-j001 in 0s"),
            Run("check", "telemetry", "J-001") is var miss ? (miss.Code, miss.Out.TrimEnd('\n').Split('\n')[^1]) : default);
    }

    // Spec 27: the SRE agent's read-only query.
    [Fact]
    public void Query_telemetry_prints_the_rows_of_one_KQL_query_as_objects()
    {
        InDeploy();
        File.WriteAllText(Path.Combine(gh.GitBase, _repo.Replace('/', Path.DirectorySeparatorChar) + ".telemetry"), "");
        _rest = Row;
        Assert.True(Run("deploy", "J-001").Code == 0);
        var kql = Path.Combine(Home, "q.kql");
        File.WriteAllText(kql, "requests | take 1");

        var (code, output, err) = Run("query", "telemetry", "J-001", "-File", kql);

        Assert.True(code == 0, err);
        var rows = System.Text.Json.Nodes.JsonNode.Parse(output)!.AsArray();
        Assert.Equal("op-1", (string?)rows.Single()!["operation_Id"]);
    }

    // Spec 27: the dependency probe, wired through the CLI (its Azure path is unit-tested and proven live).
    [Fact]
    public void Probe_dependency_skips_a_preview_with_no_database_server_and_restore_needs_a_saved_secret()
    {
        InDeploy();
        Assert.True(Run("deploy", "J-001").Code == 0);

        var (code, output, err) = Run("probe", "dependency", "J-001");

        Assert.True(code == 0, err);
        Assert.Equal("probe: skipped: database_provider  has no server to lose\n", output);
        Assert.Equal(output, File.ReadAllText(Path.Combine(Home, "jobs", "J-001", $"resilience-{(int?)Job["round"] ?? 0}.log")));
        Assert.Equal((1, "", "factory: probe refused: no saved secret for J-001\n"), Run("probe", "dependency", "J-001", "-Restore"));
    }

    [Fact]
    public void A_preview_without_the_proof_outputs_skips_the_proof_and_still_comes_up()
    {
        InDeploy();

        var (code, _, err) = Run("deploy", "J-001");

        Assert.True(code == 0, err);
        Assert.Equal("skipped: no application_insights_app_id", File.ReadAllText(Path.Combine(Home, "jobs", "J-001", "telemetry-1.log")).TrimEnd());
    }

    [Fact]
    public void Check_telemetry_refuses_a_job_with_no_live_preview()
    {
        InDeploy();

        Assert.Equal((1, "", "factory: check telemetry refused: J-001 has no live preview\n"), Run("check", "telemetry", "J-001"));
    }
}
