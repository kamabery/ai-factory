using System.Text;
using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Cli;

/// <summary>
/// <c>deploy &lt;id&gt;</c> (contract, "Deploy"): one attempt at the job's preview. A pass moves the job to approve; a failure
/// writes deploy-&lt;a&gt;.log, exits 1 and leaves the job in deploy, or on the fifth attempt blocks it deploy-failed. A
/// missing GitHub App permission gives the attempt back and blocks it github-permission. A bootstrap never deploys.
/// </summary>
public sealed class DeployCommand(IDeployService deploy, IPlatform platform, IFactoryPaths paths, IFileStore files, IDotEnv dotEnv, IGitClient git,
    IPause pause, IOptions<DeployOptions> options, TimeProvider clock) : ICommand
{
    public string Name => "deploy";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var id = args.Arg(1);
        var j = session.Board.Job(id);
        Transitions.RequireStage(j, [Stages.Deploy], "deploy");
        var skip = j.IsBootstrap ? Verdicts.BootstrapNoDeploy
            : Preview.NothingToDeploy(files, paths.WorkDir(j.Id)) ? Verdicts.NothingToDeploy : null;
        if (skip is not null)
        {
            // Earlier attempts' record would otherwise keep showing a failed preview.
            if (j.Node["deploy"] is JsonObject old) old["status"] = "down";
            BoardMoves.Move(session, j, Stages.Approve, "orchestrator", clock);
            session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", j.Id), ("kind", "note"), ("detail", skip)));
            return CommandResult.Ok($"skipped: {skip}");
        }
        var deploysOn = Deploys.On(dotEnv);
        if (!deploysOn) throw new FactoryException("deploy refused: deploys are off (FACTORY_DEPLOYS in .env)");
        // Spec 34: no attempt is spent, as no agent can fix it: destroy.yml has to be on the target's main.
        if (deploy.NotMigrated(j.Target ?? "", paths.WorkDir(j.Id)) is { Length: > 0 } why)
        {
            BoardMoves.Move(session, j, Transitions.EscalationStage(j, deploysOn), "orchestrator", clock, "environment", why);
            throw new FactoryException($"deploy refused: {why}");
        }
        j = WaitDestroy(session, j);
        var d = Preview.Record(j);
        // Still applying: the last attempt's process died before it recorded a result (J-019: the devops agent's shell
        // call ended at 20 minutes, against a run of up to an hour). This resumes that attempt, not a new one.
        var resume = PsJsonReader.Is(PsJsonReader.Str(d["status"]), "applying");
        // Died while waking the platform (spec 24): that attempt is resumed, but nothing was dispatched for it.
        var died = resume || PsJsonReader.Is(PsJsonReader.Str(d["status"]), "waking");
        // The live preview's applied head; a failed or half-applied preview gets a full deploy.
        var since = PsJsonReader.Is(PsJsonReader.Str(d["status"]), "up") && PsJsonReader.Str(d["sha"]) is { Length: > 0 } sha ? sha : null;
        if (!died && PsJsonReader.Int(d["attempts"]) >= Preview.MaxAttempts)
            throw new FactoryException($"deploy refused: {j.Id} has used its {Preview.MaxAttempts} attempts");
        if (!died) d["attempts"] = PsJsonReader.Int(d["attempts"]) + 1;
        d["round"] = j.Round;
        var attempt = PsJsonReader.Int(d["attempts"]);

        var res = Wake(session, j, d) ?? Apply(session, id, resume, since);
        j = session.Board.Job(id);
        d = j.Node["deploy"]!.AsObject();
        // Destroy needs the last head that was pushed, so an attempt that pushed none keeps it.
        if (res.Sha is not null) d["sha"] = res.Sha;
        d["run"] = res.Run;
        if (res.DestroyAt is not null) d["destroyAt"] = res.DestroyAt;
        if (res.Urls is not null) d["urls"] = res.Urls;
        if (res.Ok)
        {
            d["status"] = "up";
            d["appliedAt"] = Iso.Format(clock.GetUtcNow());
            session.Save();
            var frontend = PsJsonReader.Str(res.Urls?["frontend"]);
            var api = PsJsonReader.Str(res.Urls?["api"]);
            session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", j.Id), ("kind", "deploy"), ("detail", $"up {(string.IsNullOrEmpty(frontend) ? api : frontend)}")));
            // Step 6a (spec 28): flags with no store to register them in.
            if (res.Note is not null) session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", j.Id), ("kind", "note"), ("detail", res.Note)));
            // Step 8 (spec 27): on to the SRE stage when there is telemetry to judge and code to judge it on.
            var skipSre = SreSkip(j, res.Telemetry);
            BoardMoves.Move(session, j, skipSre is null ? Stages.Sre : Stages.Approve, "orchestrator", clock);
            if (skipSre is not null) session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", j.Id), ("kind", "note"), ("detail", $"sre skipped: {skipSre}")));
            return CommandResult.Ok($"frontend: {frontend}", $"api: {api}");
        }

        d["status"] = "failed";
        session.Save();
        var log = Path.Combine(paths.JobDir(j.Id), $"deploy-{attempt}.log");
        files.EnsureDirectory(Path.GetDirectoryName(log)!);
        files.WriteAtomic(log, new UTF8Encoding(false).GetBytes(res.Log + Environment.NewLine));
        var first = FirstError.Of(res.Log);
        session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", j.Id), ("kind", "deploy"), ("detail", $"failed (attempt {attempt}): {first}")));
        if (GitHubErrors.AppNeedsPattern.Match(res.Log) is { Success: true } m)
        {
            // Not the change's fault: give the attempt back and wait for a human to add the permission.
            var needs = GitHubErrors.AppNeeds(m.Groups[1].Value);
            d["attempts"] = PsJsonReader.Int(d["attempts"]) - 1;
            BoardMoves.Move(session, j, Transitions.EscalationStage(j, deploysOn), "orchestrator", clock, "github-permission", needs);
            throw new FactoryException($"deploy refused by GitHub: {needs}; then run: factory redeploy {j.Id}");
        }
        if (attempt >= Preview.MaxAttempts) BoardMoves.Move(session, j, Transitions.EscalationStage(j, deploysOn), "orchestrator", clock, "deploy-failed", first);
        throw new FactoryException($"deploy attempt {attempt} failed: {first}; see deploy-{attempt}.log (factory deploy-log {j.Id})");
    }

    /// <summary>
    /// Why the job does not qualify for the SRE stage (contract, "The SRE stage"), or null when it does: step 7b skipped,
    /// or every change is Markdown or under docs/. A diff that cannot be read does not skip it.
    /// </summary>
    private string? SreSkip(Job j, TelemetryOutcome? telemetry)
    {
        if (telemetry?.Status == "skipped") return $"telemetry skipped ({telemetry.Reason})";
        var wt = paths.WorkDir(j.Id);
        var @base = git.Run(wt, "rev-parse", "--verify", "--quiet", "refs/remotes/factory/base").Code == 0 ? "factory/base" : "origin/main";
        var d = git.Run(wt, "-c", "core.quotePath=false", "diff", "--name-only", $"{@base}...HEAD");
        if (d.Code != 0) return null;
        var changed = d.Out.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        return changed.All(p => p.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || p.StartsWith("docs/", StringComparison.OrdinalIgnoreCase))
            ? "docs only" : null;
    }

    /// <summary>
    /// Spec 24: a platform that is not awake is started within the attempt (<c>waking</c>), the board lock released.
    /// Null to go on, or the failed attempt, which keeps the preview's last head and run.
    /// </summary>
    private DeployAttempt? Wake(IBoardSession session, Job j, JsonObject d)
    {
        try
        {
            if (!platform.Configured || platform.Status() == "awake") return null;
            d["status"] = "waking";
            session.Save();
            session.Unlocked(() => platform.Start());
            return null;
        }
        catch (FactoryException e)
        {
            var now = session.Board.Job(j.Id).Node["deploy"]!;
            return new DeployAttempt(false, PsJsonReader.Str(now["sha"]), PsJsonReader.Str(now["run"]), null, null, $"## Platform\n{e.Message}");
        }
    }

    /// <summary>Step 0b: waits, lock released, while a destroy (sweep's, of an expired preview) is taking this preview down.</summary>
    private Job WaitDestroy(IBoardSession session, Job j)
    {
        while (j.Deploy is { } d && PsJsonReader.Is(d.Status, "destroying") && Sweep.DestroyRunning(d.DestroyStartedAt, clock.GetUtcNow(), options.Value.DestroyStale))
        {
            session.Unlocked(() => pause.Sleep(TimeSpan.FromSeconds(Math.Max(1, options.Value.Poll))));
            j = session.Board.Job(j.Id);
            Transitions.RequireStage(j, [Stages.Deploy], "deploy");
        }
        return j;
    }

    private DeployAttempt Apply(IBoardSession session, string id, bool resume, string? since)
    {
        var j = session.Board.Job(id);
        j.Node["deploy"]!["status"] = "applying";
        session.Save();
        return deploy.Attempt(session, j, resume, since);
    }
}
