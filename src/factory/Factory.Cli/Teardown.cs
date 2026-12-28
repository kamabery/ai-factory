using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>A job's preview taken down and recorded on the job: <c>destroy</c>'s work, and deploy step 9a's (contract, "Deploy").</summary>
internal static class Teardown
{
    /// <summary>Null, or why it failed: that puts the status back, counts it and keeps its error. Callers re-fetch their job.</summary>
    public static string? Run(IDeployService deploy, IBoardSession session, string id, TimeProvider clock)
    {
        var j = session.Board.Job(id);
        var d = j.Node["deploy"]!.AsObject();
        // A destroy that died left 'destroying'; what it had reached is unknown, so not 'up'.
        var before = PsJsonReader.Is(PsJsonReader.Str(d["status"]), "destroying") ? "failed" : PsJsonReader.Str(d["status"]);
        d["status"] = "destroying";
        d["destroyStartedAt"] = Iso.Format(clock.GetUtcNow());
        session.Save();

        var err = deploy.Destroy(session, j);
        j = session.Board.Job(id);
        d = j.Node["deploy"]!.AsObject();
        if (!string.IsNullOrEmpty(err))
        {
            d["status"] = before;
            d["destroyError"] = err;
            d["destroyFailures"] = PsJsonReader.Int(d["destroyFailures"]) + 1;
            session.Save();
            session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", j.Id), ("kind", "destroy"), ("detail", $"failed: {err}")));
            return err;
        }
        d["status"] = "down";
        d["urls"] = null;
        d["appliedAt"] = null;
        d["destroyError"] = null;
        d["destroyFailures"] = 0;
        session.Save();
        session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", j.Id), ("kind", "destroy"), ("detail", "down")));
        return null;
    }
}
