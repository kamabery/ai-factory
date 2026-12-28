using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary><c>factory screens &lt;id&gt; -File &lt;json&gt;</c> (spec 38): the live preview and the prototype, side by side.</summary>
public class ScreensCommandTests : CommandTestBase
{
    private const string List = """[{"name":"list","preview":{"path":"/todos"},"prototype":{"path":"index.html"}}]""";

    private readonly IPreviewState _state = Substitute.For<IPreviewState>();
    private readonly IToolRunner _tools = Substitute.For<IToolRunner>();
    private readonly ILocalApp _app = Substitute.For<ILocalApp>();
    private readonly string _file;

    public ScreensCommandTests()
    {
        _app.Unavailable(default!, default).ReturnsForAnyArgs((string?)null);
        _file = JobFile("J-001", "round-2/screens.json");
        Files.Put(_file, List);
        Files.Put(JobFile("J-001", "prototype/index.html"), "<html>");
        _state.Outputs("o/r", "j001", Arg.Any<IReadOnlyList<string>>()).Returns(new Dictionary<string, string?> { ["qa_user"] = "qa@x.test", ["qa_password"] = "pw-1" });
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(0, "step: signed in\nscreen: a.png\nproblem: list preview: step 1: nothing named 'pw-1'"));
    }

    private ScreensCommand Sut => new(_state, _tools, Files, Paths, Options.Create(new DeployOptions()), _app);

    private static FakeSession Session(string status = "up", string? frontend = "https://web") => FakeSession.With(
        Jobs.New("J-001", "sre").With("round", 2).With("deploy", new JsonObject { ["status"] = status, ["urls"] = new JsonObject { ["frontend"] = frontend } }));

    private string Refusal(FakeSession s, params string[] args) => Assert.Throws<FactoryException>(() => Sut.Run(Args([.. args]), s)).Message;

    [Fact]
    public void Signs_in_takes_every_screen_and_prints_the_pictures_and_problems_without_the_password()
    {
        var s = Session();
        var before = s.Job("J-001").ToJsonString();

        var r = Sut.Run(Args("screens", "J-001", "-File", _file), s);

        Assert.Equal(["screen: a.png", "problem: list preview: step 1: nothing named '***'"], r.Out);
        _tools.Received(1).Signin(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[]
        {
            "--url", "https://web", "--user", "qa@x.test", "--shots", JobFile("J-001", "round-2/screens"), "--seconds", "120",
            "--screens", _file, "--prototype", JobFile("J-001", "prototype"),
        })), "pw-1");
        Assert.Equal((before, 0), (s.Job("J-001").ToJsonString(), s.Events.Count));
    }

    // --- -Local (spec 43, part 2) ----------------------------------------------------------------------

    private string Clone => Path.Combine(Work, "jobs", "J-001");

    private static FakeSession InReview() => FakeSession.With(Jobs.New("J-001", "review").With("round", 2));

    [Fact]
    public void Local_starts_the_jobs_own_app_takes_the_screens_there_and_stops_it()
    {
        _app.Start(Clone, null).Returns(new LocalSite("http://localhost:5", "qa", "a"));

        var r = Sut.Run(Args("screens", "J-001", "-Local", "-File", _file), InReview());

        // The realm file's password is no secret, and hiding it would hide the letters it is made of.
        Assert.Equal(["screen: a.png", "problem: list preview: step 1: nothing named 'pw-1'"], r.Out);
        _tools.Received(1).Signin(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[]
        {
            "--url", "http://localhost:5", "--user", "qa", "--shots", JobFile("J-001", "round-2/screens-local"), "--seconds", "120",
            "--screens", _file, "--prototype", JobFile("J-001", "prototype"),
        })), "a");
        _app.Received(1).Stop(Clone);
        _state.DidNotReceiveWithAnyArgs().Outputs(default!, default!, default!);
    }

    [Fact]
    public void Local_takes_the_app_alone_when_the_job_has_no_prototype()
    {
        Files.DeleteFile(JobFile("J-001", "prototype/index.html"));
        Files.Put(_file, """[{"name":"list","preview":{"path":"/todos"}}]""");
        _app.Start(Clone, null).Returns(new LocalSite("http://localhost:5", null, null));

        Sut.Run(Args("screens", "J-001", "-Local", "-File", _file), InReview());

        _tools.Received(1).Signin(Arg.Is<IReadOnlyList<string>>(a => !a.Contains("--prototype") && !a.Contains("--user")), "");
    }

    [Fact]
    public void Local_stops_the_app_when_the_start_or_the_sign_in_fails()
    {
        _app.Start(Clone, null).Returns(new LocalSite("http://localhost:5", "qa", "qa"));
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(1, "error: the front end never showed Sign in"));
        Assert.Equal("screens failed: the front end never showed Sign in", Refusal(InReview(), "screens", "J-001", "-Local", "-File", _file));

        _app.Start(Clone, null).Returns(_ => throw new FactoryException("the app did not start: api Exited"));
        Assert.Equal("screens failed: the app did not start: api Exited", Refusal(InReview(), "screens", "J-001", "-Local", "-File", _file));
        _app.Received(2).Stop(Clone);
    }

    [Fact]
    public void Local_where_the_app_cannot_run_writes_the_skip_itself_and_starts_nothing()
    {
        Files.Put(JobFile("J-001", "spec.md"), "## Flag\n- Flag: board\n");
        _app.Unavailable(Clone, "board").Returns("Docker is not running");

        var r = Sut.Run(Args("screens", "J-001", "-Local", "-File", _file), InReview());

        Assert.Equal((0, "skipped: Docker is not running"), (r.ExitCode, r.Out.Single()));
        Assert.Equal("Verdict: SKIPPED\n\nDocker is not running\n", Files.Text(JobFile("J-001", "round-2/review-ui-local.md")));
        _app.DidNotReceiveWithAnyArgs().Start(default!, default);
    }

    [Fact]
    public void Local_is_for_a_job_in_review()
    {
        Assert.Equal("screens refused: J-001 is in 'sre', needs review", Refusal(Session(), "screens", "J-001", "-Local", "-File", _file));
    }

    [Fact]
    public void A_preview_with_no_sign_in_is_opened_without_one()
    {
        _state.Outputs("o/r", "j001", Arg.Any<IReadOnlyList<string>>()).Returns(new Dictionary<string, string?>());

        Sut.Run(Args("screens", "J-001", "-File", _file), Session());

        _tools.Received(1).Signin(Arg.Is<IReadOnlyList<string>>(a => !a.Contains("--user")), "");
    }

    [Fact]
    public void A_sign_in_that_fails_exits_1_with_its_reason()
    {
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(1, "step: opened\nerror: AADSTS500011: no api"));

        Assert.Equal("screens failed: AADSTS500011: no api", Refusal(Session(), "screens", "J-001", "-File", _file));
    }

    [Fact]
    public void Refuses_a_bad_list_a_missing_prototype_and_a_preview_that_is_not_up()
    {
        Assert.Equal("screens refused: usage: factory screens <J-NNN> [-Local] -File <json>", Refusal(Session(), "screens", "J-001"));
        Assert.Equal("screens refused: J-001 has no live preview with a front end", Refusal(Session("failed"), "screens", "J-001", "-File", _file));
        Assert.Equal("screens refused: J-001 has no live preview with a front end", Refusal(Session(frontend: null), "screens", "J-001", "-File", _file));
        Files.Put(_file, "[]");
        Assert.Equal("screens refused: screens.json: not a JSON array of 1 to 12 screens", Refusal(Session(), "screens", "J-001", "-File", _file));
        Files.DeleteFile(JobFile("J-001", "prototype/index.html"));
        Assert.Equal("screens refused: J-001 has no prototype", Refusal(Session(), "screens", "J-001", "-File", _file));
        _tools.DidNotReceiveWithAnyArgs().Signin(default!, default!);
    }
}
