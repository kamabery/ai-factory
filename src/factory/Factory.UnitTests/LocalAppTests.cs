using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Factory.UnitTests;

/// <summary>The job's app on this machine, through its own AppHost (spec 43, part 2).</summary>
public class LocalAppTests : CommandTestBase
{
    private const string Host = """
        var keycloak = builder.AddKeycloak("keycloak", 8080);
        var ui = builder.AddViteApp("web", "../src/ui/react")
        """;
    private const string Realm = """{"users":[{"username":"svc"},{"username":"qa","credentials":[{"type":"password","value":"qa-pw"}]}]}""";

    private readonly IProcessRunner _processes = Substitute.For<IProcessRunner>();
    private readonly IContainerRuntime _docker = Substitute.For<IContainerRuntime>();
    private readonly List<string> _ran = [];
    private readonly Dictionary<string, ProcessResult> _answers = new()
    {
        ["rm"] = new(0, "", ""), ["start"] = new(0, "", ""), ["wait"] = new(0, "", ""), ["stop"] = new(0, "", ""), ["logs"] = new(0, "Getting logs...\n" + """{"logs":[{"content":"[sys] Starting"},{"content":"Program.cs(1,2): error CS1002: ; expected"},{"content":""}]}""", ""),
        ["describe"] = new(0, "\u001b[2mReading...\u001b[0m\n" + """
            {"resources":[{"name":"pg-abc","displayName":"pg","resourceType":"Container","state":"Running","properties":{"container.id":"c1","container.lifetime":"Session"}},
            {"name":"st-abc","displayName":"st","resourceType":"AzureStorageResource","state":"Running","properties":{"container.id":"c2","container.lifetime":"Session"}},
            {"name":"cache","displayName":"cache","resourceType":"Container","state":"Running","properties":{"container.id":"c3","container.lifetime":"Persistent"}},{"displayName":"api","state":"Running","healthStatus":"Healthy","urls":[{"name":"http","url":"http://localhost:1/api-docs"}]},
            {"displayName":"web","state":"Running","healthStatus":"Healthy","urls":[{"name":"http","url":"http://localhost:60747"}]}]}
            """, ""),
    };
    private readonly string _wt;

    public LocalAppTests()
    {
        _docker.Problem().Returns((string?)null);
        _wt = Path.Combine(Work, "jobs", "J-001");
        Files.Put(Path.Combine(_wt, ".aspire", "apphost.cs"), Host);
        Files.Put(Path.Combine(_wt, ".aspire", "keycloak", "app-realm.json"), Realm);
        _processes.Run("aspire", Arg.Any<IReadOnlyList<string>>(), _wt, null, Arg.Any<IReadOnlyDictionary<string, string?>>()).Returns(c =>
        {
            var a = c.ArgAt<IReadOnlyList<string>>(1);
            _ran.Add(string.Join(' ', a));
            return _answers[a[0]];
        });
        _processes.Run("docker", Arg.Any<IReadOnlyList<string>>(), _wt).Returns(c => { _ran.Add("docker " + string.Join(' ', c.ArgAt<IReadOnlyList<string>>(1))); return _answers["rm"]; });
    }

    private LocalApp Sut => new(_processes, Files, _docker);

    [Fact]
    public void Runs_where_there_is_an_AppHost_with_a_front_end_and_Docker_and_says_why_not_elsewhere()
    {
        Assert.Null(Sut.Unavailable(_wt, null));

        _docker.Problem().Returns("Docker is not running");
        Assert.Equal("Docker is not running", Sut.Unavailable(_wt, null));

        Files.Put(Path.Combine(_wt, ".aspire", "apphost.cs"), "var api = 1;");
        Assert.Equal("the target's AppHost starts no web front end", Sut.Unavailable(_wt, null));
        Files.DeleteFile(Path.Combine(_wt, ".aspire", "apphost.cs"));
        Assert.Equal("the target has no AppHost (.aspire/apphost.cs)", Sut.Unavailable(_wt, null));
    }

    /// <summary>A new flag starts off in "dev", which the template's AppHost used to run whatever it was asked.</summary>
    [Fact]
    public void A_feature_behind_a_flag_needs_an_AppHost_that_can_run_the_preview_flags()
    {
        Assert.Equal("the feature is behind the flag 'board', and this AppHost always runs the dev flags, where it is off (.aspire/apphost.cs reads no Flags:Environment)", Sut.Unavailable(_wt, "board"));

        Files.Put(Path.Combine(_wt, ".aspire", "apphost.cs"), Host + "builder.Configuration[\"Flags:Environment\"]");
        Assert.Null(Sut.Unavailable(_wt, "board"));
    }

    [Fact]
    public void Starts_isolated_waits_for_the_front_end_and_gives_its_address_and_local_user()
    {
        Assert.Equal(new LocalSite("http://localhost:60747", "qa", "qa-pw"), Sut.Start(_wt, null));

        Assert.Equal(["describe --format Json", "stop", "docker rm --force c1 c2", "start --isolated", "wait web --timeout 15", "describe --format Json"],
            _ran.Select(r => r.Replace(" --apphost .aspire/apphost.cs --nologo --non-interactive", "")));
        _processes.Received().Run("aspire", Arg.Is<IReadOnlyList<string>>(a => a[0] == "start"), _wt, null,
            Arg.Is<IReadOnlyDictionary<string, string?>>(e => !e.ContainsKey("Flags__Store") && e["ASPIRE_NON_INTERACTIVE"] == "true"));
    }

