using System.Text.Json.Nodes;
using Factory.Server;
using Factory.Server.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

public class ServerReadsTests : ServerTestBase
{
    private ServerSettings RealSettings(params (string Name, string? Value)[] env) =>
        new(Microsoft.Extensions.Options.Options.Create(new ServerOptions
        {
            EnvFile = Options.EnvFile,
            Environment = env.ToDictionary(e => e.Name, e => e.Value),
        }), Files);

    [Fact]
    public void The_run_mode_is_local_by_default_the_environment_wins_over_env_and_a_bad_one_is_null()
    {
        Assert.Equal("local", RealSettings().Mode);

        Files.Put(Options.EnvFile, "FACTORY_MODE=cloud\n");
        Assert.Equal("cloud", RealSettings().Mode);
        Assert.Equal("local", RealSettings(("FACTORY_MODE", "LOCAL")).Mode);
        Assert.Null(RealSettings(("FACTORY_MODE", "openrouter")).Mode);
    }

    [Fact]
    public void Idea_sessions_need_nothing_locally_and_the_foundry_resource_in_cloud_mode()
    {
        Assert.Null(RealSettings().IdeaBlocker);

        Assert.Equal("no FACTORY_FOUNDRY_RESOURCE (cloud mode)", RealSettings(("FACTORY_MODE", "cloud")).IdeaBlocker);
        Assert.Null(RealSettings(("FACTORY_MODE", "cloud"), ("FACTORY_FOUNDRY_RESOURCE", "fdy")).IdeaBlocker);
        Assert.Equal("FACTORY_MODE must be local or cloud", RealSettings(("FACTORY_MODE", "x")).IdeaBlocker);
    }

    [Fact]
    public void The_env_file_is_read_afresh_so_an_edit_shows_at_once()
    {
        var settings = RealSettings();
        Assert.Equal("claude-opus-5-5", settings.IdeaModel);

        Files.Put(Options.EnvFile, "FACTORY_IDEA_MODEL=\"claude-sonnet-5-5\"\nGITHUB_OWNER=\n");

        Assert.Equal("claude-sonnet-5-5", settings.IdeaModel);
        Assert.Null(settings.Env("GITHUB_OWNER"));
    }

    [Fact]
    public void Ideate_config_names_mode_provider_owner_and_deploys_and_never_a_key()
    {
        Settings.Env("GITHUB_OWNER").Returns("kamabery");
        Settings.Env("FACTORY_DEPLOYS").Returns("on");
        Settings.Env("FACTORY_MAX_JOBS").Returns("2");
        Settings.Env("FACTORY_MAX_PASSES").Returns("3");
        Settings.Env("ANTHROPIC_API_KEY").Returns("sk-secret");
        Settings.Mode.Returns("cloud");
        Settings.IdeaBlocker.Returns((string?)null);

        var body = Reads.IdeateConfig().Body;

        Assert.Equal("""{"enabled":true,"mode":"cloud","provider":"foundry","model":"claude-opus-5-5","owner":"kamabery","templatesRepo":null,"deploys":true,"maxJobs":2,"maxPasses":3}""", body);
        Assert.DoesNotContain("sk-secret", body);
    }

    [Fact]
    public void An_invalid_mode_has_no_provider()
    {
        Settings.Mode.Returns((string?)null);
        Settings.IdeaBlocker.Returns("FACTORY_MODE must be local or cloud");

        var config = JsonNode.Parse(Reads.IdeateConfig().Body)!;

        Assert.Equal((false, null, null), ((bool)config["enabled"]!, (string?)config["mode"], (string?)config["provider"]));
    }

    [Fact]
    public void Evals_list_every_job_file_newest_job_first_and_skip_the_rest()
    {
        Files.Put(Path.Combine(Home, "evals", "J-002.json"), """{"id":"J-002"}""");
        Files.Put(Path.Combine(Home, "evals", "J-010.json"), """{"id":"J-010"}""");
        Files.Put(Path.Combine(Home, "evals", "J-002.md"), "md");
        Files.Put(Path.Combine(Home, "evals", "notes.json"), "{}");

        Assert.Equal("""[{"id":"J-010"},{"id":"J-002"}]""", Reads.Evals().Body);
        Assert.Equal("[]", new ReadsApi(Factory, Paths, new MemoryFiles(), Settings, Procs, Board, Prototypes).Evals().Body);
    }

