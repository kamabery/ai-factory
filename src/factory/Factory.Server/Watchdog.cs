using System.Text.Json.Nodes;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Server.Abstractions;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Server;

/// <summary>
/// serve.ps1's Invoke-Watchdog and Invoke-PrSync. The watchdog starts the runner when Approved is not empty, or an evaluation or an issue's proposal is due, and no live
/// runner holds runner.lock (one that died, or an approval made outside the dashboard); a lock younger than 5 s may not
/// hold its PID yet. PR sync starts factory.ps1 sync-prs, detached, while a ready job has a PR the human may have merged.
/// </summary>
public sealed class Watchdog(
    BoardFile board, IFactoryPaths paths, IFileStore files, IFactoryLauncher launcher, IRunnerStarter runner, IStateLeases leases, IFactoryCalls factory, IProcessProbe procs,
    IdeaSessions ideas, WriteGate gate, IOptions<ServerOptions> options, TimeProvider clock, ILogger<Watchdog> log) : BackgroundService
{
    /// <summary>How long a started runner execution may take to start and take the runner lease.</summary>
    private static readonly TimeSpan ExecutionStart = TimeSpan.FromMinutes(3);

    /// <summary>How long after a usage limit resets its job is resumed.</summary>
    private static readonly TimeSpan AfterReset = TimeSpan.FromMinutes(2);

    private DateTimeOffset? _executionStarted;
    private DateTimeOffset _nextWatch = DateTimeOffset.MinValue;
    private DateTimeOffset _nextSync = DateTimeOffset.MinValue;

    /// <summary>How often merged PRs are looked at for the issues they fix.</summary>
    private static readonly TimeSpan IssueSync = TimeSpan.FromMinutes(5);
    private DateTimeOffset _nextIssues = DateTimeOffset.MinValue;

    /// <summary>How soon the sync is started again for an issue that has not followed its job: a merge or a discard may still hold the board.</summary>
    private static readonly TimeSpan EndedRetry = TimeSpan.FromSeconds(30);
    private DateTimeOffset _nextEnded = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Tick();
            try { await Task.Delay(TimeSpan.FromMilliseconds(250), clock, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    public void Tick()
    {
        var now = clock.GetUtcNow();
        if (now >= _nextWatch)
        {
            _nextWatch = now.AddSeconds(options.Value.WatchdogSeconds);
            try { ResumeLimited(now); } catch (Exception e) { log.LogWarning("resume: {Message}", e.Message); }
            try { if (now >= _nextEnded && AnyFixEnded()) (_nextEnded, _nextIssues) = (now + EndedRetry, now); } catch (Exception e) { log.LogWarning("issues: {Message}", e.Message); }
            try { Watch(now); } catch (Exception e) { log.LogWarning("watchdog: {Message}", e.Message); }
            // Session writes keep their order: skip this tick's sweep while a write holds the gate.
            using var held = gate.TryEnter();
            if (held is not null)
            {
                try { ideas.Sweep(); }
                catch (Exception e) { log.LogWarning("session sweep: {Message}", e.Message); }
            }
        }
        if (now >= _nextSync)
        {
            _nextSync = now.AddSeconds(options.Value.PrSyncSeconds);
            try
            {
                if (board.Jobs().Any(j => BoardFile.Str(j, "stage") == "ready" && IdeaSessions.Truthy(j["pr"]))) launcher.StartDetached(["sync-prs"]);
            }
            catch (Exception e) { log.LogWarning("pr sync: {Message}", e.Message); }
        }
        if (now >= _nextIssues)
        {
            _nextIssues = now + IssueSync;
            try
            {
                if (AnyIssue(IssueList.Open, IssueList.Writing, IssueList.Asking, IssueList.Proposed, IssueList.Fixing)) launcher.StartDetached(["issue", "sync"]);
            }
            catch (Exception e) { log.LogWarning("issue sync: {Message}", e.Message); }
        }
    }

    /// <summary>Whether an issue's job is done, discarded or off the board, and the issue still says it is being fixed: the person looks right after the merge.</summary>
    private bool AnyFixEnded()
    {
        var open = board.Jobs().Where(j => BoardFile.Str(j, "stage") is not ("done" or "discarded")).Select(j => BoardFile.Str(j, "id")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Issues().Any(i => IssueList.Status(i) == IssueList.Fixing && !open.Contains(BoardFile.Str(i, "job")));
    }

    private bool AnyIssue(params string[] statuses) => Issues().Any(i => statuses.Contains(IssueList.Status(i)));

    /// <summary>None when they cannot be read, which must not keep a job from its runner; the Issues tab says so.</summary>
    private IReadOnlyList<JsonObject> Issues()
    {
        try { return [.. IssueList.Parse(files.ReadText(Path.Combine(paths.Home, "issues.json"))).Items]; }
        catch (FactoryException e)
        {
            log.LogWarning("issues: {Message}", e.Message);
            return [];
        }
    }

    /// <summary>A job a usage limit stopped goes on by itself once the limit has reset (spec 38).</summary>
    private void ResumeLimited(DateTimeOffset now)
    {
        var due = board.Jobs().Where(j => BoardFile.Str(j, "stage") is "ready" or "blocked" && j["flag"] is JsonObject f
            && BoardFile.Str(f, "reason") == "usage-limit" && Iso.Parse(BoardFile.Str(f, "resetsAt")) is { } at && now >= at + AfterReset)
            .Select(j => BoardFile.Str(j, "id")!).ToList();
        if (due.Count == 0) return;
        using var held = gate.TryEnter();
        if (held is null) return;
        foreach (var id in due.Where(id => !gate.IsMerging(id)))
        {
            var r = factory.Run("resume", id, "-By", "watchdog");
            if (!r.Ok) log.LogWarning("resume {Id}: {Message}", id, r.Message);
        }
    }

    private bool Next(string what) => factory.Run("next", what).Message.Trim().Length > 0;

    private void Watch(DateTimeOffset now)
    {
        var queued = board.Jobs().Any(j => BoardFile.Str(j, "stage") is "approved" or "canary");
        // An evaluation the factory owes needs a runner too (spec 36); next says whether it is due.
        var owed = board.Jobs().Any(j => j["eval"] is JsonObject e && BoardFile.Str(e, "status") is JobEval.Pending or JobEval.Running);
        var asked = AnyIssue(IssueList.Writing);
        if (!queued && !owed && !asked) return;
        if (runner.StartsExecutions)
        {
            // The runner is in another container: alive while it holds the lease, or while one it started is starting.
            if (_executionStarted is { } at && now - at < ExecutionStart) return;
            if (leases.Held("runner")) return;
        }
        else
        {
            var lockPath = Path.Combine(paths.Home, "runner.lock");
            if (files.Stat(lockPath) is { } stat)
            {
                if (new DateTimeOffset(stat.LastWriteTicks, TimeSpan.Zero) > now.AddSeconds(-5)) return;
                if (ServerFiles.LockHolder(files, lockPath) is { } pid && procs.IsAlive(pid)) return;
            }
        }
        // An execution that can take nothing (a queue held by a usage limit) only drains and exits, billed each time.
        var job = queued && (!runner.StartsExecutions || Next("-NeedsCanary"));
        if (!job && !(owed && Next("-Eval")) && !(asked && Next("-Proposal"))) return;
        var started = runner.Start();
        _executionStarted = now;
        files.AppendText(Path.Combine(paths.Home, "runner.log"), $"{now.UtcDateTime:o} watchdog: {started}{Environment.NewLine}");
    }
}
