using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary><c>factory query telemetry &lt;id&gt; -File &lt;kql&gt;</c> (spec 27): one read-only query of a preview's Application Insights.</summary>
public class QueryTelemetryCommandTests : CommandTestBase
{
    private static readonly string Temp = Path.Combine(Path.GetTempPath(), "query-tmp");
    private const string Answer = """{"tables":[{"name":"PrimaryResult","columns":[{"name":"name"},{"name":"n"}],"rows":[["GET Items",3],["GET Items/{id}",1]]}]}""";

    private readonly IHcpClient _hcp = Substitute.For<IHcpClient>();
    private readonly IToolRunner _tools = Substitute.For<IToolRunner>();
    private readonly Dictionary<string, string?> _outs = new() { ["application_insights_app_id"] = "app-1" };
    private readonly List<string> _bodies = [];

    public QueryTelemetryCommandTests()
    {
        _hcp.Outputs(default!, default!).ReturnsForAnyArgs(_outs);
        Files.Put("q.kql", "requests | take 2");
        _tools.Az(default!).ReturnsForAnyArgs(c =>
        {
            if (c.Arg<IReadOnlyList<string>>() is { } args) _bodies.Add(Files.Text(args[args.ToList().IndexOf("--body") + 1][1..]) ?? "");
            return new ToolResult(0, Answer);
        });
    }

    private QueryTelemetryCommand Sut => new(_hcp, _tools, Files, Options.Create(new FactoryOptions { TempPath = Temp }));

    private static FakeSession Up(string status = "up") =>
        FakeSession.With(Jobs.New("J-001", "sre", target: "o/todo").With("deploy", new JsonObject { ["workspaceId"] = "ws-1", ["status"] = status }));

    [Fact]
    public void Posts_the_files_KQL_to_the_query_API_and_prints_the_rows_as_objects()
    {
        var s = Up();

        var r = Sut.Run(Args("query", "telemetry", "J-001", "-File", "q.kql"), s);

        Assert.Equal(0, r.ExitCode);
        _tools.Received(1).Az(Arg.Is<IReadOnlyList<string>>(a => string.Join(' ', a).StartsWith(
            "rest --method post --resource https://api.applicationinsights.io --url https://api.applicationinsights.io/v1/apps/app-1/query --body @",
            StringComparison.Ordinal)));
        Assert.Equal("requests | take 2", PsJsonReader.Text(JsonNode.Parse(_bodies.Single())!["query"]));
        var rows = JsonNode.Parse(string.Join('\n', r.Out))!.AsArray();
        Assert.Equal(2, rows.Count);
        Assert.Equal("GET Items", PsJsonReader.Text(rows[0]!["name"]));
        Assert.Equal(3, (int)rows[0]!["n"]!);
        Assert.Empty(Files.Files(Temp));
        Assert.Equal(1, s.Unlocks);
        Assert.Empty(s.Events);
    }

    [Fact]
    public void An_az_failure_exits_1_with_its_first_line()
    {
        _tools.Az(default!).ReturnsForAnyArgs(new ToolResult(1, "ERROR: (BadArgumentError) syntax\nmore"));

        var r = Sut.Run(Args("query", "telemetry", "J-001", "-File", "q.kql"), Up());

        Assert.Equal((1, "query failed: ERROR: (BadArgumentError) syntax"), (r.ExitCode, r.Out.Single()));
        Assert.Empty(Files.Files(Temp));
    }

    [Theory]
    [InlineData(new[] { "query", "telemetry", "J-001" }, "query refused: usage: factory query telemetry <J-NNN> -File <kql>")]
    [InlineData(new[] { "query", "other", "J-001", "-File", "q.kql" }, "query refused: usage: factory query telemetry <J-NNN> -File <kql>")]
    [InlineData(new[] { "query", "telemetry", "J-001", "-File", "none.kql" }, "query telemetry refused: no file none.kql")]
    public void Usage_and_a_missing_file_are_refused(string[] args, string message)
    {
        Assert.Equal(message, Assert.Throws<FactoryException>(() => Sut.Run(Args(args), Up())).Message);
        _tools.DidNotReceiveWithAnyArgs().Az(default!);
    }

    [Fact]
    public void A_job_with_no_live_preview_is_refused()
    {
        Assert.Equal("query telemetry refused: J-001 has no live preview",
            Assert.Throws<FactoryException>(() => Sut.Run(Args("query", "telemetry", "J-001", "-File", "q.kql"), Up("destroyed"))).Message);
    }

    [Fact]
    public void A_workspace_without_application_insights_is_refused()
    {
        _outs.Remove("application_insights_app_id");

        Assert.Equal("query telemetry refused: J-001's workspace has no application_insights_app_id",
            Assert.Throws<FactoryException>(() => Sut.Run(Args("query", "telemetry", "J-001", "-File", "q.kql"), Up())).Message);
        _tools.DidNotReceiveWithAnyArgs().Az(default!);
    }
}
