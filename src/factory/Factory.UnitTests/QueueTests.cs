using System.Text.Json.Nodes;
using Factory.Core;

namespace Factory.UnitTests;

public class QueueTests
{
    static JsonObject BoardOf(params string[] jobs) =>
        Board.Parse($$"""{"version":2,"jobs":[{{string.Join(",", jobs)}}]}""");

    static string J(string id, string stage, string? approvedAt = null, string extra = "") =>
        $$"""{"id":"{{id}}","stage":"{{stage}}","approvedAt":{{(approvedAt is null ? "null" : $"\"{approvedAt}\"")}}{{extra}}}""";


    [Fact]
    public void Next_is_the_oldest_approved_job_by_approved_at_then_id()
    {
        var b = BoardOf(J("J-003", "approved", "2026-11-01T10:00:00.000Z"), J("J-002", "approved", "2026-11-01T09:00:00.000Z"),
                        J("J-001", "approved", "2026-11-01T09:00:00.000Z"), J("J-004", "backlog"));

        Assert.Equal("J-001", Queue.NextRunnable(b)?.Id);
    }

    [Theory]
    [InlineData("build")]
    [InlineData("review")]
    [InlineData("deploy")]
    [InlineData("approve")]
    [InlineData("gate")]
    public void Nothing_is_next_while_a_job_is_building(string stage)
    {
        var b = BoardOf(J("J-001", "approved", "2026-11-01T09:00:00.000Z"), J("J-002", stage));

        Assert.Null(Queue.NextRunnable(b)?.Id);
        Assert.Null(Queue.NextRunnable(b));
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(2, "J-001")]
    public void A_job_is_next_beside_a_building_one_while_there_is_a_free_slot(int maxJobs, string? expected)
    {
        var b = BoardOf(J("J-001", "approved", "2026-11-01T09:00:00.000Z"), J("J-002", "deploy"), J("J-003", "ready"));

        Assert.Equal(expected, Queue.NextRunnable(b, maxJobs)?.Id);
        Assert.Equal(expected is not null, Queue.IsNext(b, b.Job("J-001"), maxJobs));
    }

    [Fact]
    public void Nothing_is_next_when_every_slot_is_taken_or_a_usage_limit_holds()
    {
        var full = BoardOf(J("J-001", "approved", "2026-11-01T09:00:00.000Z"), J("J-002", "build"), J("J-003", "gate"));
        var limited = BoardOf(J("J-001", "approved", "2026-11-01T09:00:00.000Z"), J("J-002", "build"),
            J("J-003", "blocked", extra: ""","flag":{"reason":"usage-limit","detail":""}"""));

        Assert.Null(Queue.NextRunnable(full, 2)?.Id);
        Assert.Null(Queue.NextRunnable(limited, 3)?.Id);
    }

    [Fact]
    public void A_blocked_job_does_not_hold_the_queue()
    {
        var b = BoardOf(J("J-001", "approved", "2026-11-01T09:00:00.000Z"), J("J-002", "blocked"));

        Assert.Equal("J-001", Queue.NextRunnable(b)?.Id);
    }

    [Fact]
    public void A_usage_limit_flag_holds_every_job()
    {
        var b = BoardOf(J("J-001", "approved", "2026-11-01T09:00:00.000Z"), J("J-002", "ready", extra: ""","flag":{"reason":"usage-limit","detail":""}"""));

        Assert.Null(Queue.NextRunnable(b)?.Id);
        Assert.Null(Queue.NextRunnable(b));
    }

    [Fact]
    public void A_job_left_in_canary_by_an_older_factory_is_taken_in_approval_order()
    {
        var b = BoardOf(J("J-002", "approved", "2026-11-01T11:00:00.000Z"), J("J-001", "canary", "2026-11-01T09:00:00.000Z"));

        Assert.Equal("J-001", Queue.NextRunnable(b)?.Id);
        Assert.True(Queue.IsNext(b, b.Job("J-001")));
        Assert.False(Queue.IsNext(b, b.Job("J-002")));
    }

    [Theory]
    [InlineData(null, null, 0, false)]
    [InlineData("down", null, 0, false)]
    [InlineData("up", null, 0, true)]
    [InlineData("failed", null, 4, true)]
    [InlineData("failed", null, 5, false)]
    [InlineData("destroying", "2026-11-10T13:00:00.000Z", 0, false)]
    [InlineData("destroying", "2026-11-10T12:00:00.000Z", 0, true)]
    [InlineData("destroying", null, 0, true)]
    public void Sweep_destroys_what_is_up_unless_a_destroy_is_running_or_failed_five_times(string? status, string? startedAt, int failures, bool due)
    {
        var now = new DateTimeOffset(2026, 11, 10, 14, 0, 0, TimeSpan.Zero);

        Assert.Equal(due, Queue.SweepDue(status, startedAt, failures, now, staleMinutes: 90));
    }
}
