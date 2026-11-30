using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>Spec 25: <c>factory host install|status|stop|publish|start|uninstall</c>, with no real service, PATH or build.</summary>
public class HostTests : CommandTestBase
{
    private static readonly string Lad = Path.Combine(Path.GetTempPath(), "host-lad");
    private static readonly string Checkout = Path.Combine(Path.GetTempPath(), "host-checkout");
    private static readonly string DotnetRoot = Path.Combine(Path.GetTempPath(), "dotnet");
    private static readonly string App = HostFiles.AppDir(Lad);
    private static readonly string HostJson = HostFiles.SettingsPath(Lad);
    private static readonly string Stale = Path.Combine(Path.GetTempPath(), "stale-tools");
    private static readonly string NodeModules = Path.Combine(Checkout, "factory", "tests", "dashboard", "node_modules");
    private const string Account = @"BOX\kurt";
    private const string Url = "http://localhost:41317/";

    private readonly IServiceControl _service = Substitute.For<IServiceControl>();
    private readonly IUserPath _path = Substitute.For<IUserPath>();
    private readonly IPasswordPrompt _prompt = Substitute.For<IPasswordPrompt>();
    private readonly IHostBusy _busy = Substitute.For<IHostBusy>();
    private readonly IHostPublisher _publisher = Substitute.For<IHostPublisher>();
    private readonly IHttpProbe _http = Substitute.For<IHttpProbe>();
    private readonly IPause _pause = Substitute.For<IPause>();
    private readonly Queue<ServiceState> _states = new();
    private readonly StringWriter _out = new();
    private string? _publishError;

    public HostTests()
    {
        _service.Supported.Returns(true);
        _service.IsElevated.Returns(true);
        _service.Account.Returns(Account);
        _service.CheckPassword(Account, "pw").Returns(true);
        _service.State(HostFiles.ServiceName).Returns(_ => _states.Count > 1 ? _states.Dequeue() : _states.Count == 1 ? _states.Peek() : ServiceState.NotInstalled);
        _prompt.Read(Arg.Any<string>()).Returns("pw");
        _busy.Holder().Returns((string?)null);
        _http.Get(Url, Arg.Any<TimeSpan>()).Returns(new ProbeResult(200, "<html>", "Kestrel"));
        _publisher.Publish(default!, default!, default!).ReturnsForAnyArgs(c =>
        {
            if (_publishError is not null) throw new FactoryException(_publishError);
            var s = c.Arg<HostSettings>();
            s.Branch = "feature/25-self-host";
            s.Commit = "ba1d4a4+dirty";
            s.PublishedAt = Now;
            return s;
        });
        Paths.IsToolInstall.Returns(false);
        Paths.ScriptsDir.Returns(Path.Combine(Checkout, "factory", "scripts"));
        Paths.EnvFile.Returns(Path.Combine(Checkout, ".env"));
        Paths.TemplatesRoot.Returns(Path.Combine(Path.GetTempPath(), "template-projects"));
        Files.Put(Path.Combine(Stale, "factory.exe"), "");
        _path.Get().Returns([@"%USERPROFILE%\bin", Stale, App]);
    }

    private HostService Host => new(_service, _path, _prompt, _busy, _publisher, _http, _pause, Files, Paths,
        new CliEnvironment(new Dictionary<string, string?>(), Checkout, "\n", Lad, Path.GetTempPath(), Path.Combine(Checkout, "bin"), DotnetRoot: DotnetRoot));

    private HostCommand Command => new(Host);

    private void State(params ServiceState[] states) { foreach (var s in states) _states.Enqueue(s); }

