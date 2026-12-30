using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Factory.Core;
using Factory.Runner.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Runner;

/// <summary>
/// runner.ps1: drains the Approved queue, FACTORY_MAX_JOBS at a time, each job in its own temp clone (contract, "Runner"). One job's
/// failure never stalls the queue: it is logged, the job escalated, and the next taken. A usage limit stops the drain once the running jobs end.
/// Returns how the drain ended: drained, usage-limit, fatal: ..., or locked when another runner holds the queue.
/// </summary>
public sealed partial class RunnerLoop(
    IRunnerLock runnerLock, IFactoryCommands factory, IClaudeRunner claude, ILlmProvider provider, IRunnerLog log, IFactoryPaths paths,
    Core.Abstractions.IFileStore files, IRunnerStarter starter, IDotEnv dotEnv, Microsoft.Extensions.Options.IOptions<RunnerOptions> options)
{
    private static readonly string[] Building = [Stages.Build, Stages.Review, Stages.Deploy, Stages.Sre, Stages.Approve, Stages.Gate];
    private static readonly string[] Resumable = [Stages.Build, Stages.Review, Stages.Deploy, Stages.Sre, Stages.Approve];

    /// <summary>False once a proposal could be neither made nor marked failed: this drain asks for no more.</summary>
    private volatile bool _propose = true;

    public string Run()
    {
        using var held = runnerLock.TryTake();
        if (held is null) return "locked";
        log.Write($"start pid={Environment.ProcessId}");
        var how = "stopped";
        try { how = Drain(); }
        catch (Exception e)
        {
            how = $"fatal: {e.Message}";
            log.Write(e.StackTrace ?? "");
        }
        finally { log.Write($"exit {how}"); }
        return how;
    }

    private string Drain()
    {
        // A job execution takes one job whatever the setting (contract, "Runner", "How many at once").
        var slots = options.Value.One ? 1 : MaxJobs.Of(dotEnv);
        var running = new List<Task<string?>>();
        try { return Drain(slots, running); }
        // An error here must not end the process under a job that is still running.
        finally { Task.WhenAll(running).ContinueWith(_ => { }, TaskScheduler.Default).Wait(); }
    }

    private string Drain(int slots, List<Task<string?>> running)
    {
        var canaryRan = false;
        var evaluate = true;
        Task<string?>? evaluation = null;
        string? stop = null;
        while (true)
        {
            foreach (var ended in running.Where(t => t.IsCompleted).ToList())
            {
                running.Remove(ended);
                stop ??= ended.GetAwaiter().GetResult();
                // A job execution takes one job; the next waits for an execution of its own (contract, "Runner").
                if (!options.Value.One || stop is not null) continue;
                if (factory.Run("next").Out.Length > 0 || factory.Run("next", "-Eval").Out.Length > 0 || factory.Run("next", "-Proposal").Out.Length > 0) log.Write(starter.Start());
                stop = "one";
            }

            if (stop is null && running.Count < slots)
            {
                // A failed canary the human queued again runs here on the cloud board (contract, "Canary"), once per drain.
                var id = (canaryRan ? factory.Run("next") : factory.Run("next", "-NeedsCanary")).Out;
                if (id == "canary")
                {
                    canaryRan = true;
                    var c = factory.Run("canary");
                    log.Write(c.Code == 0 ? "canary pass" : $"canary failed: {CanaryPrefix().Replace(c.Err, "")}");
                    continue;
                }
                if (id.Length > 0)
                {
                    var (job, refused) = Take(id);
                    if (job is not null)
                    {
                        running.Add(job);
                        continue;
                    }
                    // Beside a running job the board may have changed since next (a usage limit, say): ask again.
                    if (running.Count == 0) stop = $"fatal: {refused}";
                    else log.Write($"take {id} refused");
                }
                else if (evaluate && evaluation is null or { IsCompleted: true } && factory.Run("next", "-Eval").Out is { Length: > 0 } due)
                {
                    // No approved job can be taken: an evaluation that is due has the slot, one at a time (spec 36).
                    var marked = factory.Run("eval-mark", due, "running");
                    evaluate = marked.Code == 0;
                    if (evaluate) running.Add(evaluation = Task.Factory.StartNew(() => Evaluate(due), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
                    else log.Write($"eval {due} not started: {marked.Err}");
                    continue;
                }
                else if (_propose && evaluation is null or { IsCompleted: true } && factory.Run("next", "-Proposal").Out is { Length: > 0 } issue)
                {
                    // The same slot, after the evaluations: they are what an issue is made from.
                    running.Add(evaluation = Task.Factory.StartNew(() => Propose(issue), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
                    continue;
                }
                else if (running.Count == 0)
                {
                    // Previews that outlived their work; a failure here must not read as a failed drain.
                    var sw = factory.Run("sweep");
                    if (sw.Code != 0) log.Write($"sweep failed: {sw.Err}");
                    else if (sw.Out.Length > 0) log.Write($"sweep started: {NewLines().Replace(sw.Out, " ")}");
                    return "drained";
                }
            }

            if (running.Count == 0) return stop!;
            Task.WaitAny([.. running], stop is null && running.Count < slots ? options.Value.Poll : Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Moves the queue's head into Building and starts its pass; no pass, and why, when the move is refused.</summary>
    private (Task<string?>? Pass, string? Refused) Take(string id)
    {
        // A redeployed job resumes at deploy, and a resumed one at the stage a usage limit stopped it in, continuing
        // that claude session; everything else starts at build.
        var sj = StatusJob(id);
        var resume = PsJsonReader.Str(sj?["resume"]);
        var session = PsJsonReader.Str(sj?["resumeSession"]) ?? "";
        var to = PsJsonReader.In(resume, Resumable) ? resume! : Stages.Build;
        if (factory.Run("set-stage", id, to, "-By", "runner").Code != 0)
            return (null, $"set-stage {id} {to} refused");
        log.Write($"take {id}");
        return (Task.Factory.StartNew(() => Pass(id, session), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default), null);
    }

    /// <summary>One job's pass, whose errors are its own: logged, and the job escalated.</summary>
    private string? Pass(string id, string session)
    {
        try { return TakeJob(id, session); }
        catch (Exception e)
        {
            log.Write($"error {id}: {e.Message}\n{e.StackTrace}");
            if (PsJsonReader.In(Stage(id), Building)) Escalate(id, $"runner error: {e.Message}");
            return null;
        }
        finally { log.Write($"stage {id} {Stage(id)}"); }
    }

    /// <summary>One job's pass. Returns how the drain ends when it must stop (a usage limit), else null.</summary>
    private string? TakeJob(string id, string session)
    {
        // The run mode decides the provider; a job's own provider field (older factories) is ignored.
        IReadOnlyDictionary<string, string?> childEnv;
        try { childEnv = provider.ChildEnvironment(); }
        catch (FactoryException e)
        {
            log.Write($"provider {id} failed: provider: {e.Message}");
            Escalate(id, $"provider: {e.Message}");
            return null;
        }
        // Contract, "Run mode": every subagent in the foreground, so the pass ends only when they have (cloud J-003).
        childEnv = new Dictionary<string, string?>(childEnv) { ["CLAUDE_CODE_DISABLE_BACKGROUND_TASKS"] = "1" };

        var co = factory.Run("checkout", id);
        if (co.Code != 0)
        {
            log.Write($"checkout {id} failed: {co.Err}");
            Escalate(id, $"work dir: {co.Err}");
            return null;
        }
        var wt = co.Out;
        var jobDir = paths.JobDir(id);
        var n = files.Files(jobDir).Count(f => Path.GetDirectoryName(f.Path) == Path.GetFullPath(jobDir) && RunLog().IsMatch(Path.GetFileName(f.Path))) + 1;
        var runLog = $"run-{n}.jsonl";
        var state = paths.Home.Replace('\\', '/');
        var templates = Path.GetFullPath(Path.Combine(paths.ScriptsDir, "..", "templates")).Replace('\\', '/');
        var runCmd = $"/factory:factory run {id} {state} {templates}";
        var prompt = session.Length > 0
            ? $"A usage limit stopped this run, and it has reset. Continue `{runCmd}` from where you stopped: read the job's stage with `status -Json` first, and re-run the current step's agent if its file is missing."
            : runCmd;
        var run = claude.Run(id, prompt, wt, Path.Combine(jobDir, runLog), childEnv, session);
        var result = run.Result;
        log.Write($"claude {id} exit={run.Code} result={(result is null ? "no" : "yes")}");

        if (result is not null && result.ContainsKey("total_cost_usd"))
        {
            var ms = result.ContainsKey("duration_ms") ? PsJsonReader.Text(result["duration_ms"]) : "0";
            // A refused cost is an error finishing the job.
            var cost = factory.Run("set-cost", id, PsJsonReader.Text(result["total_cost_usd"]), ms);
            if (cost.Code != 0) throw new InvalidOperationException($"set-cost {id} refused (exit {cost.Code})");
            var usage = result["usage"] as JsonObject;
            log.Write($"cost {id} usd={PsJsonReader.Text(result["total_cost_usd"])} ms={ms} in={Tokens(usage, "input_tokens")} out={Tokens(usage, "output_tokens")}");
        }

        // A usage limit (the subscription's, or a Foundry 429) is no one's decision: flag it with the session to
        // continue, and stop, since the next job would hit the same limit. next holds the queue.
        if (UsageLimited(result) && PsJsonReader.In(Stage(id), Resumable) && result!.ContainsKey("session_id"))
        {
            var text = result.ContainsKey("result") ? PsJsonReader.Text(result["result"]) : "usage limit";
            string[] resets = run.ResetsAt is { } at ? ["-ResetsAt", Iso.Format(at)] : [];
            if (factory.Run(["set-stage", id, "ready", "-By", "runner", "-Reason", "usage-limit", "-Detail", text, "-Session", PsJsonReader.Text(result["session_id"]), .. resets]).Code == 0)
                return "usage-limit";
        }

        // The approver approved and only the gate is left; run it rather than escalate.
        if (PsJsonReader.Is(Stage(id), Stages.Gate)) factory.Run("gate", id);

        if (PsJsonReader.In(Stage(id), Building))
        {
            var why = run.Code != 0 ? $"claude exited with exit {run.Code}" : "claude finished but the job is still in Building";
            if (result is not null && PsJsonReader.Truthy(result["is_error"]) && result.ContainsKey("result")) why += $": {PsJsonReader.Text(result["result"])}";
            Escalate(id, $"{why}; see {runLog}");
        }

        // Push the branch and open the PR, so the human reviews it on GitHub. merge publishes again. escalated lands a
        // deployable job in blocked, which is published too.
        if (PsJsonReader.In(Stage(id), Stages.Ready, Stages.Blocked))
        {
            var pub = factory.Run("publish", id);
            if (pub.Code != 0) log.Write($"publish {id}: {pub.Err}");
        }
        return null;
    }

    /// <summary>
    /// A done job's evaluation, in the evaluator's own claude pass, recorded as the factory's with the issues it met
    /// (contract, "The factory's evaluation"). Returns how the drain ends when it must stop (a usage limit), else null.
    /// </summary>
    private string? Evaluate(string id)
    {
        try
        {
            log.Write($"eval {id}");
            var jobDir = paths.JobDir(id);
            var file = Path.Combine(jobDir, "eval.md");
            files.DeleteFile(file);
            var n = files.Files(jobDir).Count(f => Path.GetDirectoryName(f.Path) == Path.GetFullPath(jobDir) && EvalLog().IsMatch(Path.GetFileName(f.Path))) + 1;
            var ideaDir = PsJsonReader.Str(StatusJob(id)?["idea"]) is { Length: > 0 } idea ? Path.Combine(paths.Home, "ideas", idea) : null;
            var prompt = $"Evaluate {id}. Its folder is {Slashes(jobDir)}{(ideaDir is null ? "" : $", and its idea's folder is {Slashes(ideaDir)}")}. "
                + $"Follow the template {Slashes(Path.GetFullPath(Path.Combine(paths.ScriptsDir, "..", "templates", "eval.md")))} and write {Slashes(file)}.";
            var run = claude.Evaluate(id, prompt, jobDir, ideaDir, Path.Combine(jobDir, $"eval-{n}.jsonl"), provider.ChildEnvironment());
            var result = run.Result;
            var usd = result is not null && result.ContainsKey("total_cost_usd") ? PsJsonReader.Text(result["total_cost_usd"]) : "0";

            string why;
            if (files.ReadText(file) is not null)
            {
                var recorded = factory.Run("eval", id, "-File", file, "-By", "factory", "-Cost", usd);
                if (recorded.Code == 0)
                {
                    log.Write($"eval {id} recorded usd={usd}");
                    RecordIssues(id, file);
                    RecordChecklist(id, file);
                    return null;
                }
                why = recorded.Err;
            }
            else if (UsageLimited(result))
            {
                string[] resets = run.ResetsAt is { } at ? ["-ResetsAt", Iso.Format(at)] : [];
                factory.Run(["eval-mark", id, "limited", "-Detail", PsJsonReader.Text(result!["result"]), "-Cost", usd, .. resets]);
                log.Write($"eval {id} stopped by a usage limit");
                return "usage-limit";
            }
            else
            {
                why = run.Code != 0 ? $"claude exited with exit {run.Code}" : "claude finished without writing eval.md";
                if (result is not null && PsJsonReader.Truthy(result["is_error"]) && result.ContainsKey("result")) why += $": {PsJsonReader.Text(result["result"])}";
                why += $"; see eval-{n}.jsonl";
            }
            log.Write($"eval {id} failed: {why}");
            factory.Run("eval-mark", id, "failed", "-Detail", why, "-Cost", usd);
        }
        catch (Exception e)
        {
            log.Write($"error eval {id}: {e.Message}\n{e.StackTrace}");
            factory.Run("eval-mark", id, "failed", "-Detail", $"runner error: {e.Message}");
        }
        return null;
    }

    /// <summary>
    /// The fix of an issue, proposed in the issue-fixer's own claude pass on a clone of the repo it belongs in (contract, "Issues", "A proposal").
    /// Returns how the drain ends when it must stop (a usage limit), else null.
    /// </summary>
    private string? Propose(string id)
    {
        string why, usd = "0";
        try
        {
            log.Write($"propose {id}");
            var dir = Path.Combine(paths.Home, "issues", id);
            var started = factory.Run("issue", "start", id);
            if (started.Code != 0) why = started.Err;
            else
            {
                var file = Path.Combine(dir, "proposal.md");
                var n = files.Files(dir).Count(f => ProposeLog().IsMatch(Path.GetFileName(f.Path))) + 1;
                var run = claude.Propose(id, $"Propose the fix of {id}. Its folder is {Slashes(dir)}: read facts.json there first. You are in a clone of the repo that gets the fix. "
                    + $"A spec follows {Slashes(Path.GetFullPath(Path.Combine(paths.ScriptsDir, "..", "templates", "spec.md")))}.",
                    started.Out.Trim(), dir, Path.Combine(dir, $"propose-{n}.jsonl"), provider.ChildEnvironment());
                var result = run.Result;
                if (result is not null && result.ContainsKey("total_cost_usd")) usd = PsJsonReader.Text(result["total_cost_usd"]);
                if (files.ReadText(file) is not null)
                {
                    var taken = factory.Run("issue", "proposed", id, "-File", file, "-Cost", usd);
                    if (taken.Code == 0)
                    {
                        log.Write($"propose {id} recorded usd={usd}");
                        return null;
                    }
                    why = taken.Err;
                }
                else if (UsageLimited(result))
                {
                    string[] resets = run.ResetsAt is { } at ? ["-ResetsAt", Iso.Format(at)] : [];
                    factory.Run(["issue", "limited", id, "-Detail", PsJsonReader.Text(result!["result"]), "-Cost", usd, .. resets]);
                    log.Write($"propose {id} stopped by a usage limit");
                    return "usage-limit";
                }
                else
                {
                    why = run.Code != 0 ? $"claude exited with exit {run.Code}" : "claude finished without writing proposal.md";
                    if (result is not null && PsJsonReader.Truthy(result["is_error"]) && result.ContainsKey("result")) why += $": {PsJsonReader.Text(result["result"])}";
                    why += $"; see propose-{n}.jsonl";
                }
            }
        }
        catch (Exception e)
        {
            why = $"runner error: {e.Message}";
            log.Write($"error propose {id}: {e.Message}\n{e.StackTrace}");
        }
        log.Write($"propose {id} failed: {why}");
        // One that cannot even be marked would be due for ever.
        if (factory.Run("issue", "failed", id, "-Detail", why, "-Cost", usd).Code != 0) _propose = false;
        return null;
    }

    /// <summary>The issues it met (contract, "Issues"). The evaluation stands whatever comes of it.</summary>
    private void RecordIssues(string id, string file)
    {
        var r = factory.Run("issue", "record", id, "-File", file);
        var said = r.Code == 0 ? string.Join("; ", PsText.Lines(r.Out).Where(l => l.Length > 0)) : r.Err;
        if (said.Length > 0) log.Write($"issues {id}: {said}");
    }

    /// <summary>What it recommends for the checklist (contract, "The checklist"). The evaluation stands whatever comes of it.</summary>
    private void RecordChecklist(string id, string file)
    {
        var r = factory.Run("checklist", "record", id, "-File", file);
        var said = r.Code == 0 ? string.Join("; ", PsText.Lines(r.Out).Where(l => l.Length > 0)) : r.Err;
        if (said.Length > 0) log.Write($"checklist {id}: {said}");
    }

    /// <summary>The subscription's limit, or a Foundry 429.</summary>
    private static bool UsageLimited(JsonObject? result) =>
        result is not null && (PsJsonReader.Is(PsJsonReader.Str(result["api_error"]), "usage_limit_reached") || PsJsonReader.Text(result["api_error_status"]) == "429");

    private static string Slashes(string path) => path.Replace('\\', '/');

    private static string Tokens(JsonObject? usage, string key) => usage?[key] is { } n ? PsJsonReader.Text(n) : "0";

    private void Escalate(string id, string detail) => factory.Run("set-stage", id, "ready", "-By", "runner", "-Reason", "escalated", "-Detail", detail);

    private JsonObject? StatusJob(string id)
    {
        try
        {
            return (JsonNode.Parse(factory.Run("status", "-Json").Out)?["jobs"] as JsonArray)?
                .OfType<JsonObject>().FirstOrDefault(j => PsJsonReader.Is(PsJsonReader.Str(j["id"]), id));
        }
        catch (JsonException) { return null; }
    }

    private string Stage(string id) => PsJsonReader.Text(StatusJob(id)?["stage"]);

    [GeneratedRegex(@"^run-.*\.jsonl$", RegexOptions.IgnoreCase)] private static partial Regex RunLog();
    [GeneratedRegex(@"^eval-\d+\.jsonl$", RegexOptions.IgnoreCase)] private static partial Regex EvalLog();
    [GeneratedRegex(@"^propose-\d+\.jsonl$", RegexOptions.IgnoreCase)] private static partial Regex ProposeLog();
    [GeneratedRegex("^factory: canary failed: ")] private static partial Regex CanaryPrefix();
    [GeneratedRegex(@"\r?\n")] private static partial Regex NewLines();
}
