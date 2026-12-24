using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>
/// <c>factory probe dependency &lt;id&gt;</c> (spec 27): the API's database pointed at a dead host, the read made, and the
/// Key Vault reference always put back.
/// </summary>
public class ProbeDependencyCommandTests : CommandTestBase
{
    private const string Secret = """[{"name":"appdb-connection","keyVaultUrl":"https://kv.vault.azure.net/secrets/appdb","identity":"/subs/s/rg/rg-1/id-app"}]""";
    private const string Postgres = "Host=192.0.2.1;Port=5432;Database=probe;Username=probe;Password=probe;Timeout=5";
    private const string Restore = "appdb-connection=keyvaultref:https://kv.vault.azure.net/secrets/appdb,identityref:/subs/s/rg/rg-1/id-app";

    private readonly IPreviewState _state = Substitute.For<IPreviewState>();
    private readonly IToolRunner _tools = Substitute.For<IToolRunner>();
    private readonly DeployOptions _o = new();
    private readonly Dictionary<string, string?> _outs = new()
    {
        ["resource_group_name"] = "rg-1", ["database_provider"] = "postgres", ["trace_page_path"] = "/items", ["trace_resource"] = "Things",
        ["react_url"] = "https://web", ["api_url"] = "https://api", ["qa_user"] = "qa@x.test", ["qa_password"] = "pw-1",
    };
    private readonly List<string> _az = [];
    private readonly List<string> _reads = [];
    private readonly Dictionary<string, ToolResult> _answers = new()
    {
        ["containerapp list"] = new(0, "web-app\napi-app"),
        ["containerapp secret list -n web-app"] = new(0, "[]"),
        ["containerapp secret list -n api-app"] = new(0, Secret),
        ["containerapp show"] = new(0, "api-app--rev2"),
    };
    private const string NewReplica = """[{"name":"r-new","properties":{"createdTime":"2026-11-10T12:00:05Z","runningState":"Running"}}]""";
    private const string OldReplica = """[{"name":"r-old","properties":{"createdTime":"2026-11-09T08:00:00Z","runningState":"Running"}}]""";
    private readonly FakePause _pause;
    private readonly Queue<ToolResult> _replicas = new();
    private ToolResult? _stuck;
    private readonly Queue<ToolResult> _readResults = new([new(1, "step: signed in\nerror: read /items answered 500"), new(0, "step: read /items 200")]);