    private void Installed(int port = 41317) => Files.Put(HostJson, HostFiles.Serialize(new HostSettings
    {
        App = App, Port = port, Checkout = Checkout, Branch = "main", Commit = "98abda2", PublishedAt = "2026-11-25T09:00:00.000Z",
        Environment = { ["FACTORY_HOME"] = Home },
    }));

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = Command.Run(args, TextReader.Null, o, e);
        return (code, o.ToString(), e.ToString().Trim());
    }

    private string Refusal(Action act) => Assert.Throws<FactoryException>(act).Message;

    // --- the command ------------------------------------------------------------------------------

    [Fact]
    public void Its_name_is_host() => Assert.Equal("host", Command.Name);

    [Theory]
    [InlineData("install")]
    [InlineData("status")]
    [InlineData("stop")]
    [InlineData("publish")]
    [InlineData("start")]
    [InlineData("uninstall")]
    public void Off_Windows_every_command_is_refused(string verb)
    {
        _service.Supported.Returns(false);
        var r = Run(verb);
        Assert.Equal(1, r.Code);
        Assert.Equal("host refused: the factory host is a Windows service; Linux is a follow-up", r.Err);
    }

    [Theory]
    [InlineData()]
    [InlineData("nope")]
    public void A_usage_error_names_the_commands(params string[] args)
    {
        var r = Run(args);
        Assert.Equal(1, r.Code);
        Assert.Equal("host refused: usage: host install [--port <n>]|status|stop|publish|start|uninstall", r.Err);
    }

    [Fact]
    public void A_refusal_is_one_line_on_stderr_and_exit_1()
    {
        State(ServiceState.Running);
        Installed();
        _busy.Holder().Returns("J-045 is building");
        var r = Run("stop");
        Assert.Equal((1, "", "host busy: J-045 is building"), r);
    }

    // --- status -----------------------------------------------------------------------------------

    [Fact]
    public void Status_when_not_installed()
    {
        Assert.Equal(["factory host: not installed"], Host.Status());
    }

    [Fact]
    public void Status_when_running_names_the_url_and_what_was_published()
    {
        State(ServiceState.Running);
        Installed();
        Assert.Equal([$"factory host: running on {Url}", $"published main 98abda2 at 2026-11-25T09:00:00.000Z from {Checkout}"], Host.Status());
    }

    [Theory]
    [InlineData(ServiceState.Stopped, "stopped")]
    [InlineData(ServiceState.StartPending, "starting")]
    [InlineData(ServiceState.StopPending, "stopping")]
    public void Status_names_each_other_state(ServiceState state, string word)
    {
        State(state);
        Installed();
        Assert.Equal($"factory host: {word}", Host.Status()[0]);
    }

    [Fact]
    public void Status_through_the_command_exits_0()
    {
        State(ServiceState.Stopped);
        Installed();
        var r = Run("status");
        Assert.Equal(0, r.Code);
        Assert.StartsWith("factory host: stopped\n", r.Out.Replace("\r", ""));
    }

    // --- stop -------------------------------------------------------------------------------------

    [Fact]
    public void Stop_is_refused_while_busy_and_touches_nothing()
    {
        State(ServiceState.Running);
        Installed();
        _busy.Holder().Returns("S-0007 has a turn running");

        Assert.Equal("host busy: S-0007 has a turn running", Refusal(() => Host.Stop(_out)));
        _service.DidNotReceiveWithAnyArgs().Stop(default!);
    }

    [Fact]
    public void Stop_stops_the_service_and_waits_for_it_and_serve_lock()
    {
        State(ServiceState.Running, ServiceState.StopPending, ServiceState.Stopped);
        Installed();
        Files.Put(Path.Combine(Home, "serve.lock"), "123\n");
        _pause.When(p => p.Sleep(Arg.Any<TimeSpan>())).Do(_ => { if (_states.Count == 1) Files.Remove(Path.Combine(Home, "serve.lock")); });

        Host.Stop(_out);

        _service.Received(1).Stop(HostFiles.ServiceName);
        Assert.Null(Files.Stat(Path.Combine(Home, "serve.lock")));
        Assert.Equal("factory host: stopped", _out.ToString().Trim());
    }

    [Fact]
    public void Stop_when_stopped_is_a_no_op()
    {
        State(ServiceState.Stopped);
        Installed();
        Host.Stop(_out);
        _service.DidNotReceiveWithAnyArgs().Stop(default!);
        _busy.DidNotReceive().Holder();
        Assert.Equal("factory host: stopped", _out.ToString().Trim());
    }

    [Fact]
    public void Stop_that_never_finishes_is_refused_after_60_s()
    {
        State(ServiceState.Running);
        Installed();
        Assert.Equal("host stop refused: the service did not stop within 60 s", Refusal(() => Host.Stop(_out)));
        _pause.Received(60).Sleep(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Stop_when_not_installed_is_refused()
    {
        Assert.Equal("host stop refused: not installed; factory host install first", Refusal(() => Host.Stop(_out)));
    }

    // --- start ------------------------------------------------------------------------------------

    [Fact]
    public void Start_starts_the_service_and_waits_until_the_page_answers()
    {
        State(ServiceState.Stopped, ServiceState.StartPending, ServiceState.Running);
        Installed();
        _http.Get(Url, Arg.Any<TimeSpan>()).Returns(new ProbeResult(0, "refused", "-"), new ProbeResult(200, "<html>", "Kestrel"));

        Host.Start(_out);

        _service.Received(1).Start(HostFiles.ServiceName);
        Assert.Equal($"factory host: running on {Url}", _out.ToString().Trim());
    }

    [Fact]
    public void Start_when_running_and_answering_does_not_start_again()
    {
        State(ServiceState.Running);
        Installed();
        Host.Start(_out);
        _service.DidNotReceiveWithAnyArgs().Start(default!);
        Assert.Equal($"factory host: running on {Url}", _out.ToString().Trim());
    }

    [Fact]
    public void Start_uses_the_installed_port()
    {
        State(ServiceState.Running);
        Installed(5000);
        _http.Get("http://localhost:5000/", Arg.Any<TimeSpan>()).Returns(new ProbeResult(200, "", "-"));
        Host.Start(_out);
        Assert.Equal("factory host: running on http://localhost:5000/", _out.ToString().Trim());
    }

    [Fact]
    public void A_service_that_stops_while_starting_is_refused()
    {
        State(ServiceState.Stopped, ServiceState.StartPending, ServiceState.Stopped);
        Installed();
        _http.Get(Url, Arg.Any<TimeSpan>()).Returns(new ProbeResult(0, "refused", "-"));

        Assert.Equal("host start refused: the service stopped; see Event Viewer, Windows Logs > Application",
            Refusal(() => Host.Start(_out)));
    }

    [Fact]
    public void A_page_that_never_answers_is_refused_after_60_s_with_what_it_last_said()
    {
        State(ServiceState.Running);
        Installed();
        _http.Get(Url, Arg.Any<TimeSpan>()).Returns(new ProbeResult(503, "", "-"));

        Assert.Equal($"host start refused: {Url} did not answer 200 within 60 s (last: 503)", Refusal(() => Host.Start(_out)));
    }

    // --- publish ----------------------------------------------------------------------------------

    [Theory]
    [InlineData(ServiceState.Running)]
    [InlineData(ServiceState.StartPending)]
    [InlineData(ServiceState.StopPending)]
    public void Publish_is_refused_while_the_service_runs(ServiceState state)
    {
        State(state);
        Installed();
        Assert.Equal("host publish refused: the factory is running; factory host stop first", Refusal(() => Host.Publish(_out)));
        _publisher.DidNotReceiveWithAnyArgs().Publish(default!, default!, default!);
    }

    [Fact]
    public void Publish_is_refused_from_an_installed_copy()
    {
        State(ServiceState.Stopped);
        Installed();
        Paths.IsToolInstall.Returns(true);
        Assert.Equal("host publish refused: run it from the checkout's build (dotnet run --project src/factory/Factory.Cli -- host publish)",
            Refusal(() => Host.Publish(_out)));
    }

    [Fact]
    public void Publish_is_refused_before_install()
    {
        Assert.Equal("host publish refused: not installed; factory host install first", Refusal(() => Host.Publish(_out)));
    }

    [Fact]
    public void Publish_publishes_this_checkout_and_records_it()
    {
        State(ServiceState.Stopped);
        Installed();

        Host.Publish(_out);

        _publisher.Received(1).Publish(Checkout, Arg.Is<HostSettings>(s => s.Port == 41317 && s.App == App), _out);
        var saved = HostFiles.Parse(Files.Text(HostJson))!;
        Assert.Equal(("feature/25-self-host", "ba1d4a4+dirty", Now, Home), (saved.Branch, saved.Commit, saved.PublishedAt, saved.Environment["FACTORY_HOME"]));
        Assert.EndsWith("factory host: published feature/25-self-host ba1d4a4+dirty", _out.ToString().Trim());
    }

    [Fact]
    public void Publish_gives_an_install_from_before_it_the_checkouts_Playwright_for_the_sign_in_smoke()
    {
        // The published copy has no factory/tests/dashboard/node_modules; signin-smoke.mjs finds Playwright through
        // NODE_PATH, as a tool install's does (contract, "Host").
        State(ServiceState.Stopped);
        Installed();

        Host.Publish(_out);

        _publisher.Received(1).Publish(Checkout, Arg.Is<HostSettings>(s =>
            s.Environment["NODE_PATH"] == NodeModules), _out);
    }

    [Fact]
    public void A_red_publish_leaves_host_json_as_it_was()
    {
        State(ServiceState.Stopped);
        Installed();
        var before = Files.Text(HostJson);
        _publishError = "host publish refused: npm test failed";

        Assert.Equal("host publish refused: npm test failed", Refusal(() => Host.Publish(_out)));
        Assert.Equal(before, Files.Text(HostJson));
    }

    // --- install ----------------------------------------------------------------------------------

    [Fact]
    public void Install_needs_an_elevated_terminal()
    {
        _service.IsElevated.Returns(false);
        Assert.Equal("host install refused: run it from an elevated terminal, once", Refusal(() => Host.Install(null, _out)));
    }

    [Fact]
    public void Install_is_refused_from_an_installed_copy()
    {
        Paths.IsToolInstall.Returns(true);
        Assert.Equal("host install refused: run it from the checkout's build (dotnet run --project src/factory/Factory.Cli -- host install)",
            Refusal(() => Host.Install(null, _out)));
    }

    [Fact]
    public void Install_is_refused_when_the_service_exists()
    {
        State(ServiceState.Stopped);
        Assert.Equal("host install refused: the ai-factory service already exists; factory host uninstall first",
            Refusal(() => Host.Install(null, _out)));
    }

    [Fact]
    public void Install_is_refused_on_a_wrong_password_before_anything_is_published()
    {
        _prompt.Read(Arg.Any<string>()).Returns("wrong");
        Assert.Equal(@"host install refused: Windows rejected that password for BOX\kurt", Refusal(() => Host.Install(null, _out)));
        _publisher.DidNotReceiveWithAnyArgs().Publish(default!, default!, default!);
        _service.DidNotReceiveWithAnyArgs().Create(default!, default!, default!, default!, default!);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("x")]
    [InlineData("70000")]
    public void Install_refuses_a_bad_port(string port)
    {
        Assert.Equal($"host install refused: --port must be 1 to 65535, not {port}", Refusal(() => Host.Install(port, _out)));
    }

    [Fact]
    public void Install_publishes_registers_the_service_sets_PATH_and_starts_it()
    {
        // not installed, then stopped once created, then running
        State(ServiceState.NotInstalled, ServiceState.Stopped, ServiceState.Running);

        Host.Install(null, _out);

        _prompt.Received(1).Read(@"Password for BOX\kurt (the service runs as you): ");
        _publisher.Received(1).Publish(Checkout, Arg.Is<HostSettings>(s =>
            s.App == App && s.Port == 41317 && s.Checkout == Checkout
            && s.Environment["FACTORY_HOME"] == Path.GetFullPath(Home)
            && s.Environment["FACTORY_ENV_FILE"] == Path.Combine(Checkout, ".env")
            && s.Environment["FACTORY_TEMPLATES"] == Path.Combine(Path.GetTempPath(), "template-projects")
            && s.Environment["NODE_PATH"] == NodeModules), _out);
        Assert.Equal(41317, HostFiles.Parse(Files.Text(HostJson))!.Port);
        var dotnet = Path.Combine(DotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        _service.Received(1).Create(HostFiles.ServiceName, "AI Factory",
            $"\"{dotnet}\" \"{Path.Combine(App, "Factory.Server.dll")}\" --port 41317", Account, "pw");
        _path.Received(1).Set(Arg.Is<IReadOnlyList<string>>(p => p.SequenceEqual(new[] { App, @"%USERPROFILE%\bin" })));
        _service.Received(1).Start(HostFiles.ServiceName);
        Assert.Contains($"PATH: removed {Stale} (another factory.exe)", _out.ToString());
        Assert.EndsWith($"factory host: running on {Url}", _out.ToString().Trim());
    }

    [Fact]
    public void Install_takes_the_port_given()
    {
        State(ServiceState.NotInstalled, ServiceState.Stopped, ServiceState.Running);
        _http.Get("http://localhost:5000/", Arg.Any<TimeSpan>()).Returns(new ProbeResult(200, "", "-"));

        Host.Install("5000", _out);

        Assert.Equal(5000, HostFiles.Parse(Files.Text(HostJson))!.Port);
        _service.Received(1).Create(HostFiles.ServiceName, "AI Factory", Arg.Is<string>(c => c.EndsWith(" --port 5000")), Account, "pw");
    }

    [Fact]
    public void Install_through_the_command_reads_port()
    {
        State(ServiceState.NotInstalled, ServiceState.Stopped, ServiceState.Running);
        _http.Get("http://localhost:5001/", Arg.Any<TimeSpan>()).Returns(new ProbeResult(200, "", "-"));
        var r = Run("install", "--port", "5001");
        Assert.Equal(0, r.Code);
        Assert.Equal(5001, HostFiles.Parse(Files.Text(HostJson))!.Port);
    }

    // --- uninstall --------------------------------------------------------------------------------

    [Fact]
    public void Uninstall_needs_an_elevated_terminal()
    {
        _service.IsElevated.Returns(false);
        Assert.Equal("host uninstall refused: run it from an elevated terminal", Refusal(() => Host.Uninstall(_out)));
    }

    [Fact]
    public void Uninstall_is_refused_while_busy()
    {
        State(ServiceState.Running);
        Installed();
        _busy.Holder().Returns("the canary is running");
        Assert.Equal("host busy: the canary is running", Refusal(() => Host.Uninstall(_out)));
        _service.DidNotReceiveWithAnyArgs().Delete(default!);
    }

    [Fact]
    public void Uninstall_stops_and_deletes_the_service_and_takes_the_app_off_PATH()
    {
        State(ServiceState.Stopped);
        Installed();

        Host.Uninstall(_out);

        _service.Received(1).Delete(HostFiles.ServiceName);
        _path.Received(1).Set(Arg.Is<IReadOnlyList<string>>(p => p.SequenceEqual(new[] { @"%USERPROFILE%\bin", Stale })));
        Assert.NotNull(Files.Text(HostJson));
        Assert.EndsWith("factory host: uninstalled (left " + HostFiles.Folder(Lad) + " and the state alone)", _out.ToString().Trim());
    }

    [Fact]
    public void Uninstall_when_not_installed_says_so()
    {
        Host.Uninstall(_out);
        _service.DidNotReceiveWithAnyArgs().Delete(default!);
        Assert.Equal("factory host: not installed", _out.ToString().Trim());
    }
}
