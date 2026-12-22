using Factory.Server;
using Factory.Server.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>What else the board does while a merge runs its gate (contract, "Dashboard API", "Order"; spec 38 D2).</summary>
public class ServerMergingTests : ServerTestBase
{
    [Fact]
    public void A_merge_leaves_the_write_gate_free_and_refuses_only_its_own_jobs_other_moves()
    {
        SetBoard(("J-001", "ready", false), ("J-002", "ready", false));
        var ideas = Ideas;
        Reply? again = null, rework = null, other = null;
        IReadOnlyList<string> merging = [];
        Factory.Run("merge", "J-001").Returns(_ =>
        {
            merging = Gate.Merging;
            again = ideas.Move("J-001", """{"to":"done"}""");
            rework = ideas.Move("J-001", """{"to":"approved","note":"x"}""");
            other = ideas.Move("J-002", """{"to":"discarded"}""");
            using var held = Gate.TryEnter();
            Assert.NotNull(held);
            return CallResult.Done("merged");
        });

        Assert.Equal(200, ideas.Move("J-001", """{"to":"done"}""").Status);

        Assert.Equal(["J-001"], merging);
        Assert.Equal((409, """{"ok":false,"message":"J-001 is merging"}"""), (again!.Status, again.Body));
        Assert.Equal(409, rework!.Status);
        Assert.Equal(200, other!.Status);
        Factory.Received(1).Run("merge", "J-001");
        Factory.DidNotReceive().Run("rework", "J-001", "x");
        Assert.Empty(Gate.Merging);
    }

    [Fact]
    public void A_merge_that_throws_or_is_refused_frees_its_job()
    {
        SetBoard(("J-001", "ready", false));
        Factory.Run("merge", "J-001").Returns(CallResult.Refuse("gate red"), CallResult.Done("merged"));

        Assert.Equal(409, Ideas.Move("J-001", """{"to":"done"}""").Status);
        Assert.Equal(200, Ideas.Move("J-001", """{"to":"done"}""").Status);
    }

    [Fact]
    public void The_watchdog_skips_its_sweep_while_a_write_holds_the_gate_and_never_blocks()
    {
        SetBoard(("J-001", "ready", false));
        using (Gate.Enter()) Dog.Tick();
        using var free = Gate.TryEnter();
        Assert.NotNull(free);
    }
}
