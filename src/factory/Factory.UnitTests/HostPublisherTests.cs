using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>Spec 25: publishing a checkout into the host's app folder; a red step refuses before the app is touched.</summary>
public class HostPublisherTests
{
    private static readonly string Checkout = Path.Combine(Path.GetTempPath(), "pub-checkout");
    private static readonly string Temp = Path.Combine(Path.GetTempPath(), "pub-temp");
    private static readonly string App = Path.Combine(Path.GetTempPath(), "pub-lad", "app");
    private static readonly string Dashboard = Path.Combine(Checkout, "src", "factory", "Factory.Dashboard");
    private static readonly string Out = Path.Combine(Temp, "factory-host-publish-77");

    private readonly IProcessRunner _proc = Substitute.For<IProcessRunner>();
    private readonly IGitClient _git = Substitute.For<IGitClient>();
    private readonly IAppFolder _app = Substitute.For<IAppFolder>();
    private readonly MemoryFiles _files = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
    private readonly List<string> _ran = [];
    private readonly StringWriter _out = new();
    private string? _failStep;
    private string _failOutput = "";
    private bool _noPackage;

    public HostPublisherTests()
    {
        _proc.Run(default!, default!, default!).ReturnsForAnyArgs(c =>
        {
            var args = c.ArgAt<IReadOnlyList<string>>(1) ?? [];
            var line = string.Join(' ', args);
            _ran.Add($"{Path.GetFileNameWithoutExtension(c.ArgAt<string>(0))} {line} @{c.ArgAt<string>(2)}");
            if (_failStep is not null && line.Contains(_failStep)) return new ProcessResult(1, _failOutput, "err");
            if (args.Contains("pack") && !_noPackage) _files.Put(Path.Combine(Out, "ai-factory.0.4.4.nupkg"), "zip");
            return new ProcessResult(0, "ok", "");
        });
        _git.Run(Checkout, "rev-parse", "--abbrev-ref", "HEAD").Returns(new GitResult(0, "feature/25-self-host"));
        _git.Run(Checkout, "rev-parse", "--short", "HEAD").Returns(new GitResult(0, "ba1d4a4"));
        _git.Run(Checkout, "status", "--porcelain").Returns(new GitResult(0, ""));
    }

    private HostPublisher Publisher => new(_proc, _git, _app, _files,
        new CliEnvironment(new Dictionary<string, string?> { ["PATH"] = "" }, Checkout, "\n", "lad", Temp, "bin", ProcessId: 77), _clock);

    private static HostSettings Settings => new() { App = App, Port = 41317, Checkout = Checkout };

    private void Fail(string step, string output) => (_failStep, _failOutput) = (step, output);

    [Fact]
    public void It_tests_and_builds_the_dashboard_then_packs_then_replaces_the_app()
    {
        var s = Publisher.Publish(Checkout, Settings, _out);

        Assert.Equal(
        [
            $"npm test @{Dashboard}",
            $"npm run build @{Dashboard}",
            $"dotnet pack {Path.Combine(Checkout, "src", "factory", "Factory.Cli", "Factory.Cli.csproj")} -c Release -o {Out} @{Checkout}",
        ], _ran);
        _app.Received(1).Replace(Path.Combine(Out, "ai-factory.0.4.4.nupkg"),
            Path.Combine(Checkout, "artifacts", "bin", "Factory.Cli", "release", OperatingSystem.IsWindows() ? "factory.exe" : "factory"), App);
        Assert.Equal(("feature/25-self-host", "ba1d4a4", "2026-11-25T12:00:00.000Z"), (s.Branch, s.Commit, s.PublishedAt));
        Assert.Contains($"publish: {Dashboard}: npm test", _out.ToString());
    }

    [Fact]
    public void It_writes_launchers_in_bin_because_git_bash_cannot_find_factory_exe_beside_the_factory_folder()
    {
        // The app folder holds factory.exe and the factory/ folder; Git Bash resolves `factory` to the folder and stops
        // (exit 127, live J-045). bin holds only the launchers, so the agents' PATH finds `factory`.
        Publisher.Publish(Checkout, Settings, _out);

        Assert.Equal("#!/bin/sh\nexec \"$(dirname \"$0\")/../factory.exe\" \"$@\"\n", _files.Text(Path.Combine(App, "bin", "factory")));
        Assert.Equal("@\"%~dp0..\\factory.exe\" %*\r\n", _files.Text(Path.Combine(App, "bin", "factory.cmd")));
    }

    [Fact]
    public void A_dirty_checkout_is_published_and_marked()
    {
        _git.Run(Checkout, "status", "--porcelain").Returns(new GitResult(0, " M docs/x.md"));
        Assert.Equal("ba1d4a4+dirty", Publisher.Publish(Checkout, Settings, _out).Commit);
    }

    [Theory]
    [InlineData("test", "npm test")]
    [InlineData("run build", "npm run build")]
    [InlineData("pack", "dotnet pack")]
    public void A_red_step_refuses_with_its_output_and_leaves_the_app(string step, string named)
    {
        Fail(step, "line1\nFAIL something broke");

        var e = Assert.Throws<FactoryException>(() => Publisher.Publish(Checkout, Settings, _out));

        Assert.StartsWith($"host publish refused: {named} failed (exit 1): ", e.Message);
        Assert.Contains("FAIL something broke", e.Message);
        _app.DidNotReceiveWithAnyArgs().Replace(default!, default!, default!);
    }

    [Fact]
    public void A_pack_with_no_package_refuses()
    {
        _noPackage = true;
        Assert.Equal($"host publish refused: dotnet pack left no package in {Out}",
            Assert.Throws<FactoryException>(() => Publisher.Publish(Checkout, Settings, _out)).Message);
    }

    [Fact]
    public void The_temp_folder_is_removed_after()
    {
        Publisher.Publish(Checkout, Settings, _out);
        Assert.False(_files.DirectoryExists(Out));
    }
}