    [Fact]
    public void An_issue_that_is_held_is_not_sent_to_the_board()
    {
        Files.Put(Path.Combine(Home, "issues.json"), """{"issues":[{"id":"ISS-1","by":"J-1","jobs":[{"job":"J-1"},{"job":"J-2"}],"status":"open"},{"id":"ISS-2","by":"human","status":"open"}],"last":2}""");
        Assert.Equal("""{"issues":[{"id":"ISS-2","by":"human","status":"open"}],"last":2}""", Reads.Issues().Body);
    }

    [Fact]
    public void The_issues_are_the_file_an_empty_list_without_one_and_an_error_when_it_cannot_be_read()
    {
        Assert.Equal("""{"issues":[],"last":0}""", Reads.Issues().Body);
        Files.Put(Path.Combine(Home, "issues.json"), """{"issues":[{"id":"ISS-3","status":"open"}],"last":3}""");
        Assert.Equal("""{"issues":[{"id":"ISS-3","status":"open"}],"last":3}""", Reads.Issues().Body);
        Files.Put(Path.Combine(Home, "issues.json"), "[");
        Assert.Equal(500, Reads.Issues().Status);
    }

    [Fact]
    public void A_change_to_an_issue_is_the_commands_and_the_runners_own_are_refused()
    {
        Reads.ChangeIssue("""{"action":"add","text":"-It breaks","kind":"app","app":"o/shop","job":""}""");
        Reads.ChangeIssue("""{"action":"join","id":"ISS-2","into":"ISS-1"}""");
        Reads.ChangeIssue("""{"action":"dismiss","id":"ISS-1","reason":"not ours"}""");

        Factory.Received().Run("issue", "add", "-Text", "-It breaks", "-Kind", "app", "-App", "o/shop");
        Factory.Received().Run("issue", "join", "ISS-2", "ISS-1");
        Factory.Received().Run("issue", "dismiss", "ISS-1", "-Reason", "not ours");
        foreach (var action in new[] { "record", "import", "start", "proposed", "" }) Assert.Equal(400, Reads.ChangeIssue($$"""{"action":"{{action}}"}""").Status);
    }

    [Fact]
    public void The_checklist_is_every_item_on_or_off_and_what_waits_for_a_human()
    {
        Files.Put(Path.Combine(Home, "checklist.json"),
            """{"items":[{"name":"async","lookFor":"x","on":false}],"proposals":[{"id":"C-1","change":"remove","name":"async","reason":"noise","by":"J-071","at":"t"}]}""");

        var o = JsonNode.Parse(Reads.Checklist().Body)!;

        Assert.Equal((11, "C-1"), (o["items"]!.AsArray().Count, (string?)o["proposals"]![0]!["id"]));
        Assert.False((bool)o["items"]!.AsArray().Single(i => (string?)i!["name"] == "async")!["on"]!);
    }

    [Fact]
    public void A_checklist_that_cannot_be_read_is_an_error_not_an_empty_list()
    {
        Files.Put(Path.Combine(Home, "checklist.json"), "{ not json");

        Assert.Equal(500, Reads.Checklist().Status);
        Assert.Contains("cannot be read", Reads.Checklist().Body);
    }

    [Theory]
    [InlineData("""{"action":"add","name":"money","text":"A double","app":"o/r","reason":"it rounds"}""", "checklist|add|money|-Text|A double|-App|o/r|-Reason|it rounds")]
    [InlineData("""{"action":"add","name":"money","text":"A double","app":"","reason":null}""", "checklist|add|money|-Text|A double")]
    [InlineData("""{"action":"reword","name":"async","text":"y"}""", "checklist|reword|async|-Text|y")]
    [InlineData("""{"action":"off","name":"async"}""", "checklist|off|async")]
    [InlineData("""{"action":"accept","id":"C-1"}""", "checklist|accept|C-1")]
    public void A_checklist_change_is_the_commands(string body, string expected)
    {
        Factory.Run(Arg.Any<string[]>()).Returns(CallResult.Done(""));

        Assert.Equal(200, Reads.ChangeChecklist(body).Status);

        Factory.Received(1).Run(Arg.Is<string[]>(a => string.Join('|', a) == expected));
    }

    /// <summary>record reads a file of this machine: the runner's, never the browser's.</summary>
    [Theory]
    [InlineData("""{"action":"record","name":"J-001","text":"x"}""")]
    [InlineData("""{"name":"async"}""")]
    [InlineData("[]")]
    public void Any_other_checklist_action_is_refused(string body)
    {
        Assert.NotEqual(200, Reads.ChangeChecklist(body).Status);
        Factory.DidNotReceiveWithAnyArgs().Run(default!);
    }