    public ProbeDependencyCommandTests()
    {
        _pause = new FakePause(Clock);
        _state.Outputs(default!, default!, default!).ReturnsForAnyArgs(_outs);
        _tools.Az(default!).ReturnsForAnyArgs(c =>
        {
            if (c.Arg<IReadOnlyList<string>>() is not { } args) return new ToolResult(0, "");
            var line = string.Join(' ', args);
            _az.Add(line);
            if (line.StartsWith("containerapp replica list", StringComparison.Ordinal))
                return _replicas.Count > 0 ? _replicas.Dequeue() : _stuck ?? new ToolResult(0, NewReplica.Replace("2026-11-10T12:00:05Z", Clock.GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ssZ"), StringComparison.Ordinal));
            return _answers.FirstOrDefault(a => line.StartsWith(a.Key, StringComparison.Ordinal)).Value ?? new ToolResult(0, "");
        });
        _tools.Signin(default!, default!).ReturnsForAnyArgs(c =>
        {
            if (c.Arg<IReadOnlyList<string>>() is { } args) _reads.Add(string.Join(' ', args));
            return _readResults.Count > 0 ? _readResults.Dequeue() : new ToolResult(0, "step: read /items 200");
        });
    }

    private ProbeDependencyCommand Sut => new(_state, _tools, Files, Paths, Clock, _pause, Options.Create(_o));

    private static FakeSession Up(string status = "up") =>
        FakeSession.With(Jobs.New("J-001", "sre", target: "o/todo")
            .With("round", 2)
            .With("deploy", new JsonObject { ["status"] = status }));

    private CommandResult Probe(params string[] extra) => Sut.Run(Args(["probe", "dependency", "J-001", .. extra]), Up());

    private string Saved => JobFile("J-001", "probe-secret.json");

    [Fact]
    public void Breaks_the_connection_reads_then_restores_the_key_vault_reference_and_reads_again()
    {
        var r = Probe();

        Assert.Equal(0, r.ExitCode);
        Assert.Equal(
        [
            "containerapp list -g rg-1 --query [].name -o tsv",
            "containerapp secret list -n web-app -g rg-1 -o json",
            "containerapp secret list -n api-app -g rg-1 -o json",
            $"containerapp secret set -n api-app -g rg-1 --secrets appdb-connection={Postgres}",
            "containerapp show -n api-app -g rg-1 --query properties.latestRevisionName -o tsv",
            "containerapp revision restart -n api-app -g rg-1 --revision api-app--rev2",
            "containerapp replica list -n api-app -g rg-1 --revision api-app--rev2 -o json --only-show-errors",
            $"containerapp secret set -n api-app -g rg-1 --secrets {Restore}",
            "containerapp show -n api-app -g rg-1 --query properties.latestRevisionName -o tsv",
            "containerapp revision restart -n api-app -g rg-1 --revision api-app--rev2",
            "containerapp replica list -n api-app -g rg-1 --revision api-app--rev2 -o json --only-show-errors",
        ], _az);
        Assert.Equal(2, r.Out.Count(l => l == "settled: 1 replica(s) after 0s"));
        var shots = JobFile("J-001", "resilience");
        Assert.Equal(
        [
            $"--url https://web --user qa@x.test --shots {shots} --seconds 60 --read /items --resource Things",
            $"--url https://web --user qa@x.test --shots {shots} --seconds 120 --read /items --resource Things",
        ], _reads);
        Assert.Equal("probe: done", r.Out[^1]);
        Assert.Contains("start: 2026-11-10T12:00:00Z", r.Out);
        Assert.Contains("probe: read exited 1", r.Out);
        Assert.Contains("error: read /items answered 500", r.Out);
        Assert.Contains("restored: appdb-connection -> keyvaultref https://kv.vault.azure.net/secrets/appdb", r.Out);
        Assert.DoesNotContain(r.Out, l => l.Contains("pw-1", StringComparison.Ordinal));
        Assert.Equal(string.Join('\n', r.Out) + "\n", Files.Text(JobFile("J-001", "resilience-2.log")));
        Assert.Null(Files.Text(Saved));
    }

    // J-048: revision restart returns before the new replica exists, and the old one serves until the new one is ready,
    // so a read made at once reached the old replica, database and all.
    [Fact]
    public void The_read_waits_until_only_replicas_from_after_the_restart_serve()
    {
        _replicas.Enqueue(new(0, OldReplica));
        _replicas.Enqueue(new(1, "ERROR: throttled"));
        _replicas.Enqueue(new(0, "[]\nWARNING: altered by the following extension: containerapp"));
        _replicas.Enqueue(new(0, NewReplica));
        var readAt = DateTimeOffset.MinValue;
        _tools.Signin(default!, default!).ReturnsForAnyArgs(_ =>
        {
            if (readAt == DateTimeOffset.MinValue) readAt = Clock.GetUtcNow();
            return new ToolResult(0, "step: read /items 200");
        });

        var r = Probe();

        Assert.Equal([TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10)], _pause.Sleeps);
        Assert.Contains("replicas: az failed: ERROR: throttled", r.Out);
        Assert.Contains("replicas: unreadable: []", r.Out);
        Assert.Contains("settled: 1 replica(s) after 30s", r.Out);
        Assert.Equal(new DateTimeOffset(2026, 11, 10, 12, 0, 30, TimeSpan.Zero), readAt);
        Assert.Contains("start: 2026-11-10T12:00:30Z", r.Out);
    }

    [Fact]
    public void A_restart_that_never_takes_over_makes_no_read_but_still_restores()
    {
        _stuck = new(0, OldReplica);
        _readResults.Clear();

        var r = Probe();

        Assert.Equal(0, r.ExitCode);
        Assert.Equal(2, r.Out.Count(l => l == "unsettled: 1 replica(s) from before the restart after 300s"));
        Assert.Contains("probe: no read: a replica from before the restart still serves", r.Out);
        Assert.DoesNotContain(r.Out, l => l.StartsWith("probe: read exited", StringComparison.Ordinal));
        Assert.Single(_reads);
        Assert.Equal("probe: done", r.Out[^1]);
    }

    [Fact]
    public void An_app_scaled_to_zero_has_settled()
    {
        _replicas.Enqueue(new(0, "[]"));

        var r = Probe();

        Assert.Contains("settled: 0 replica(s) after 0s", r.Out);
        Assert.Empty(_pause.Sleeps);
    }

    [Fact]
    public void Sql_server_gets_its_own_dead_connection_string()
    {
        _outs["database_provider"] = "sqlserver";

        Probe();

        Assert.Contains("containerapp secret set -n api-app -g rg-1 --secrets appdb-connection="
            + "Server=tcp:192.0.2.1,1433;Database=probe;User ID=probe;Password=probe;Connect Timeout=5;Encrypt=True", _az);
    }

    [Fact]
    public void Signed_out_when_the_preview_has_no_QA_user()
    {
        _outs.Remove("qa_user");
        _outs.Remove("qa_password");

        Probe();

        Assert.All(_reads, a => Assert.DoesNotContain("--user", a, StringComparison.Ordinal));
        _tools.Received(2).Signin(Arg.Any<IReadOnlyList<string>>(), "");
    }

    [Theory]
    [InlineData("sqlite", null, "probe: skipped: database_provider sqlite has no server to lose")]
    [InlineData(null, null, "probe: skipped: database_provider  has no server to lose")]
    [InlineData("postgres", "[]", "probe: skipped: no container app in rg-1 has appdb-connection")]
    [InlineData("postgres", """[{"name":"appdb-connection","value":null}]""", "probe: skipped: appdb-connection on api-app is not a Key Vault reference")]
    public void Nothing_to_probe_is_skipped_with_nothing_changed(string? provider, string? apiSecrets, string line)
    {
        _outs["database_provider"] = provider;
        if (apiSecrets is not null) _answers["containerapp secret list -n api-app"] = new(0, apiSecrets);

        var r = Probe();

        Assert.Equal((0, line), (r.ExitCode, r.Out[^1]));
        Assert.DoesNotContain(_az, a => a.Contains("secret set", StringComparison.Ordinal) || a.Contains("restart", StringComparison.Ordinal));
        _tools.DidNotReceiveWithAnyArgs().Signin(default!, default!);
    }

    [Fact]
    public void A_failure_while_breaking_still_restores()
    {
        _answers[$"containerapp secret set -n api-app -g rg-1 --secrets appdb-connection={Postgres}"] = new(1, "ERROR: conflict\nmore");
        _readResults.Clear();

        var r = Probe();

        Assert.Equal(0, r.ExitCode);
        Assert.Contains("dead: az failed: ERROR: conflict", r.Out);
        Assert.Contains($"containerapp secret set -n api-app -g rg-1 --secrets {Restore}", _az);
        Assert.Equal("probe: done", r.Out[^1]);
    }

    [Fact]
    public void A_restore_that_az_refuses_exits_2_and_keeps_the_saved_secret()
    {
        _answers[$"containerapp secret set -n api-app -g rg-1 --secrets {Restore}"] = new(1, "ERROR: forbidden\nmore");

        var r = Probe();

        Assert.Equal((2, "probe: restore failed: ERROR: forbidden"), (r.ExitCode, r.Out[^1]));
        Assert.Contains("api-app", Files.Text(Saved));
        Assert.Equal(string.Join('\n', r.Out) + "\n", Files.Text(JobFile("J-001", "resilience-2.log")));
    }

    [Fact]
    public void A_failed_restore_in_sre_blocks_the_job_environment_and_elsewhere_moves_nothing()
    {
        _answers[$"containerapp secret set -n api-app -g rg-1 --secrets {Restore}"] = new(1, "ERROR: forbidden");
        var s = Up();

        Sut.Run(Args("probe", "dependency", "J-001"), s);

        var j = s.Job("J-001");
        Assert.Equal(("blocked", "environment"), ((string?)j["stage"], (string?)j["flag"]!["reason"]));
        Assert.Equal("probe dependency could not restore appdb-connection: ERROR: forbidden; run factory probe dependency J-001 -Restore",
            (string?)j["flag"]!["detail"]);

        var approve = FakeSession.With(Jobs.New("J-001", "approve", target: "o/todo")
            .With("deploy", new JsonObject { ["status"] = "up" }));
        _readResults.Clear();
        Assert.Equal(2, Sut.Run(Args("probe", "dependency", "J-001"), approve).ExitCode);
        Assert.Equal("approve", (string?)approve.Job("J-001")["stage"]);
    }

    [Fact]
    public void A_restore_whose_read_does_not_pass_again_exits_2()
    {
        _readResults.Clear();
        _readResults.Enqueue(new(1, "error: read /items answered 500"));
        _readResults.Enqueue(new(1, "error: read /items answered 503"));

        var r = Probe();

        Assert.Equal((2, "probe: restore failed: the read step did not pass again: read /items answered 503"), (r.ExitCode, r.Out[^1]));
        Assert.NotNull(Files.Text(Saved));
    }

    [Fact]
    public void Restore_alone_puts_the_saved_reference_back()
    {
        Files.Put(Saved, """{"app":"api-app","resourceGroup":"rg-1","keyVaultUrl":"https://kv.vault.azure.net/secrets/appdb","identity":"/subs/s/rg/rg-1/id-app"}""");
        _readResults.Clear();

        var r = Probe("-Restore");

        Assert.Equal((0, "probe: done"), (r.ExitCode, r.Out[^1]));
        Assert.Equal(
        [
            $"containerapp secret set -n api-app -g rg-1 --secrets {Restore}",
            "containerapp show -n api-app -g rg-1 --query properties.latestRevisionName -o tsv",
            "containerapp revision restart -n api-app -g rg-1 --revision api-app--rev2",
            "containerapp replica list -n api-app -g rg-1 --revision api-app--rev2 -o json --only-show-errors",
        ], _az);
        Assert.Null(Files.Text(Saved));
    }

    [Fact]
    public void Restore_without_a_saved_secret_is_refused()
    {
        Assert.Equal("probe refused: no saved secret for J-001",
            Assert.Throws<FactoryException>(() => Probe("-Restore")).Message);
    }

    [Fact]
    public void A_job_with_no_live_preview_and_bad_usage_are_refused()
    {
        Assert.Equal("probe dependency refused: J-001 has no live preview",
            Assert.Throws<FactoryException>(() => Sut.Run(Args("probe", "dependency", "J-001"), Up("down"))).Message);
        Assert.Equal("probe refused: usage: factory probe dependency <J-NNN> [-Restore]",
            Assert.Throws<FactoryException>(() => Sut.Run(Args("probe", "other", "J-001"), Up())).Message);
        _tools.DidNotReceiveWithAnyArgs().Az(default!);
    }
}
