using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Core;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>Which evaluation the factory owes next (contract, "The factory's evaluation").</summary>
public class JobEvalTests : CommandTestBase
{
    private static JsonObject Owed(string id, string status, string at = "2026-11-10T10:00:00.000Z", string? resetsAt = null, string stage = "done") =>
        Jobs.New(id, stage).With("eval", new JsonObject { ["status"] = status, ["at"] = at, ["resetsAt"] = resetsAt });

    private string? Next(params JsonObject[] jobs) => JobEval.Next(FakeSession.With(jobs).Board, Clock.GetUtcNow());

    [Fact]
    public void The_oldest_pending_one_then_by_id_and_one_a_dead_runner_left_running_counts()
    {
        Assert.Equal("J-002", Next(Owed("J-001", "pending", "2026-11-10T11:00:00.000Z"), Owed("J-003", "pending"), Owed("J-002", "running")));
    }

    [Fact]
    public void None_for_a_job_owed_nothing_a_failed_one_or_a_job_not_done()
    {
        Assert.Null(Next(Jobs.New("J-001", "done"), Owed("J-002", "failed"), Owed("J-003", "pending", stage: "ready")));
    }

    [Theory]
    [InlineData("2026-11-10T11:58:00.000Z", "J-001")]
    [InlineData("2026-11-10T11:58:01.000Z", null)]
    public void After_a_usage_limit_two_minutes_after_the_reset(string resetsAt, string? expected) =>
        Assert.Equal(expected, Next(Owed("J-001", "pending", resetsAt: resetsAt)));

    [Fact]
    public void None_while_a_usage_limit_holds_the_queue()
    {
        Assert.Null(Next(Owed("J-001", "pending"), Jobs.New("J-002", "ready").With("flag", new JsonObject { ["reason"] = "usage-limit" })));
    }

    [Fact]
    public void Next_prints_it_only_when_asked_and_not_while_evaluations_are_off()
    {
        var sut = new NextCommand(Paths, Files, DotEnv, Substitute.For<ICanary>(), Clock);
        var s = FakeSession.With(Owed("J-001", "pending"));

        Assert.Equal(["J-001"], sut.Run(Args("next", "-Eval"), s).Out);
        Assert.Empty(sut.Run(Args("next"), s).Out);

        DotEnv.Get("FACTORY_EVALS").Returns("off");
        Assert.Empty(sut.Run(Args("next", "-Eval"), s).Out);
    }
}
