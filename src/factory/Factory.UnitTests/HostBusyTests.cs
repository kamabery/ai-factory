using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>Spec 25: what keeps the host from stopping, in the contract's order ("Host", Busy).</summary>
public class HostBusyTests : CommandTestBase
{
    private readonly IFactoryStore _store = Substitute.For<IFactoryStore>();
    private readonly IPidProbe _pids = Substitute.For<IPidProbe>();
    private JsonObject _board = new() { ["jobs"] = new JsonArray(), ["ideas"] = new JsonArray() };

    public HostBusyTests()
    {
        _store.Open(Arg.Any<bool>()).Returns(_ => new FakeSession(_board));
        _pids.IsAlive(Arg.Any<int>()).Returns(false);
        _pids.IsAlive(4242).Returns(true);
    }

    private HostBusy Busy => new(_store, Files, Paths, _pids);

    private void Job(string id, string stage) =>
        ((JsonArray)_board["jobs"]!).Add(new JsonObject { ["id"] = id, ["stage"] = stage, ["round"] = 1, ["title"] = id });

    [Fact]
    public void Nothing_running_holds_nothing()
    {
        Job("J-001", "ready");
        Job("J-002", "approved");
        Job("J-003", "blocked");
        Assert.Null(Busy.Holder());
    }

    [Theory]
    [InlineData("build")]
    [InlineData("review")]
    [InlineData("deploy")]
    [InlineData("approve")]
    [InlineData("gate")]
    public void A_building_job_holds_it(string stage)
    {
        Job("J-045", stage);
        Assert.Equal("J-045 is building", Busy.Holder());
    }

    [Fact]
    public void A_running_canary_holds_it()
    {
        Files.Put(Path.Combine(Home, "canary.json"), """{"status":"running"}""");
        Assert.Equal("the canary is running", Busy.Holder());
    }

    [Fact]
    public void A_finished_canary_does_not()
    {
        Files.Put(Path.Combine(Home, "canary.json"), """{"status":"failed"}""");
        Assert.Null(Busy.Holder());
    }

    [Fact]
    public void A_live_runner_holds_it()
    {
        Files.Put(Path.Combine(Home, "runner.lock"), "4242");
        Assert.Equal("the runner is draining the queue", Busy.Holder());
    }

    [Fact]
    public void A_dead_runners_lock_does_not()
    {
        Files.Put(Path.Combine(Home, "runner.lock"), "17");
        Assert.Null(Busy.Holder());
    }

    [Fact]
    public void A_live_idea_turn_holds_it()
    {
        Files.Put(Path.Combine(Home, "sessions", "S-0003", "turn.lock"), "17");
        Files.Put(Path.Combine(Home, "sessions", "S-0007", "turn.lock"), "4242\n");
        Assert.Equal("S-0007 has a turn running", Busy.Holder());
    }

    [Fact]
    public void A_building_job_is_named_before_anything_else()
    {
        Job("J-045", "build");
        Files.Put(Path.Combine(Home, "canary.json"), """{"status":"running"}""");
        Files.Put(Path.Combine(Home, "runner.lock"), "4242");
        Assert.Equal("J-045 is building", Busy.Holder());
    }
}