    [Fact]
    public void Feedback_goes_through_a_temp_file_that_is_gone_afterwards()
    {
        string? seen = null;
        Factory.Run(Arg.Any<string[]>()).Returns(c => { var a = c.Arg<string[]>(); seen = File.ReadAllText(a[3]); return CallResult.Done("ok"); });

        var r = Reads.Feedback("J-003", "Rating: good\n\nnice");

        Assert.Equal(("""{"ok":true,"message":"feedback saved"}""", "Rating: good\n\nnice"), (r.Body, seen));
        Assert.False(File.Exists(Path.Combine(Home, "feedback-4242.md")));
    }

    [Fact]
    public void Repos_is_list_repos_json_as_is_or_its_refusal()
    {
        Factory.Run("list-repos").Returns(CallResult.Done("""["a/b"]"""));
        Assert.Equal((200, """["a/b"]"""), (Reads.Repos().Status, Reads.Repos().Body));

        Factory.Run("list-repos").Returns(CallResult.Refuse("no GitHub App is set up; run factory init"));
        Assert.Equal(409, Reads.Repos().Status);
    }

    [Fact]
    public void Sessions_lists_every_open_session_with_its_summary_fields_only()
    {
        Files.Put(Path.Combine(Home, "sessions", "S-002", "session.json"), """{"id":"S-002","status":"idle","target":"a/b","text":"x","pending":{"id":"t","name":"submit_prototype"}}""");
        Files.Put(Path.Combine(Home, "sessions", "S-001", "session.json"), """{"id":"S-001","status":"closed"}""");
        Files.Put(Path.Combine(Home, "sessions", "S-003", "chat.json"), "{}");

        Assert.Equal("""[{"id":"S-002","target":"a/b","text":"x","status":"idle","idea":null,"bootstrap":null,"costUsd":null,"newTarget":null,"notices":null,"kind":null,"from":null,"feature":null,"pending":"submit_prototype","phase":{"name":"brief"}}]""", Reads.Sessions().Body);
    }

    [Fact]
    public void Purge_and_abandon_are_one_call_each()
    {
        Reads.Purge();
        Reads.AbandonIdea("I-004");

        Factory.Received().Run("purge");
        Factory.Received().Run("idea-abandon", "I-004");
    }

    [Fact]
    public void State_files_never_leave_the_state_dir_and_the_board_and_events_refresh_first()
    {
        var files = new StaticFiles(Paths, Cache, Opts);

        Assert.Equal(Path.Combine(Home, "jobs", "J-001", "run-1.jsonl"), files.State("jobs/J-001/run-1.jsonl").FilePath);
        Assert.Equal(400, files.State("../outside.txt").Status);
        files.State("board.json");
        files.State("events.jsonl");
        files.State("canary.json");

        Cache.Received(1).Board();
        Cache.Received(1).Events();
        Cache.Received(1).Canary();
    }

    [Fact]
    public void The_index_and_the_spa_bundle_come_from_the_dashboard_folder_and_never_leave_it()
    {
        Options.DashboardDir = Path.Combine(Home, "dashboard");
        var files = new StaticFiles(Paths, Cache, Opts);

        Assert.Equal(Path.Combine(Home, "dashboard", "index.html"), files.Index().FilePath);
        Assert.Equal(Path.Combine(Home, "dashboard", "assets", "index-abc.js"), files.Assets("index-abc.js").FilePath);
        Assert.Equal(400, files.Assets("../index.html").Status);
    }

    [Theory]
    [InlineData("manifest.webmanifest")]
    [InlineData("sw.js")]
    [InlineData("icon-192.png")]
    [InlineData("icon-512.png")]
    public void The_installable_apps_files_come_from_the_dashboard_folder(string name)
    {
        // Spec 25: the manifest, the service worker and the icons, and nothing else at the root.
        Options.DashboardDir = Path.Combine(Home, "dashboard");
        Assert.Equal(Path.Combine(Home, "dashboard", name), new StaticFiles(Paths, Cache, Opts).App(name).FilePath);
    }

    [Fact]
    public void The_app_types_are_a_manifest_and_a_png()
    {
        Assert.Equal("application/manifest+json", global::Factory.Server.ReplyWriter.TypeOf("x.webmanifest"));
        Assert.Equal("image/png", global::Factory.Server.ReplyWriter.TypeOf("x.png"));
    }
}
