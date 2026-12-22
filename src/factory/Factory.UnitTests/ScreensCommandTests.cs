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
    private readonly string _file;

    public ScreensCommandTests()
    {
        _file = JobFile("J-001", "round-2/screens.json");
        Files.Put(_file, List);
        Files.Put(JobFile("J-001", "prototype/index.html"), "<html>");
        _state.Outputs("o/r", "j001", Arg.Any<IReadOnlyList<string>>()).Returns(new Dictionary<string, string?> { ["qa_user"] = "qa@x.test", ["qa_password"] = "pw-1" });
        _tools.Signin(default!, default!).ReturnsForAnyArgs(new ToolResult(0, "step: signed in\nscreen: a.png\nproblem: list preview: step 1: nothing named 'pw-1'"));
    }

    private ScreensCommand Sut => new(_state, _tools, Files, Paths, Options.Create(new DeployOptions()));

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
        Assert.Equal("screens refused: usage: factory screens <J-NNN> -File <json>", Refusal(Session(), "screens", "J-001"));
        Assert.Equal("screens refused: J-001 has no live preview with a front end", Refusal(Session("failed"), "screens", "J-001", "-File", _file));
        Assert.Equal("screens refused: J-001 has no live preview with a front end", Refusal(Session(frontend: null), "screens", "J-001", "-File", _file));
        Files.Put(_file, "[]");
        Assert.Equal("screens refused: screens.json: not a JSON array of 1 to 12 screens", Refusal(Session(), "screens", "J-001", "-File", _file));
        Files.DeleteFile(JobFile("J-001", "prototype/index.html"));
        Assert.Equal("screens refused: J-001 has no prototype", Refusal(Session(), "screens", "J-001", "-File", _file));
        _tools.DidNotReceiveWithAnyArgs().Signin(default!, default!);
    }
}
