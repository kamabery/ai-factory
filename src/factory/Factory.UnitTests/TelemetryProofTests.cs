using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>Deploy step 7b, the telemetry proof (spec 26): the read step, then App Insights polled for a request.</summary>
public class TelemetryProofTests : CommandTestBase
{
    private const string NoRow = """{"tables":[{"name":"PrimaryResult","columns":[{"name":"timestamp"},{"name":"operation_Id"},{"name":"name"},{"name":"resultCode"},{"name":"cloud_RoleName"}],"rows":[]}]}""";
    private const string Row = """{"tables":[{"name":"PrimaryResult","columns":[{"name":"timestamp"},{"name":"operation_Id"},{"name":"name"},{"name":"resultCode"},{"name":"cloud_RoleName"}],"rows":[["2026-11-10T12:01:00Z","op-1","GET Items/Index","200","api"]]}]}""";
    private const string TraceCols = """{"name":"timestamp"},{"name":"severityLevel"},{"name":"message"},{"name":"entityType"},{"name":"entityId"},{"name":"endUser"}""";
    private const string TraceRow = """{"tables":[{"name":"PrimaryResult","columns":[""" + TraceCols + """],"rows":[["2026-11-10T12:01:01Z",1,"Item not found","Item","0","oid-1"]]}]}""";
    private const string NoTrace = """{"tables":[{"name":"PrimaryResult","columns":[""" + TraceCols + """],"rows":[]}]}""";
    private static readonly string Temp = Path.Combine(Path.GetTempPath(), "telemetry-tmp");

    private readonly IToolRunner _tools = Substitute.For<IToolRunner>();
    private readonly FakePause _pause;
    private readonly DeployOptions _o = new();
    private readonly Dictionary<string, string?> _outs = new()
    {
        ["application_insights_app_id"] = "app-1", ["trace_page_path"] = "/items", ["qa_user"] = "qa@x.test", ["qa_password"] = "pw-1",
    };
    private readonly JsonObject _urls = new() { ["frontend"] = "https://web" };
    private readonly List<string> _bodies = [];

