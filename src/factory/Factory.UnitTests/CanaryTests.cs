using System.Text.Json.Nodes;
using Factory.Core;

namespace Factory.UnitTests;

/// <summary>Why a canary is due, whether it is, and how long one takes (contract, "Canary", "Why it is due").</summary>
public class CanaryTests
{
    private static readonly Dictionary<string, string> Now = new()
    {
        ["infra"] = "i2", ["templates"] = "t2", ["deploy"] = "d2",
    };

    private static JsonObject Pass(int n, string version, string deploy, string templates, string? infra = "i2",
        string startedAt = "2026-11-10T12:00:00.000Z", string finishedAt = "2026-11-10T12:15:00.000Z") => new()
    {
        ["n"] = n, ["version"] = version, ["startedAt"] = startedAt, ["finishedAt"] = finishedAt,
        ["inputs"] = new JsonObject { ["deploy"] = deploy, ["templates"] = templates, ["infra"] = infra },
    };

    private static JsonObject Record(string status, params JsonObject[] passes) => new()
    {
        ["fingerprint"] = "sha256:old", ["status"] = status, ["n"] = passes.Length == 0 ? 4 : (int)passes[0]["n"]!,
        ["passes"] = new JsonArray([.. passes]),
    };

    [Fact]
    public void With_nothing_on_record_the_reason_is_no_pass()
    {
        Assert.Equal(["no pass on record"], Canary.Reasons(null, Now));
        Assert.Equal(["no pass on record"], Canary.Reasons(Record("failed"), Now));
    }

    [Theory]
    [InlineData("i1")]
    [InlineData(null)] // a pass from before spec 41
    public void Only_changed_infrastructure_is_a_reason_against_the_newest_pass(string? infra)
    {
        var rec = Record("failed", Pass(32, "0.4.2", "d1", "t1", infra), Pass(31, "0.4.2", "d2", "t2"));

        Assert.Equal(["the templates' infrastructure changed since pass #32"], Canary.Reasons(rec, Now));
        Assert.Empty(Canary.Reasons(Record("pass", Pass(32, "0.4.1", "d1", "t1")), Now));
    }

    [Fact]
    public void Due_when_deploys_are_on_nothing_runs_and_the_infrastructure_is_not_proven()
    {
        var read = 0;
        IReadOnlyDictionary<string, string> Read() { read++; return Now; }

        Assert.True(Canary.Due(null, Read, true));
        Assert.True(Canary.Due(Record("pass", Pass(1, "1", "d2", "t2", "i1")), Read, true));
        Assert.True(Canary.Due(Record("failed", Pass(1, "1", "d2", "t2", "i1")), Read, true));
        Assert.False(Canary.Due(Record("pass", Pass(1, "1", "d1", "t1")), Read, true));
        read = 0;
        Assert.False(Canary.Due(Record("running", Pass(1, "1", "d1", "t1", "i1")), Read, true));
        Assert.False(Canary.Due(null, Read, false));
        Assert.Equal(0, read);
    }

    [Fact]
    public void A_first_deploy_needs_a_canary_only_when_the_infrastructure_changed()
    {
        var changed = Record("pass", Pass(62, "1", "d2", "t2", "i1"));

        Assert.Equal("a new app's first deploy, and the templates' infrastructure changed since pass #62", Canary.BeforeDeploy(changed, Now, () => true));
        Assert.Equal("a new app's first deploy, and no canary has passed yet", Canary.BeforeDeploy(null, Now, () => true));
        Assert.Null(Canary.BeforeDeploy(changed, Now, () => false));
        // GitHub is asked only when the answer matters.
        Assert.Null(Canary.BeforeDeploy(Record("pass", Pass(62, "1", "d1", "t1")), Now, () => throw new InvalidOperationException("asked")));
    }

    [Fact]
    public void A_failure_needs_a_canary_when_the_deploy_code_has_never_worked()
    {
        var rec = Record("pass", Pass(62, "1", "d1", "t2"));

        Assert.Equal("its deploy failed, and the factory's deploy code changed since a deploy last worked", Canary.AfterFailure(rec, Now, [null, "d1"], () => false));
        Assert.Null(Canary.AfterFailure(rec, Now, ["d2"], () => true));
        Assert.Null(Canary.AfterFailure(Record("pass", Pass(62, "1", "d2", "t2")), Now, [], () => throw new InvalidOperationException("asked")));
    }

    [Fact]
    public void A_failure_needs_a_canary_when_the_templates_changed_and_the_job_uses_them()
    {
        var rec = Record("pass", Pass(62, "1", "d2", "t1"));

        Assert.Equal("its deploy failed, and the templates it uses changed since pass #62", Canary.AfterFailure(rec, Now, [], () => true));
        Assert.Null(Canary.AfterFailure(rec, Now, [], () => false));
        Assert.Equal("its deploy failed, and no canary has passed yet", Canary.AfterFailure(null, Now, ["d2"], () => true));
    }

    [Fact]
    public void Typical_minutes_is_15_until_three_passes_then_their_median()
    {
        Assert.Equal(15, Canary.TypicalMinutes(null));
        Assert.Equal(15, Canary.TypicalMinutes(Record("pass", Pass(2, "1", "d", "t", finishedAt: "2026-11-10T12:40:00.000Z"), Pass(1, "1", "d", "t"))));
        Assert.Equal(20, Canary.TypicalMinutes(Record("pass",
            Pass(3, "1", "d", "t", finishedAt: "2026-11-10T12:40:00.000Z"),
            Pass(2, "1", "d", "t", finishedAt: "2026-11-10T12:20:30.000Z"),
            Pass(1, "1", "d", "t", finishedAt: "2026-11-10T12:12:00.000Z"))));
    }
}
