using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Cli;

/// <summary>
/// canary.ps1 (contract, "Canary"). The deploy path is tested against stubs, which encode our assumptions about GitHub,
/// Azure and Terraform; the canary tests the real thing, through the same steps as <c>deploy</c> 3-7 with the dispatch on
/// <c>main</c>. A passing canary has proved the deploy, and a destroy takes as long again, so nothing waits for its
/// teardown; a teardown that fails does not fail the canary, and <c>sweep</c> retries it.
/// </summary>
public sealed partial class CanaryService(
    IDeployService deploy, IPreviewState state, ICanary canary, ICanaryLock canaryLock, IGitHub github, IGitClient git, IToolRunner tools,
    IFileStore files, IFactoryPaths paths, IDotEnv dotEnv, IFactoryLauncher launcher, IPause pause, IPlatform platform, ITelemetryProof telemetry, TimeProvider clock,
    IOptions<DeployOptions> options) : ICanaryService
{
    private DeployOptions O => options.Value;
    private static string Nl => Environment.NewLine;
    private string CanaryPath => Path.Combine(paths.Home, "canary.json");
    private string Now => Iso.Format(clock.GetUtcNow());

    public string Run(IBoardSession session, bool force, bool full)
    {
        if (!Deploys.On(dotEnv)) throw new FactoryException("canary refused: deploys are off (FACTORY_DEPLOYS in .env)");
        if (!force && !full && Read() is { } last && PsJsonReader.Is(PsJsonReader.Str(last["status"]), "pass")
            && PsJsonReader.Is(PsJsonReader.Str(last["fingerprint"]), canary.Fingerprint()))
            return "canary: up to date";
        WaitTeardown(session);
        var (err, rec) = Execute(session, Take("canary"), full, null, null);
        if (err is not null) throw new FactoryException($"canary failed: {err}; see {PsJsonReader.Text(rec["log"])}");
        return $"canary: pass ({PsJsonReader.Text(rec["urls"]?["api"])})";
    }

    public CanaryVerdict ForJob(IBoardSession session, string job, string why)
    {
        var inputs = Inputs(canary.Inputs()).ToJsonString();
        var followed = false;
        try
        {
            while (true)
            {
                // Another job's canary ended while this one waited for it: its result is this job's too.
                if (followed && Read() is { } ended && PsJsonReader.In(PsJsonReader.Str(ended["status"]), "pass", "failed") && ended["inputs"]?.ToJsonString() == inputs)
                    return Verdict(PsJsonReader.Str(ended["error"]), ended);
                WaitTeardown(session);
                if (canaryLock.TryTake(out _) is { } held)
                {
                    var (err, rec) = Execute(session, held, false, job, why);
                    return Verdict(err, rec);
                }
                // The lock is also a teardown's; only a run that is going has a result to wait for.
                followed |= PsJsonReader.Is(PsJsonReader.Str(Read()?["status"]), "running");
                session.Unlocked(() => pause.Sleep(TimeSpan.FromSeconds(Math.Max(1, O.Poll))));
            }
        }
        catch (FactoryException e) { return new CanaryVerdict(false, e.Message); }
    }

    private static CanaryVerdict Verdict(string? err, JsonObject rec) => new(string.IsNullOrEmpty(err), string.IsNullOrEmpty(err) ? null : err, PsJsonReader.Str(rec["log"]));

    /// <summary>One run under <paramref name="held"/>, recorded, its teardown started: its first error, or null, and its record.</summary>
    private (string? Error, JsonObject Record) Execute(IBoardSession session, IDisposable held, bool full, string? job, string? why)
    {
        string? err = null;
        JsonObject rec;
        using (held)
        {
            var last = Read();
            var repo = canary.Repo();
            var sc = canary.Options();
            var n = 1 + (last is null ? 0 : PsJsonReader.Int(last["n"]));
            // Spec 24: a platform that is not awake is woken first, as the wake phase; a status az refuses fails the run there.
            string? wakeErr = null;
            bool waking;
            try { waking = platform.Configured && platform.Status() != "awake"; }
            catch (FactoryException e) { (waking, wakeErr) = (true, e.Message); }
            rec = new JsonObject
            {
                ["fingerprint"] = canary.Fingerprint(), ["status"] = "running", ["error"] = null, ["repo"] = repo, ["sha"] = null, ["urls"] = null,
                ["log"] = $"canary-{n}.log", ["startedAt"] = Now, ["finishedAt"] = null, ["n"] = n, ["full"] = full, ["job"] = job, ["why"] = why,
                ["version"] = canary.Version, ["phase"] = waking ? "wake" : "scaffold", ["deploy"] = null, ["run"] = null, ["inputs"] = Inputs(canary.Inputs()),
                // Carried over from the last record, so the reasons and the typical duration survive a failure.
                ["passes"] = last?["passes"] is JsonArray kept ? kept.DeepClone() : new JsonArray(),
            };
            Save(rec);
            session.Share("canary.json");
            var log = new List<string>();
            // Each phase is saved and shared as it starts, so a dashboard in another container follows it.
            void Phase(string? phase) { rec["phase"] = phase; Save(rec); session.Share("canary.json"); }
            void Progress(JsonObject run)
            {
                rec["run"] = PsJsonReader.Str(run["html_url"]);
                var jobs = github.Send(HttpMethod.Get, $"/repos/{repo}/actions/runs/{PsJsonReader.Text(run["id"])}/jobs").Body?["jobs"] as JsonArray ?? [];
                var counts = new JsonObject
                {
                    ["done"] = jobs.OfType<JsonObject>().Count(j => PsJsonReader.Is(PsJsonReader.Str(j["status"]), "completed")), ["total"] = jobs.Count,
                };
                if (rec["deploy"]?.ToJsonString() == counts.ToJsonString()) return;
                rec["deploy"] = counts;
                Phase("deploy");
            }
            // As canary.ps1's if ($err): an empty error is none.
            session.Unlocked(() => err = ((waking ? Wake(wakeErr, log, Phase) : null) ?? RunCanary(repo, sc, rec, log, full, Phase, Progress)) is { Length: > 0 } e ? e : null);

            files.WriteAtomic(Path.Combine(paths.Home, PsJsonReader.Text(rec["log"])), new UTF8Encoding(false).GetBytes(string.Join("\n\n", log) + Nl));
            rec["status"] = err is null ? "pass" : "failed";
            rec["error"] = err;
            rec["finishedAt"] = Now;
            rec["phase"] = null;
            rec["teardown"] = new JsonObject { ["status"] = "destroying", ["error"] = null, ["startedAt"] = Now, ["failures"] = 0 };
            if (err is null) AddPass(rec);
            Save(rec);
            session.Share("canary.json");
            session.AddEvent(Events.Create(clock.GetUtcNow(), ("kind", "canary"), ("detail", err is null ? "pass" : $"failed: {err}")));
        }
        // Pass or fail, j000 comes down, and nothing waits for it: a destroy takes as long as the deploy.
        launcher.StartDetached(["canary-destroy"]);
        return (err, rec);
    }

    public string Retry()
    {
        var path = Path.Combine(paths.Home, "canary.json");
        if (files.ReadText(path) is not { } text || System.Text.Json.Nodes.JsonNode.Parse(text) is not System.Text.Json.Nodes.JsonObject c
            || !PsJsonReader.Is(PsJsonReader.Str(c["status"]), "failed"))
            return "canary: nothing to retry";
        c["status"] = "retry";
        files.WriteAtomic(path, System.Text.Encoding.UTF8.GetBytes(c.ToJsonString()));
        return "canary: retry queued";
    }

    public JsonObject Due()
    {
        var rec = Read();
        var on = Deploys.On(dotEnv);
        var due = Core.Canary.Due(rec, canary.Inputs, on);
        var reasons = due ? Core.Canary.Reasons(rec, canary.Inputs()) : [];
        return new JsonObject
        {
            ["due"] = due, ["reasons"] = new JsonArray([.. reasons.Select(r => (JsonNode?)r)]), ["typicalMinutes"] = Core.Canary.TypicalMinutes(rec),
        };
    }

    private static JsonObject Inputs(IReadOnlyDictionary<string, string>? inputs) =>
        new([.. (inputs ?? new Dictionary<string, string>()).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))]);

    /// <summary>A pass goes first in <c>passes</c>, which keeps the last five (contract, "Why it is due").</summary>
    private static void AddPass(JsonObject rec)
    {
        var passes = rec["passes"] as JsonArray ?? [];
        var entry = new JsonObject
        {
            ["n"] = rec["n"]?.DeepClone(), ["version"] = rec["version"]?.DeepClone(), ["inputs"] = rec["inputs"]?.DeepClone(),
            ["startedAt"] = rec["startedAt"]?.DeepClone(), ["finishedAt"] = rec["finishedAt"]?.DeepClone(),
        };
        var kept = new JsonArray(entry);
        foreach (var p in passes.Take(4)) kept.Add(p?.DeepClone());
        rec["passes"] = kept;
    }

    public IReadOnlyList<string> Teardown(IBoardSession session)
    {
        var until = clock.GetUtcNow().AddSeconds(30);
        IDisposable? held;
        bool otherMachine;
        while ((held = canaryLock.TryTake(out otherMachine)) is null)
        {
            if (otherMachine) throw new FactoryException("canary-destroy refused: another canary is running on another machine (locks/canary)");
            if (clock.GetUtcNow() > until) throw new FactoryException("canary-destroy refused: another canary is running (canary.lock)");
            pause.Sleep(TimeSpan.FromSeconds(1));
        }
        using (held)
        {
            var rec = Read();
            if (rec is null) return [];
            if (rec["teardown"] is not JsonObject t)
                rec["teardown"] = t = new JsonObject { ["status"] = "destroying", ["error"] = null, ["startedAt"] = null, ["failures"] = 0 };
            t["status"] = "destroying";
            t["startedAt"] = Now;
            Save(rec);

            var repo = PsJsonReader.Text(rec["repo"]);
            var sha = PsJsonReader.Str(rec["sha"]);
            string? down = null;
            session.Unlocked(() =>
            {
                try
                {
                    down = deploy.RemovePreview(repo, "j000", sha) is { Length: > 0 } failed ? failed
                        : state.Outputs(repo, "j000", []) is not null ? "j000's Terraform state is still there" : null;
                }
                catch (Exception e) when (Failures.Expected(e)) { down = e.Message; }
            });

            rec = Read() ?? rec;
            t = rec["teardown"] as JsonObject ?? new JsonObject();
            t["status"] = down is null ? "down" : "failed";
            t["error"] = down;
            t["failures"] = down is null ? 0 : PsJsonReader.Int(t["failures"]) + 1;
            Save(rec);
            if (PsJsonReader.Str(rec["log"]) is { Length: > 0 } logName)
                files.AppendText(Path.Combine(paths.Home, logName),
                    $"\n\n## Destroy\n{(down is null ? "j000 destroyed" : $"Error: {down}")}{Nl}");
            session.AddEvent(Events.Create(clock.GetUtcNow(), ("job", "canary"), ("kind", "destroy"), ("detail", down is null ? "down" : $"failed: {down}")));
            return [PsJsonReader.Text(t["status"])];
        }
    }

    /// <summary>Holds a new canary until the last one's teardown lets go of j000; one that started over 90 minutes ago has died.</summary>
    private void WaitTeardown(IBoardSession session)
    {
        while (true)
        {
            var t = Read()?["teardown"] as JsonObject;
            if (t is null || !PsJsonReader.Is(PsJsonReader.Str(t["status"]), "destroying")
                || !Sweep.DestroyRunning(PsJsonReader.Str(t["startedAt"]), clock.GetUtcNow(), O.DestroyStale)) return;
            // The teardown needs the board to record its result, so it is given up while waiting.
            session.Unlocked(() => pause.Sleep(TimeSpan.FromSeconds(Math.Max(1, O.Poll))));
        }
    }

    private IDisposable Take(string command) =>
        canaryLock.TryTake(out var otherMachine) ?? throw new FactoryException(otherMachine
            ? $"{command} refused: another canary is running on another machine (locks/canary)"
            : $"{command} refused: another canary is running (canary.lock)");

    /// <summary>The wake phase, lock released: null once the platform is awake and the scaffold phase begun, or the error.</summary>
    private string? Wake(string? statusErr, List<string> log, Action<string?> phase)
    {
        try
        {
            if (statusErr is not null) throw new FactoryException(statusErr);
            platform.Start();
            phase("scaffold");
            return null;
        }
        catch (FactoryException e)
        {
            log.Add($"## Platform\n{e.Message}");
            return e.Message;
        }
    }

    /// <summary>The run, lock released: scaffold, deploy j000 from main, smoke. Null, or the first error; <paramref name="log"/> gets canary-&lt;n&gt;.log's sections.</summary>
    private string? RunCanary(string repo, JsonObject sc, JsonObject rec, List<string> log, bool full, Action<string?> phase, Action<JsonObject> progress)
    {
        var dir = Path.Combine(paths.WorkRoot, "canary");
        try
        {
            if (Publish(repo, sc, dir, rec, log, full) is { } failed) return failed;
            phase("deploy");
            try
            {
                deploy.PrepareGitHub(repo);
                var run = deploy.DeployRun(repo, "j000", "main", progress: progress);
                if (!PsJsonReader.Is(PsJsonReader.Str(run["conclusion"]), "success"))
                {
                    log.Add($"## GitHub\n{deploy.RunLog(repo, run)}");
                    return FirstError.Of(string.Join("\n", log));
                }
                var outs = state.Outputs(repo, "j000", ["qa_password"]) ?? throw new FactoryException("deploy.yml passed, but j000 has no Terraform state");
                var urls = Preview.Urls(outs);
                rec["urls"] = urls;
                phase("smoke");
                var smoke = new List<string>();
                var err = deploy.Smoke(urls, smoke);
                log.Add($"## Smoke\n{string.Join("\n", smoke)}");
                if (err is not null) return err;
                // Step 7a, when the canary scaffold has sign-in (a QA user on j000).
                if (sc["entra"] is JsonObject) phase("signin");
                var signin = new List<string>();
                err = deploy.SigninSmoke(outs, urls, Path.Combine(paths.Home, "canary-signin"), signin);
                if (signin.Count > 0) log.Add($"## Sign-in smoke\n{(err is null ? "" : $"Error: {err}\n")}{string.Join("\n", signin)}");
                if (err is not null) return err;
                // Step 7b (spec 26). The templates always output what it needs, so for the canary a skip is a failure too.
                phase("telemetry");
                var proof = new List<string>();
                var outcome = telemetry.Prove(outs, urls, Path.Combine(paths.Home, "canary-telemetry"), proof);
                err = outcome == TelemetryOutcome.Pass ? null : $"telemetry: {(outcome.Status == "skipped" ? $"skipped: {outcome.Reason}" : outcome.Reason)}";
                log.Add($"## Telemetry\n{(err is null ? "" : $"Error: {err}\n")}{string.Join("\n", proof)}");
                return err;
            }
            catch (Exception e) when (Failures.Expected(e))
            {
                log.Add($"## Factory\nError: {e.Message}");
                return FirstError.Of(string.Join("\n", log));
            }
        }
        finally { Remove(dir); }
    }

    /// <summary>Scaffolds into <paramref name="dir"/> and force-pushes it to the canary repo's main. Null, or why not.</summary>
    private string? Publish(string repo, JsonObject sc, string dir, JsonObject rec, List<string> log, bool full)
    {
        Remove(dir);
        files.EnsureDirectory(dir);
        var commands = Scaffold.Commands(sc);
        if (!string.IsNullOrEmpty(O.CanaryScaffoldCmd))
        {
            // The stub (tests) is handed the commands it stands in for, as arguments after its own.
            var stub = CommandOverride.Parse("FACTORY_CANARY_SCAFFOLD_CMD", O.CanaryScaffoldCmd);
            var r = tools.Run(dir, stub[0], [.. stub.Skip(1), .. commands]);
            if (r.Code != 0) { log.Add($"## Scaffold\n{string.Join(' ', commands)}\n{r.Out}"); return $"scaffold: {commands[^1]} exited {r.Code}"; }
        }
        else
        {
            // Each is a program and its arguments, with no shell between: the options are validated, so none has a space.
            foreach (var c in commands)
            {
                // The factory's own commands run in process: a canary needs no `factory` on PATH.
                if (c == Scaffold.EventsCommand)
                {
                    if (ScaffoldEventsCommand.Apply(files, dir).Count == 0) return $"scaffold: {c}: {ScaffoldHostingCommand.NoTfvars}";
                    continue;
                }
                if (c == Scaffold.HostingCommand)
                {
                    if (ScaffoldHostingCommand.Apply(files, dir).Count == 0) return $"scaffold: {c}: {ScaffoldHostingCommand.NoTfvars}";
                    continue;
                }
                // The canary writes the same ids from the same .env itself, below.
                if (c == Scaffold.EntraCommand) continue;
                var words = c.Split(' ');
                var r = tools.Run(dir, words[0], words[1..]);
                if (r.Code != 0) { log.Add($"## Scaffold\n{c}\n{r.Out}"); return $"scaffold: {c} exited {r.Code}"; }
            }
        }
        var tfvars = Path.Combine(dir, "IaC", "envs", "ephemeral.tfvars");
        // Sign-in needs the External ID ids in the scaffold's tfvars (a target commits them; canary 15).
        if (sc["entra"] is JsonObject entra)
        {
            if (files.ReadText(tfvars) is not { } text) return "scaffold: no IaC/envs/ephemeral.tfvars to put the Entra ids in";
            var w = entra.Select(kv => kv.Key.Length).DefaultIfEmpty(0).Max();
            var lines = PsText.Lines(text).Where(l => !EntraLine().IsMatch(l))
                .Concat(entra.Select(kv => $"{kv.Key.PadRight(w)} = \"{PsJsonReader.Text(kv.Value)}\""));
            files.WriteAtomic(tfvars, new UTF8Encoding(false).GetBytes(PsText.Content(lines, Nl)));
        }
        // The whole stack, off the shared platform: the only thing that proves a from-scratch create.
        if (full)
        {
            if (files.Stat(tfvars) is null) return "scaffold: no IaC/envs/ephemeral.tfvars to set use_platform in";
            files.AppendText(tfvars, "use_platform = false" + Nl);
        }
        git.Run(dir, "init", "-q", "-b", "main");
        git.Run(dir, "add", "-A");
        var commit = git.Run(dir, "-c", "user.name=factory", "-c", "user.email=factory@localhost", "commit", "-q", "-m", "canary scaffold");
        if (commit.Code != 0) return $"scaffold: commit failed: {commit.Out}";
        rec["sha"] = git.Run(dir, "rev-parse", "HEAD").Out;

        RepoState state;
        try { state = github.Lookup(repo); }
        catch (FactoryException e) { return $"github: {e.Message}"; }
        if (state == RepoState.Missing && github.CreateRepo(repo) is { Length: > 0 } made) return $"github: {made}";
        var push = git.Run(dir, [.. github.GitAuth(), "push", "-q", "-f", github.CloneUrl(repo), "HEAD:main"]);
        return push.Code == 0 ? null : $"github: push failed: {push.Out}";
    }

    private void Remove(string dir)
    {
        try { files.DeleteDirectory(dir); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private JsonObject? Read() => files.ReadText(CanaryPath) is { } text ? JsonNode.Parse(text) as JsonObject : null;

    private void Save(JsonObject rec) => files.WriteAtomic(CanaryPath, Encoding.UTF8.GetBytes(PsJson.Write(rec, Nl)));

    [GeneratedRegex(@"^\s*entra_external_(tenant_id|subdomain|user_flow_id)\s*=", RegexOptions.IgnoreCase)] private static partial Regex EntraLine();
}