    /// <summary>Only then: its emulator took 5 minutes to count as healthy in one start of four (2026-12-28).</summary>
    [Fact]
    public void A_feature_behind_a_flag_starts_the_flag_store_with_the_preview_rows()
    {
        Sut.Start(_wt, "board");

        _processes.Received().Run("aspire", Arg.Is<IReadOnlyList<string>>(a => a[0] == "start"), _wt, null,
            Arg.Is<IReadOnlyDictionary<string, string?>>(e => e["Flags__Store"] == "azurite" && e["Flags__Environment"] == "preview"));
    }

    [Fact]
    public void An_app_with_no_sign_in_has_no_user_and_a_Blazor_front_end_is_found_by_its_name()
    {
        Files.Put(Path.Combine(_wt, ".aspire", "apphost.cs"), "builder.AddCSharpApp(\"blazor-web\",\n \"x.csproj\")");
        _answers["describe"] = new(0, """{"resources":[{"displayName":"blazor-web","urls":[{"url":"http://localhost:5"}]}]}""", "");

        Assert.Equal(new LocalSite("http://localhost:5", null, null), Sut.Start(_wt, null));
    }

    /// <summary>A compile error is known after 20 s; waiting for the front end took the whole 8 minutes to say less (tried 2026-12-28).</summary>
    [Fact]
    public void A_resource_that_failed_ends_the_wait_at_once_and_gives_the_first_failures_log()
    {
        _answers["wait"] = new(17, "", "timed out");
        _answers["describe"] = new(0, """
            {"resources":[{"displayName":"keycloak","state":"Running","healthStatus":"Unhealthy"},{"displayName":"ui-installer","state":"Finished","exitCode":0},
            {"displayName":"api","state":"FailedToStart"},{"displayName":"flags-register","state":"Finished","exitCode":1},{"displayName":"web","state":"Waiting"}]}
            """, "");

        Assert.Equal("the app did not start: flags-register exited 1, api FailedToStart\nflags-register: [sys] Starting\nflags-register: Program.cs(1,2): error CS1002: ; expected",
            Assert.Throws<FactoryException>(() => Sut.Start(_wt, null)).Message);
        Assert.Single(_ran, r => r.StartsWith("wait", StringComparison.Ordinal));
    }

    [Fact]
    public void An_app_that_is_only_slow_is_waited_for_and_then_named_by_what_is_not_up()
    {
        _answers["wait"] = new(17, "", "timed out");
        _answers["describe"] = new(0, """{"resources":[{"displayName":"keycloak","state":"Running","healthStatus":"Unhealthy"},{"displayName":"web","state":"Waiting"}]}""", "");

        Assert.Equal("the app did not start: not up after 480 s: keycloak Unhealthy, web Waiting", Assert.Throws<FactoryException>(() => Sut.Start(_wt, null)).Message);
        Assert.Equal(32, _ran.Count(r => r.StartsWith("wait", StringComparison.Ordinal)));
    }

    [Fact]
    public void An_AppHost_that_does_not_even_run_gives_the_last_lines_it_printed()
    {
        _answers["start"] = new(3, "\u001b[2mBuilding\u001b[0m\nerror CS0103: no 'foo'", "");

        Assert.Equal("the app did not start: Building\nerror CS0103: no 'foo'", Assert.Throws<FactoryException>(() => Sut.Start(_wt, null)).Message);
        Assert.DoesNotContain(_ran, r => r.StartsWith("wait", StringComparison.Ordinal));
    }

    [Fact]
    public void A_machine_without_the_aspire_CLI_cannot_run_it()
    {
        _processes.Run("aspire", Arg.Is<IReadOnlyList<string>>(a => a[0] == "--version"), _wt).Throws(new System.ComponentModel.Win32Exception(2));

        Assert.Equal("the aspire CLI is not installed (no aspire on PATH)", Sut.Unavailable(_wt, null));
    }

    [Fact]
    public void Stopping_what_does_not_run_is_no_error()
    {
        _answers["describe"] = new(1, "", "no running AppHost");
        _answers["stop"] = new(1, "", "no running AppHost");
        Sut.Stop(_wt);
        Assert.Equal(["describe", "stop"], _ran.Select(r => r.Split(' ')[0]));
    }

    /// <summary>aspire stop on Windows leaves the containers up until the next start (seen 2026-12-28), so the ones it named go here.</summary>
    [Fact]
    public void Stopping_removes_the_apps_own_containers_and_no_other()
    {
        Sut.Stop(_wt);

        Assert.Equal(["describe", "stop", "docker"], _ran.Select(r => r.Split(' ')[0]));
        Assert.Equal("docker rm --force c1 c2", _ran[^1]);   // c3 is persistent: other runs share it
    }
}
