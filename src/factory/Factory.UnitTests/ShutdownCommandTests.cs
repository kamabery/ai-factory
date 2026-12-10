using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary><c>factory shutdown</c>: the emergency stop, with az alone.</summary>
public class ShutdownCommandTests : CommandTestBase
{
    private readonly IToolRunner _tools = Substitute.For<IToolRunner>();
    private readonly IPlatform _platform = Substitute.For<IPlatform>();
    private readonly List<string> _deleted = [];
    private string _groups = """["rg-todo-j001","rg-canary-j000","rg-factory-platform","rg-todo-dev","rg-todo-j1x","rg-my-j001-prod"]""";
    private string? _refuse;

    public ShutdownCommandTests()
    {
        DotEnv.Get("AZURE_SUBSCRIPTION_ID").Returns("sub");
        _platform.Configured.Returns(true);
        _platform.Status().Returns("awake");
        _platform.Sleep().Returns("asleep");
        _tools.Az(default!).ReturnsForAnyArgs(c =>
        {
            var a = string.Join(' ', c.Arg<IReadOnlyList<string>>());
            Assert.Contains("--subscription sub", a);
            if (a.StartsWith("group list", StringComparison.Ordinal)) return new ToolResult(0, _groups);
            if (_refuse is not null && a.Contains(_refuse, StringComparison.Ordinal)) return new ToolResult(1, "ERROR: (ScopeLocked) locked\nmore");
            _deleted.Add(a);
            return new ToolResult(0, "");
        });
    }

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var (o, e) = (new StringWriter { NewLine = "\n" }, new StringWriter { NewLine = "\n" });
        var code = new ShutdownCommand(_tools, DotEnv, _platform).Run(args, TextReader.Null, o, e);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void Alone_it_lists_the_previews_and_the_platform_and_changes_nothing()
    {
        Assert.Equal((0, """
            preview: rg-canary-j000
            preview: rg-todo-j001
            platform: awake
            nothing changed; factory shutdown --yes deletes these previews and puts the platform to sleep

            """.ReplaceLineEndings("\n"), ""), Run());
        Assert.Empty(_deleted);
        _platform.DidNotReceive().Sleep();
    }

    [Fact]
    public void With_yes_it_deletes_each_preview_group_and_then_sleeps_the_platform()
    {
        var r = Run("--yes");

        Assert.Equal(0, r.Code);
        Assert.EndsWith("deleting: rg-canary-j000\ndeleting: rg-todo-j001\nasleep\n", r.Out);
        Assert.Equal(["rg-canary-j000", "rg-todo-j001"], _deleted.Select(d => d.Split("--name ")[1].Split(' ')[0]));
        Assert.All(_deleted, d => Assert.StartsWith("group delete ", d));
    }

    [Fact]
    public void A_group_Azure_refuses_is_said_and_the_rest_still_go()
    {
        _refuse = "rg-canary-j000";

        var r = Run("--yes");

        Assert.Equal(1, r.Code);
        Assert.Contains("refused: rg-canary-j000: ERROR: (ScopeLocked) locked\ndeleting: rg-todo-j001\n", r.Out);
        _platform.Received(1).Sleep();
    }

    [Fact]
    public void A_platform_that_refuses_to_sleep_exits_1_and_one_not_configured_is_left()
    {
        _platform.Sleep().Returns<string>(_ => throw new FactoryException("platform refused: az stop failed"));
        Assert.Equal(1, Run("--yes").Code);

        _platform.Configured.Returns(false);
        _platform.ClearReceivedCalls();
        _groups = "[]";
        Assert.Equal((0, "preview: none\nplatform: not configured\n", ""), Run("--yes"));
        _platform.DidNotReceive().Sleep();
    }

    [Fact]
    public void Refuses_other_arguments_a_missing_subscription_and_a_list_az_cannot_give()
    {
        Assert.Equal((2, "", "factory: shutdown refused: usage: factory shutdown [--yes]\n"), Run("--now"));

        _groups = "not json";
        Assert.Equal((1, "", "factory: shutdown refused: az group list did not answer JSON\n"), Run("--yes"));

        DotEnv.Get("AZURE_SUBSCRIPTION_ID").Returns((string?)null);
        Assert.Equal((1, "", "factory: shutdown refused: AZURE_SUBSCRIPTION_ID is not set in .env; run factory previews-env\n"), Run("--yes"));
        Assert.Empty(_deleted);
    }
}
