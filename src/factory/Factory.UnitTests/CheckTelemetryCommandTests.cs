using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary><c>factory check telemetry &lt;id&gt;</c> (spec 26): deploy step 7b re-run by hand against a job's live preview.</summary>
public class CheckTelemetryCommandTests : CommandTestBase
{
    private readonly IPreviewState _state = Substitute.For<IPreviewState>();
    private readonly ITelemetryProof _telemetry = Substitute.For<ITelemetryProof>();
    private readonly Dictionary<string, string?> _outs = new() { ["react_url"] = "https://web", ["api_url"] = "https://api", ["application_insights_app_id"] = "app-1" };

    public CheckTelemetryCommandTests()
    {
        _state.Outputs(default!, default!, default!).ReturnsForAnyArgs(_outs);
        _telemetry.Prove(default!, default, default!, default!).ReturnsForAnyArgs(c =>
        {
            c.ArgAt<List<string>?>(3)?.AddRange(["app: app-1", "pass in 30s"]);
            return TelemetryOutcome.Pass;
        });
    }

    private CheckTelemetryCommand Sut => new(_state, _telemetry, Paths);

    private static FakeSession Up(string status = "up") =>
        FakeSession.With(Jobs.New("J-001", "approve", target: "o/todo").With("deploy", new JsonObject { ["status"] = status }));

    [Fact]
    public void Is_the_board_side_of_check_and_the_file_check_leaves_telemetry_to_it()
    {
        IStandaloneCommand file = new CheckCommand(new CliEnvironment(new Dictionary<string, string?>(), "w", "\n", "a", "t", "b"), Files, Substitute.For<IGitClient>());

        Assert.Equal("check", Sut.Name);
        Assert.False(file.Accepts(["telemetry", "J-001"]));
        Assert.False(file.Accepts(["TELEMETRY", "J-001"]));
        Assert.True(file.Accepts(["file", "a.md"]));
        Assert.True(file.Accepts([]));
    }

    [Fact]
    public void A_pass_prints_the_steps_lines_then_the_outcome_and_writes_nothing_to_the_board()
    {
        var s = Up();

        var r = Sut.Run(Args("check", "telemetry", "J-001"), s);

        Assert.Equal(0, r.ExitCode);
        Assert.Equal(["app: app-1", "pass in 30s", "telemetry: pass"], r.Out);
        _state.Received(1).Outputs("o/todo", "j001", Arg.Is<IReadOnlyCollection<string>>(a => a.Contains("qa_password")));
        _telemetry.Received(1).Prove(_outs, Arg.Is<JsonObject?>(u => (string?)u!["frontend"] == "https://web"), JobFile("J-001", "telemetry"), Arg.Any<List<string>>());
        Assert.Equal(1, s.Unlocks);
        Assert.Empty(s.Events);
    }

    // Spec 27: the SRE agent proves the job's own pages.
    [Fact]
    public void Read_proves_the_named_page_instead_of_the_trace_page()
    {
        _outs["trace_page_path"] = "/items";

        Assert.Equal(0, Sut.Run(Args("check", "telemetry", "J-001", "-Read", "/notes"), Up()).ExitCode);

        _telemetry.Received(1).Prove(Arg.Is<IReadOnlyDictionary<string, string?>>(o => o["trace_page_path"] == "/notes" && o["application_insights_app_id"] == "app-1"),
            Arg.Any<JsonObject?>(), Arg.Any<string>(), Arg.Any<List<string>>());
        Assert.Equal("/items", _outs["trace_page_path"]);
    }

    // Git Bash rewrites an argument starting with / into a Windows path, so the SRE agent writes the page without it.
    [Fact]
    public void Read_without_its_leading_slash_gets_one()
    {
        Assert.Equal(0, Sut.Run(Args("check", "telemetry", "J-001", "-Read", "notes/3"), Up()).ExitCode);

        _telemetry.Received(1).Prove(Arg.Is<IReadOnlyDictionary<string, string?>>(o => o["trace_page_path"] == "/notes/3"),
            Arg.Any<JsonObject?>(), Arg.Any<string>(), Arg.Any<List<string>>());
    }

    [Theory]
    [InlineData("C:/Program Files/Git/notes")]
    [InlineData(@"D:\notes")]
    public void Read_of_a_path_Git_Bash_rewrote_is_refused_with_how_to_write_it(string read)
    {
        Assert.Equal($"check telemetry refused: -Read '{read}' is a file path, not a page (Git Bash rewrites a leading /): write it without the /, as -Read notes",
            Assert.Throws<FactoryException>(() => Sut.Run(Args("check", "telemetry", "J-001", "-Read", read), Up())).Message);
        _telemetry.DidNotReceiveWithAnyArgs().Prove(default!, default, default!, default!);
    }

    [Fact]
    public void A_skip_exits_0_and_a_miss_exits_1()
    {
        _telemetry.Prove(default!, default, default!, default!).ReturnsForAnyArgs(TelemetryOutcome.Skipped("no trace_page_path"));
        var skip = Sut.Run(Args("check", "telemetry", "J-001"), Up());
        Assert.Equal((0, "telemetry: skipped: no trace_page_path"), (skip.ExitCode, skip.Out[^1]));

        _telemetry.Prove(default!, default, default!, default!).ReturnsForAnyArgs(TelemetryOutcome.Miss("no request reached Application Insights app-1 in 600s"));
        var miss = Sut.Run(Args("check", "telemetry", "J-001"), Up());
        Assert.Equal((1, "telemetry: miss: no request reached Application Insights app-1 in 600s"), (miss.ExitCode, miss.Out[^1]));
    }

    [Theory]
    [InlineData("destroyed")]
    [InlineData("failed")]
    public void A_job_with_no_live_preview_is_refused(string status)
    {
        var e = Assert.Throws<FactoryException>(() => Sut.Run(Args("check", "telemetry", "J-001"), Up(status)));

        Assert.Equal("check telemetry refused: J-001 has no live preview", e.Message);
        _telemetry.DidNotReceiveWithAnyArgs().Prove(default!, default, default!, default!);
    }

    [Fact]
    public void A_job_that_never_deployed_is_refused()
    {
        var s = FakeSession.With(Jobs.New("J-001", "build", target: "o/todo"));

        Assert.Equal("check telemetry refused: J-001 has no live preview",
            Assert.Throws<FactoryException>(() => Sut.Run(Args("check", "telemetry", "J-001"), s)).Message);
    }

    [Fact]
    public void Anything_but_telemetry_and_an_id_is_a_usage_refusal()
    {
        Assert.Equal("check refused: usage: factory check telemetry <J-NNN> [-Read <path>]",
            Assert.Throws<FactoryException>(() => Sut.Run(Args("check", "telemetry"), Up())).Message);
        Assert.Equal("check refused: usage: factory check telemetry <J-NNN> [-Read <path>]",
            Assert.Throws<FactoryException>(() => Sut.Run(Args("check", "other", "J-001"), Up())).Message);
    }
}