    public TelemetryProofTests()
    {
        _pause = new FakePause(Clock);
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(0, "step: signed in: Sign out is showing\nstep: read /items 200\nstep: miss /api/items/0 404"));
        Answer(_ => new ToolResult(0, Row), _ => new ToolResult(0, TraceRow));
    }

    /// <summary>Az answers the request query with <paramref name="requests"/> and the traces query with <paramref name="traces"/>.</summary>
    private void Answer(Func<string, ToolResult> requests, Func<string, ToolResult> traces) =>
        // The body file is read as az would read it, before the proof deletes it.
        _tools.Az(default!).ReturnsForAnyArgs(c =>
        {
            // Null while a test re-stubs Az (NSubstitute calls the old handler then).
            if (c.Arg<IReadOnlyList<string>>() is not { } args) return new ToolResult(0, Row);
            var body = Files.Text(args[args.ToList().IndexOf("--body") + 1][1..]) ?? "";
            _bodies.Add(body);
            return body.Contains("traces", StringComparison.Ordinal) ? traces(body) : requests(body);
        });

    private TelemetryProof Sut => new(_tools, Files, _pause, Clock, Options.Create(_o), Options.Create(new FactoryOptions { TempPath = Temp }));

    private TelemetryOutcome Prove(List<string>? lines = null) => Sut.Prove(_outs, _urls, "shots", lines ?? []);

    [Theory]
    [InlineData("application_insights_app_id", "no application_insights_app_id")]
    [InlineData("trace_page_path", "no trace_page_path")]
    public void A_workspace_without_an_output_is_skipped_and_nothing_runs(string missing, string reason)
    {
        _outs.Remove(missing);
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Skipped(reason), Prove(lines));
        Assert.Equal([$"skipped: {reason}"], lines);
        _tools.DidNotReceiveWithAnyArgs().Signin(default!, default!);
        _tools.DidNotReceiveWithAnyArgs().Az(default!);
    }

    [Fact]
    public void A_preview_without_a_front_end_is_skipped()
    {
        Assert.Equal(TelemetryOutcome.Skipped("no front end"), Sut.Prove(_outs, new JsonObject { ["frontend"] = null }, "shots", []));
        Assert.Equal(TelemetryOutcome.Skipped("no front end"), Sut.Prove(_outs, null, "shots", []));
    }

    [Fact]
    public void The_read_step_signs_in_as_the_QA_user_and_reads_the_trace_page_the_password_on_stdin_only()
    {
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Pass, Prove(lines));
        _tools.Received(1).Signin(Arg.Is<IReadOnlyList<string>>(a => string.Join(' ', a)
            == "--url https://web --user qa@x.test --shots shots --seconds 120 --read /items"), "pw-1");
        Assert.Contains("step: read /items 200", lines);
        Assert.DoesNotContain(lines, l => l.Contains("pw-1", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_QA_user_the_read_step_runs_signed_out()
    {
        _outs.Remove("qa_user");
        _outs.Remove("qa_password");

        Assert.Equal(TelemetryOutcome.Pass, Prove());
        _tools.Received(1).Signin(Arg.Is<IReadOnlyList<string>>(a => string.Join(' ', a)
            == "--url https://web --shots shots --seconds 120 --read /items"), "");
    }

    [Fact]
    public void A_read_step_that_fails_is_a_miss_and_nothing_is_queried()
    {
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(1, "step: signed in\nerror: GET /api/items answered 500"));
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Miss("read step: GET /api/items answered 500"), Prove(lines));
        Assert.Contains("error: GET /api/items answered 500", lines);
        _tools.DidNotReceiveWithAnyArgs().Az(default!);
    }

    [Fact]
    public void A_read_step_that_dies_without_an_error_line_gives_its_exit_code()
    {
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(2, ""));

        Assert.Equal(TelemetryOutcome.Miss("read step: exited 2"), Prove());
    }

    [Fact]
    public void The_query_goes_through_az_rest_to_the_apps_query_api_with_the_KQL_from_a_minute_before_the_read()
    {
        Assert.Equal(TelemetryOutcome.Pass, Prove());

        _tools.Received(2).Az(Arg.Is<IReadOnlyList<string>>(a => string.Join(' ', a).StartsWith(
            "rest --method post --resource https://api.applicationinsights.io --url https://api.applicationinsights.io/v1/apps/app-1/query --body @",
            StringComparison.Ordinal)));
        var query = PsJsonReader.Text(JsonNode.Parse(_bodies[0])!["query"]);
        Assert.Equal("requests | where timestamp > datetime(2026-11-10T11:59:00Z) and url has \"items\" | project timestamp, operation_Id, name, resultCode, cloud_RoleName | take 1", query);
        Assert.Empty(Files.Files(Temp));
    }

    // Spec 42: an app whose resource is on its main page names it apart from the page (J-068).
    [Fact]
    public void A_named_resource_is_what_the_read_step_and_the_query_ask_for()
    {
        _outs["trace_page_path"] = "/";
        _outs["trace_resource"] = "Tasks";

        Assert.Equal(TelemetryOutcome.Pass, Prove());

        _tools.Received(1).Signin(Arg.Is<IReadOnlyList<string>>(a => string.Join(' ', a)
            == "--url https://web --user qa@x.test --shots shots --seconds 120 --read / --resource Tasks"), "pw-1");
        Assert.Contains("url has \"Tasks\"", PsJsonReader.Text(JsonNode.Parse(_bodies[0])!["query"]));
    }

    [Theory]
    [InlineData("/", null, "trace_page_path / names no API resource: set the trace_resource output in IaC/outputs.tf to the one the page reads")]
    [InlineData("/?view=all", "", "trace_page_path /?view=all names no API resource: set the trace_resource output in IaC/outputs.tf to the one the page reads")]
    [InlineData("/", "api/Tasks", "trace_resource 'api/Tasks' is not one path segment (letters, digits, - and _)")]
    [InlineData("/items", "x\" or true", "trace_resource 'x\" or true' is not one path segment (letters, digits, - and _)")]
    public void A_page_that_names_no_resource_is_a_miss_at_once(string page, string? resource, string why)
    {
        _outs["trace_page_path"] = page;
        _outs["trace_resource"] = resource;
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Miss(why), Prove(lines));
        Assert.Equal(TelemetryOutcome.Miss(why), Sut.ProveEvent(_outs, _urls, "shots", "todo.completed.v1", "w.json", []));
        Assert.Contains($"miss: {why}", lines);
        _tools.DidNotReceiveWithAnyArgs().Signin(default!, default!);
        _tools.DidNotReceiveWithAnyArgs().Az(default!);
    }

    [Theory]
    [InlineData("/items", "items")]
    [InlineData("/Notes/", "Notes")]
    [InlineData("/app/widgets?view=all", "widgets")]
    public void The_resource_is_the_trace_pages_last_segment(string page, string resource)
    {
        Assert.Equal(resource, TelemetryProof.Resource(page));
    }

    [Fact]
    public void A_row_on_a_later_poll_passes_after_polling_every_30_seconds()
    {
        var answers = new Queue<ToolResult>([new(0, NoRow), new(1, "ERROR: (InsufficientAccessError) not allowed\nmore"), new(0, Row)]);
        Answer(_ => answers.Dequeue(), _ => new ToolResult(0, TraceRow));
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Pass, Prove(lines));
        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30)], _pause.Sleeps);
        Assert.Equal(
            ["app: app-1", "step: signed in: Sign out is showing", "step: read /items 200", "step: miss /api/items/0 404",
             "poll 1: no request yet", "poll 2: az failed: ERROR: (InsufficientAccessError) not allowed",
             "poll 3: request op-1 GET Items/Index 200 (api)", "poll 4: traces 1", "log: Item not found (entity Item 0, enduser)",
             "pass in 60s"],
            lines);
    }

    [Fact]
    public void No_row_by_FACTORY_TELEMETRY_SECONDS_is_a_miss()
    {
        _o.TelemetrySeconds = "90";
        _tools.Az(default!).ReturnsForAnyArgs(new ToolResult(0, NoRow));
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Miss("no request reached Application Insights app-1 in 90s"), Prove(lines));
        Assert.Equal(4, lines.Count(l => l.EndsWith("no request yet", StringComparison.Ordinal)));
        Assert.Contains("miss after 90s", lines);
        Assert.Empty(Files.Files(Temp));
    }

    // Canary 44: a miss said nothing about whether the resource got no requests at all or only other ones.
    private void AnswerPollsWithNoRowAndTheSummaryWith(ToolResult summary) =>
        _tools.Az(default!).ReturnsForAnyArgs(c =>
        {
            if (c.Arg<IReadOnlyList<string>>() is not { } args) return new ToolResult(0, NoRow);
            var body = Files.Text(args[args.ToList().IndexOf("--body") + 1][1..]) ?? "";
            _bodies.Add(body);
            return body.Contains("summarize", StringComparison.Ordinal) ? summary : new ToolResult(0, NoRow);
        });

    [Fact]
    public void A_miss_then_logs_every_request_that_did_arrive_since_the_start()
    {
        _o.TelemetrySeconds = "0";
        AnswerPollsWithNoRowAndTheSummaryWith(new ToolResult(0,
            """{"tables":[{"name":"PrimaryResult","columns":[{"name":"name"},{"name":"cloud_RoleName"},{"name":"n"}],"rows":[["GET /health","api",3],["GET auth/config","api",1]]}]}"""));
        var lines = new List<string>();

        Assert.Equal("miss", Prove(lines).Status);
        Assert.Equal(["poll 1: no request yet", "miss after 0s", "arrived: 3 GET /health (api)", "arrived: 1 GET auth/config (api)"], lines[^4..]);
        Assert.Equal(
            "requests | where timestamp > datetime(2026-11-10T11:59:00Z) | summarize n = count() by name, cloud_RoleName | order by n desc | take 10",
            PsJsonReader.Text(JsonNode.Parse(_bodies[^1])!["query"]));
        Assert.Empty(Files.Files(Temp));
    }

    [Fact]
    public void A_miss_with_nothing_arrived_says_so()
    {
        _o.TelemetrySeconds = "0";
        AnswerPollsWithNoRowAndTheSummaryWith(new ToolResult(0,
            """{"tables":[{"name":"PrimaryResult","columns":[{"name":"name"},{"name":"cloud_RoleName"},{"name":"n"}],"rows":[]}]}"""));
        var lines = new List<string>();

        Prove(lines);
        Assert.Equal("arrived: nothing", lines[^1]);
    }

    [Fact]
    public void A_summary_that_fails_is_logged_and_the_miss_stands()
    {
        _o.TelemetrySeconds = "0";
        AnswerPollsWithNoRowAndTheSummaryWith(new ToolResult(1, "ERROR: throttled\nmore"));
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Miss("no request reached Application Insights app-1 in 0s"), Prove(lines));
        Assert.Equal("arrived: az failed: ERROR: throttled", lines[^1]);
    }

    [Fact]
    public void The_wait_defaults_to_600_seconds()
    {
        _tools.Az(default!).ReturnsForAnyArgs(new ToolResult(0, NoRow));

        Assert.Equal("miss", Prove().Status);
        Assert.Equal(TimeSpan.FromSeconds(600), TimeSpan.FromTicks(_pause.Sleeps.Sum(s => s.Ticks)));
    }

    [Fact]
    public void An_answer_that_is_not_the_query_APIs_json_is_logged_as_an_az_failure()
    {
        _o.TelemetrySeconds = "0";
        _tools.Az(default!).ReturnsForAnyArgs(new ToolResult(0, "not json"));
        var lines = new List<string>();

        Assert.Equal("miss", Prove(lines).Status);
        Assert.Contains("poll 1: az failed: not json", lines);
    }

    // Spec 27: the list logs at Debug, so logs are proven by the miss read's not-found, logged at Information.
    [Fact]
    public void The_traces_query_asks_for_the_log_under_the_miss_reads_request()
    {
        Assert.Equal(TelemetryOutcome.Pass, Prove());

        Assert.Equal(
            "let op = toscalar(requests | where timestamp > datetime(2026-11-10T11:59:00Z) and url endswith \"/items/0\""
            + " | top 1 by timestamp desc | project operation_Id); traces | where operation_Id == op"
            + " | project timestamp, severityLevel, message, entityType = tostring(customDimensions[\"entity.type\"]),"
            + " entityId = tostring(customDimensions[\"entity.id\"]),"
            + " endUser = coalesce(tostring(customDimensions[\"enduser.id\"]), user_AuthenticatedId) | take 20",
            PsJsonReader.Text(JsonNode.Parse(_bodies[1])!["query"]));
    }

    // Canary 49: the log arrived but the proof said only "traces 2", and the preview was gone before anyone could look.
    [Fact]
    public void A_logs_miss_prints_the_rows_of_its_last_poll()
    {
        _o.TelemetrySeconds = "30";
        Answer(_ => new ToolResult(0, Row), _ => new ToolResult(0, Traces("""[["t",1,"Item not found","Item","0",""],["t",0,"Listed","","",""]]""")));
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Miss("no enduser.id on the signed-in log"), Prove(lines));
        Assert.Equal(["row: Item not found (severity 1, entity.type Item, entity.id 0, enduser.id -)",
            "row: Listed (severity 0, entity.type -, entity.id -, enduser.id -)"],
            lines.Where(l => l.StartsWith("row: ", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("/api/items/0", "/items/0")]
    [InlineData("/Notes/0", "/Notes/0")]
    public void The_miss_path_is_its_last_two_segments(string path, string miss)
    {
        Assert.Equal(miss, TelemetryProof.MissPath(path));
    }

    [Fact]
    public void A_log_on_a_later_poll_passes()
    {
        var answers = new Queue<ToolResult>([new(0, NoTrace), new(0, TraceRow)]);
        Answer(_ => new ToolResult(0, Row), _ => answers.Dequeue());
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Pass, Prove(lines));
        Assert.Equal(["poll 1: request op-1 GET Items/Index 200 (api)", "poll 2: traces 0", "poll 3: traces 1",
            "log: Item not found (entity Item 0, enduser)", "pass in 30s"], lines[^5..]);
        Assert.Equal([TimeSpan.FromSeconds(30)], _pause.Sleeps);
    }

    [Theory]
    [InlineData("[]", "no log under the miss read's request")]
    [InlineData("""[["t",1,"Listed 3 items","Item","","oid-1"],["t",1,"Item not found","","0","oid-1"]]""", "no log with entity.id 0 and entity.type")]
    [InlineData("""[["t",1,"Item not found","Item","0",""]]""", "no enduser.id on the signed-in log")]
    public void No_qualifying_log_by_the_deadline_is_a_miss_that_says_what_was_missing(string rows, string why)
    {
        _o.TelemetrySeconds = "60";
        Answer(_ => new ToolResult(0, Row), _ => new ToolResult(0, Traces(rows)));
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Miss(why), Prove(lines));
        Assert.Contains("miss after 60s", lines);
        Assert.Empty(Files.Files(Temp));
    }

    private static string Traces(string rows) => """{"tables":[{"name":"PrimaryResult","columns":[""" + TraceCols + """],"rows":""" + rows + "}]}";

    [Fact]
    public void Signed_out_a_log_without_enduser_passes()
    {
        _outs.Remove("qa_user");
        _outs.Remove("qa_password");
        Answer(_ => new ToolResult(0, Row), _ => new ToolResult(0, Traces("""[["t",1,"Item not found","Item","0",""]]""")));
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Pass, Prove(lines));
        Assert.Contains("log: Item not found (entity Item 0)", lines);
    }

    [Fact]
    public void Without_a_miss_read_the_logs_proof_is_skipped_and_the_request_passes()
    {
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(0, "step: read /items 200: no /api/ call from the browser"));
        var lines = new List<string>();

        Assert.Equal(TelemetryOutcome.Pass, Prove(lines));
        Assert.Contains("traces: skipped: no /api/ call from the browser", lines);
        Assert.DoesNotContain(_bodies, b => b.Contains("traces", StringComparison.Ordinal));
    }

    [Fact]
    public void The_outcome_prints_as_the_commands_last_line()
    {
        Assert.Equal("telemetry: pass", TelemetryOutcome.Pass.ToString());
        Assert.Equal("telemetry: miss: why", TelemetryOutcome.Miss("why").ToString());
        Assert.Equal("telemetry: skipped: no front end", TelemetryOutcome.Skipped("no front end").ToString());
    }

    // Spec 29: one integration event, its producer and its consumer, in the trace of the CLI's own write.
    private const string Type = "todo.completed.v1";

    private static string Spans(params string[] rows) => """{"tables":[{"name":"PrimaryResult","columns":[{"name":"itemType"},{"name":"eventId"},{"name":"name"},{"name":"cloud_RoleName"}],"rows":["""
        + string.Join(",", rows) + "]}]}";
    private const string Producer = """["dependency","e-1","todo.completed.v1 publish","events"]""";
    private const string Consumer = """["request","e-1","todo.completed.v1 process","func"]""";

    private TelemetryOutcome ProveEvent(List<string> lines, params string[] answers)
    {
        var n = 0;
        Answer(_ => new ToolResult(0, answers[Math.Min(n++, answers.Length - 1)]), _ => new ToolResult(0, NoTrace));
        return Sut.ProveEvent(_outs, _urls, "shots", Type, "w.json", lines);
    }

    [Fact]
    public void An_event_passes_when_its_producer_and_consumer_share_the_writes_trace()
    {
        IReadOnlyList<string> args = [];
        _tools.Signin(default!, default!).ReturnsForAnyArgs(c => { args = c.Arg<IReadOnlyList<string>>(); return new ToolResult(0, "step: write POST /api/events/todos 201"); });
        List<string> lines = [];

        var outcome = ProveEvent(lines, Spans(), Spans(Producer), Spans(Producer, Consumer, Consumer));

        Assert.Equal(TelemetryOutcome.Pass, outcome);
        Assert.Equal("--url https://web --user qa@x.test --shots shots --seconds 120 --read /items --writes w.json --trace", string.Join(' ', args.SkipLast(1)));
        Assert.Matches("^[0-9a-f]{32}$", args[^1]);
        Assert.Contains($"operation_Id == \\u0022{args[^1]}\\u0022", _bodies[^1]);
        Assert.Contains("cloudevents.event_type", _bodies[^1]);
        Assert.Contains(Type, _bodies[^1]);
        Assert.Contains("step: write POST /api/events/todos 201", lines);
        Assert.Contains($"event: {Type} e-1: events -> func", lines);
        Assert.Equal(2, _pause.Sleeps.Count);
    }

    [Theory]
    [InlineData("", "no producer span for todo.completed.v1 in trace ")]
    [InlineData(Consumer, "no producer span for todo.completed.v1 in trace ")]
    [InlineData(Producer, "no consumer span for todo.completed.v1 e-1 in trace ")]
    [InlineData(Producer + "," + """["request","e-2","x","func"]""", "no consumer span for todo.completed.v1 e-1 in trace ")]
    public void An_event_missing_an_end_is_a_miss_that_names_it_and_lists_what_arrived(string rows, string why)
    {
        _o.TelemetrySeconds = "60";
        List<string> lines = [];

        var outcome = ProveEvent(lines, rows.Length == 0 ? Spans() : Spans(rows));

        Assert.Equal("miss", outcome.Status);
        Assert.StartsWith($"telemetry: miss: {why}", outcome.ToString());
        Assert.Equal(rows.Contains("e-1", StringComparison.Ordinal), lines.Any(l => l.StartsWith("row: ", StringComparison.Ordinal) && l.Contains("e-1")));
    }

    [Fact]
    public void An_event_whose_write_fails_is_a_miss_and_one_with_no_front_end_is_skipped()
    {
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(1, "error: write POST /api/events/todos answered 500"));

        Assert.Equal(TelemetryOutcome.Miss("read step: write POST /api/events/todos answered 500"), ProveEvent([], Spans()));
        Assert.Equal(TelemetryOutcome.Skipped("no front end"), Sut.ProveEvent(_outs, null, "shots", Type, "w.json", []));
        Assert.Empty(_bodies);
    }

    [Fact]
    public void An_event_query_that_fails_is_logged_and_retried()
    {
        List<string> lines = [];

        Assert.Equal(TelemetryOutcome.Pass, ProveEvent(lines, "not json", Spans(Producer, Consumer)));
        Assert.Contains(lines, l => l.StartsWith("poll 1: az failed: ", StringComparison.Ordinal));
    }
}
