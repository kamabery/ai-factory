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
/// deploy.ps1 (contract, "Deploy"). GitHub is prepared first, so a missing GitHub App permission fails before anything
/// is dispatched. Every wait is bounded (FACTORY_DEPLOY_TIMEOUT_MINUTES), and the board lock is released for all of it.
/// The live lessons kept here: a deploy whose caller's shell was cut off (600 s against a 25-minute apply) is resumed on
/// its run, not dispatched again (J-019, J-023); the sign-in smoke rides out Entra's replication of a new app (J-025);
/// a preview with no state file has nothing to destroy (J-018).
/// </summary>
public sealed partial class DeployService(
    IGitHub github, IPreviewState state, IToolRunner tools, IHttpProbe probe, IGitClient git, IFileStore files,
    IFactoryPaths paths, IDotEnv dotEnv, IPause pause, IPlatform platform, ITelemetryProof telemetry, IFlagRegister flags, TimeProvider clock, IOptions<DeployOptions> options, IOptions<FactoryOptions> factory)
    : IDeployService
{
    private DeployOptions O => options.Value;
    private static string Nl => Environment.NewLine;

    public DeployAttempt Attempt(IBoardSession session, Job job, bool resume, string? since)
    {
        var d = job.Node["deploy"]!.AsObject();
        var attempt = PsJsonReader.Int(d["attempts"]);
        var target = job.Target ?? "";
        var wt = paths.WorkDir(job.Id);
        var branch = $"factory/{job.Id}";
        var push = git.Run(wt, [.. github.GitAuth(), "push", "-q", "-f", "origin", $"{branch}:{branch}"]);
        if (push.Code != 0) return new DeployAttempt(false, null, null, null, null, $"## Push\nError: push failed: {push.Out}");
        var sha = git.Run(wt, "rev-parse", "HEAD").Out;

        DeployAttempt result = new(false, sha, null, null, null, "");
        session.Unlocked(() =>
        {
            try
            {
                // GitHub first: a missing App permission fails here, before anything is dispatched.
                PrepareGitHub(target);
                var env = PsJsonReader.Text(d["env"]);
                result = result with { DestroyAt = clock.GetUtcNow().UtcDateTime.AddHours(24).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) };
                // since: the head the live preview was applied at, so a front-end-only change can skip Terraform. Only
                // when the branch's workflow declares it; GitHub refuses an input it does not.
                var declared = !string.IsNullOrEmpty(since) && Preview.DeclaresSince(files.ReadText(Path.Combine(wt, ".github", "workflows", "deploy.yml")));
                var run = DeployRun(target, env, branch, sha, resume, declared ? since : null);
                result = result with { Run = PsJsonReader.Str(run["html_url"]) };
                if (!PsJsonReader.Is(PsJsonReader.Str(run["conclusion"]), "success"))
                {
                    result = result with { Log = $"## GitHub\n{RunLog(target, run)}" };
                    return;
                }
                var outs = state.Outputs(target, env, ["qa_password"]) ?? throw new FactoryException($"deploy.yml passed, but {env} has no Terraform state");
                var urls = Preview.Urls(outs);
                result = result with { Urls = urls };
                var jobDir = paths.JobDir(job.Id);
                // Step 6a (spec 28): the flags' rows, written by the factory, so the preview reads its new flag ON.
                var flagLines = new List<string>();
                var flagged = flags.Register(wt, flagLines);
                if (flagged.Status == "failed")
                {
                    result = result with { Log = $"## Flags\nError: flags: {flagged.Reason}\n{string.Join("\n", flagLines)}" };
                    return;
                }
                Write(Path.Combine(jobDir, $"flags-{attempt}.log"), flagLines);
                result = result with { Note = flagged.Note };
                // Step 7. J-026's /api/health was never probed: job deploys ran only the sign-in.
                var smoke = new List<string>();
                if (Smoke(urls, smoke) is { } err)
                {
                    result = result with { Log = $"## Smoke\nError: {err}\n{string.Join("\n", smoke)}" };
                    return;
                }
                Write(Path.Combine(jobDir, $"smoke-{attempt}.log"), smoke);
                var signin = new List<string>();
                var shots = Path.Combine(jobDir, "signin");
                err = SigninSmoke(outs, urls, shots, signin);
                // A pass leaves evidence too (J-024's first live smoke left none).
                if (signin.Count > 0) Write(Path.Combine(shots, $"smoke-{attempt}.log"), signin);
                if (err is not null)
                {
                    result = result with { Log = $"## Sign-in smoke\nError: {err}\n{string.Join("\n", signin)}" };
                    return;
                }
                // Step 7b (spec 26): a request from the read step reaches the preview's Application Insights.
                var proof = new List<string>();
                var telemetryOutcome = telemetry.Prove(outs, urls, Path.Combine(jobDir, "telemetry"), proof);
                if (telemetryOutcome.Status == "miss")
                {
                    result = result with { Log = $"## Telemetry\nError: telemetry: {telemetryOutcome.Reason}\n{string.Join("\n", proof)}" };
                    return;
                }
                Write(Path.Combine(jobDir, $"telemetry-{attempt}.log"), proof);
                result = result with { Ok = true, Telemetry = telemetryOutcome };
            }
            catch (Exception e) when (Failures.Expected(e))
            {
                result = result with { Log = $"## Factory\nError: {e.Message}" };
            }
        });
        return result;
    }

    public string? NotMigrated(string target, string workDir)
    {
        var yml = files.ReadText(Path.Combine(workDir, ".github", "workflows", "deploy.yml"));
        // GitHub dispatches only what is on the default branch, which is where the target's destroy.yml must be.
        var migrated = yml?.Contains("preview-terraform.yml@", StringComparison.Ordinal) == true
            && github.Send(HttpMethod.Get, $"/repos/{target}/actions/workflows/destroy.yml").Status != 404;
        return migrated ? null
            : $"{target} still deploys through HCP Terraform: run aspire-addon infra adopt in it and merge that to main (docs/DEPLOY.md, \"Moving a target off HCP Terraform\")";
    }

    public string? Destroy(IBoardSession session, Job job)
    {
        var d = job.Node["deploy"]!.AsObject();
        var env = Preview.Env(job.Id);
        string? err = null;
        session.Unlocked(() =>
        {
            try { err = RemovePreview(job.Target ?? "", env, PsJsonReader.Str(d["sha"])); }
            catch (Exception e) when (Failures.Expected(e)) { err = e.Message; }
        });
        return err;
    }

    public string? RemovePreview(string target, string environment, string? commit)
    {
        // No apply ever reached it (J-018), or a destroy already has.
        if (state.Outputs(target, environment, []) is null) return null;
        if (string.IsNullOrEmpty(commit)) return $"no commit is recorded for {environment}, so there is nothing to destroy it with";
        // Spec 24: the destroy drops the preview's database and role, so a sleeping platform server is woken first.
        try { if (platform.Configured && platform.Status() != "awake") platform.Start(); }
        catch (FactoryException e) { return e.Message; }
        var run = DestroyRun(target, environment, commit);
        if (PsJsonReader.Is(PsJsonReader.Str(run["conclusion"]), "success")) return null;
        var why = FirstError.Of(RunLog(target, run));
        return $"destroy.yml ended {PsJsonReader.Text(run["conclusion"])}{(why.Length > 0 ? $": {why}" : "")}";
    }

    public void PrepareGitHub(string target)
    {
        var clientId = Setting("AZURE_GH_CLIENT_ID");
        var r = github.Send(HttpMethod.Put, $"/repos/{target}/environments/preview", new JsonObject());
        if (r.Status != 200) throw new FactoryException($"cannot create the preview environment: {GitHubErrors.Text(r)}");
        // The build's sign-in, then what the locked workflow reads. Those are the repo's: a job that calls a reusable
        // workflow cannot name an environment.
        SetVariable($"/repos/{target}/environments/preview", "AZURE_CLIENT_ID", clientId);
        SetVariable($"/repos/{target}/environments/preview", "AZURE_TENANT_ID", Setting("AZURE_TENANT_ID"));
        SetVariable($"/repos/{target}/environments/preview", "AZURE_SUBSCRIPTION_ID", Setting("AZURE_SUBSCRIPTION_ID"));
        foreach (var setting in new[] { "TF_STATE_ACCOUNT", "AZURE_APPLY_CLIENT_ID", "AZURE_TENANT_ID", "AZURE_SUBSCRIPTION_ID", "TF_PLATFORM", "TF_DEPLOYER_OBJECT_ID" })
            SetVariable($"/repos/{target}/actions", setting, Setting(setting));
        if (dotEnv.Get("ENTRA_APPLY_CLIENT_ID") is { } external) SetVariable($"/repos/{target}/actions", "ENTRA_APPLY_CLIENT_ID", external);

        // Repos on GitHub's immutable subject (the default for new ones) present repo:<owner>@<id>/<name>@<id>.
        var oidc = github.Send(HttpMethod.Get, $"/repos/{target}/actions/oidc/customization/sub");
        if (oidc.Status != 200) throw new FactoryException($"cannot read the OIDC subject format: {GitHubErrors.Text(oidc)}");
        var subject = Preview.OidcSubject(target, oidc.Body);
        // The app registration is in the home tenant, which is the tenant az is signed in to; nothing here reaches the
        // External tenant, whose Graph calls az rest would send to the home tenant instead.
        var list = tools.Az(["ad", "app", "federated-credential", "list", "--id", clientId, "--output", "json"]);
        if (list.Code != 0) throw new FactoryException($"az federated-credential list failed: {list.Out}");
        var existing = (JsonNode.Parse(list.Out) as JsonArray ?? []).OfType<JsonObject>().ToList();
        if (existing.Any(c => PsJsonReader.Is(PsJsonReader.Str(c["subject"]), subject))) return;

        // Through a file (@path): az on Windows is a .cmd, and cmd strips the quotes of inline JSON.
        var name = Preview.CredentialName(target);
        var file = Path.Combine(factory.Value.TempPath, $"tmp{Guid.NewGuid():N}.tmp");
        files.WriteAtomic(file, Encoding.UTF8.GetBytes(new JsonObject
        {
            ["name"] = name, ["issuer"] = "https://token.actions.githubusercontent.com", ["subject"] = subject,
            ["audiences"] = new JsonArray("api://AzureADTokenExchange"),
        }.ToJsonString() + Nl));
        // A credential of this name with another subject (the repo's subject format changed) is updated in place.
        var verb = existing.Any(c => PsJsonReader.Is(PsJsonReader.Str(c["name"]), name)) ? "update" : "create";
        List<string> args = ["ad", "app", "federated-credential", verb, "--id", clientId];
        if (verb == "update") args.AddRange(["--federated-credential-id", name]);
        args.AddRange(["--parameters", $"@{file}"]);
        ToolResult made;
        try { made = tools.Az(args); }
        finally { files.DeleteFile(file); }
        if (made.Code != 0) throw new FactoryException($"az federated-credential {verb} failed: {made.Out}");
    }

    public JsonObject DeployRun(string target, string environment, string branch, string? sha = null, bool resume = false, string? since = null,
        Action<JsonObject>? progress = null)
    {
        var inputs = new JsonObject { ["environment"] = environment };
        if (!string.IsNullOrEmpty(since)) inputs["since"] = since;
        // A run of this head that is still going (its deploy's process died, J-019) is waited on instead of dispatching
        // another; resumed, the newest one counts even if it has finished, after the process waiting on it died (J-023).
        return WorkflowRun(target, "deploy.yml", branch, inputs, $"/repos/{target}/actions/runs?branch={Uri.EscapeDataString(branch)}&event=workflow_dispatch",
            mine: _ => true,
            resumable: x => !string.IsNullOrEmpty(sha) && (resume || !Completed(x)) && PsJsonReader.Is(PsJsonReader.Str(x["head_sha"]), sha),
            progress);
    }

    /// <summary>Dispatches the target's destroy.yml for one preview, or waits on the one still going, and returns the run, completed.</summary>
    private JsonObject DestroyRun(string target, string environment, string commit)
    {
        // Every preview's destroy runs on main, so a run is told from another's by the name the workflow gives it.
        bool Mine(JsonObject x) => PsJsonReader.Is(PsJsonReader.Str(x["display_title"]), $"destroy {environment}");
        return WorkflowRun(target, "destroy.yml", "main", new JsonObject { ["environment"] = environment, ["commit"] = commit },
            $"/repos/{target}/actions/workflows/destroy.yml/runs?branch=main&event=workflow_dispatch", Mine, x => Mine(x) && !Completed(x), null);
    }

    /// <summary>
    /// Waits for a workflow's run to complete: the newest listed one that is <paramref name="resumable"/>, else the first
    /// of <paramref name="mine"/> after the dispatch made here.
    /// </summary>
    private JsonObject WorkflowRun(string target, string workflow, string branch, JsonObject inputs, string runsPath,
        Func<JsonObject, bool> mine, Func<JsonObject, bool> resumable, Action<JsonObject>? progress)
    {
        // Not Runs: read as none, a failed list made an old finished run the one dispatched next (canary 45).
        var listed = github.Send(HttpMethod.Get, runsPath);
        if (listed.Status != 200) throw new FactoryException($"cannot list {workflow} runs: {GitHubErrors.Text(listed)}");
        var runs = (listed.Body?["workflow_runs"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var run = runs.Where(resumable).OrderByDescending(Id).FirstOrDefault();
        long last = 0;
        if (run is null)
        {
            last = runs.Count == 0 ? 0 : runs.Max(Id);
            var r = github.Send(HttpMethod.Post, $"/repos/{target}/actions/workflows/{workflow}/dispatches", new JsonObject { ["ref"] = branch, ["inputs"] = inputs });
            if (r.Status != 204) throw new FactoryException($"cannot dispatch {workflow}: {GitHubErrors.Text(r)}");
        }
        var deadline = clock.GetUtcNow().AddMinutes(O.Timeout);
        while (true)
        {
            run = run is null
                ? Runs(runsPath).Where(x => Id(x) > last && mine(x)).OrderBy(Id).FirstOrDefault()
                : github.Send(HttpMethod.Get, $"/repos/{target}/actions/runs/{PsJsonReader.Text(run["id"])}").Body as JsonObject;
            if (run is not null) progress?.Invoke(run);
            if (run is not null && Completed(run)) return run;
            if (clock.GetUtcNow() > deadline)
                throw new FactoryException($"{workflow} did not finish in time{(run is null ? "" : $": {PsJsonReader.Text(run["html_url"])}")}");
            pause.Sleep(TimeSpan.FromSeconds(O.Poll));
        }
    }

    private static bool Completed(JsonObject run) => PsJsonReader.Is(PsJsonReader.Str(run["status"]), "completed");

    public string RunLog(string target, JsonObject run)
    {
        var jobs = github.Send(HttpMethod.Get, $"/repos/{target}/actions/runs/{PsJsonReader.Text(run["id"])}/jobs").Body?["jobs"] as JsonArray ?? [];
        var text = new List<string> { $"run {PsJsonReader.Text(run["html_url"])}: {PsJsonReader.Text(run["conclusion"])}" };
        foreach (var j in jobs.OfType<JsonObject>().Where(j => !PsJsonReader.Is(PsJsonReader.Str(j["conclusion"]), "success")))
        {
            var log = github.Send(HttpMethod.Get, $"/repos/{target}/actions/jobs/{PsJsonReader.Text(j["id"])}/logs");
            text.Add($"--- job {PsJsonReader.Text(j["name"])}");
            text.Add(log.Body is JsonValue v && v.TryGetValue<string>(out var s) ? s : log.Body?.ToJsonString() ?? "");
        }
        return string.Join("\n", text);
    }

    public string? Smoke(JsonObject? urls, List<string> lines)
    {
        var health = PsJsonReader.Str(urls?["health"]);
        if (string.IsNullOrEmpty(health)) { lines.Add("no api_url output"); return "smoke: the preview has no api_url output"; }
        var deadline = clock.GetUtcNow().AddSeconds(O.Smoke);
        string? first = null;
        // The front end as a browser navigates to it: under appservice-free the API serves / as the UI only to text/html.
        List<(string Url, string? Accept)> targets = [(health, null)];
        if (PsJsonReader.Str(urls?["frontend"]) is { Length: > 0 } frontend) targets.Add((frontend, "text/html"));
        foreach (var (u, accept) in targets)
        {
            ProbeResult r;
            long started;
            while (true)
            {
                started = clock.GetTimestamp();
                // An App Service F1 app's first request after a start takes 35-45 s (template B's spike).
                r = probe.Get(u, TimeSpan.FromSeconds(90), accept);
                if (r.Status == 200 || clock.GetUtcNow() >= deadline) break;
                pause.Sleep(TimeSpan.FromSeconds(10));
            }
            var took = (int)Math.Round(clock.GetElapsedTime(started).TotalSeconds, MidpointRounding.ToEven);
            lines.Add($"{u} answered {r.Status} in {took}s, server: {r.Server} {r.Body[..Math.Min(200, r.Body.Length)]}");
            if (r.Status != 200 && first is null) first = $"smoke: {u} answered {r.Status}";
        }
        return first;
    }

    public string? SigninSmoke(IReadOnlyDictionary<string, string?> outputs, JsonObject? urls, string shots, List<string> lines)
    {
        var user = outputs.GetValueOrDefault("qa_user");
        var pw = outputs.GetValueOrDefault("qa_password");
        var frontend = PsJsonReader.Str(urls?["frontend"]);
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pw) || string.IsNullOrEmpty(frontend)) return null;
        files.EnsureDirectory(shots);
        string[] a = ["--url", frontend, "--user", user, "--shots", shots, "--seconds", O.Signin.ToString(CultureInfo.InvariantCulture)];
        for (var attempt = 1; ; attempt++)
        {
            var r = tools.Signin(a, pw);
            lines.AddRange(r.Lines.Select(l => l.Replace(pw, "***", StringComparison.Ordinal)));
            if (r.Code == 0) return null;
            var why = lines.LastOrDefault(l => SigninError().IsMatch(l));
            // Entra still replicating a new app's SPA client type (J-025: about 90 s).
            if (why is null || !Replicating().IsMatch(why) || attempt >= 5)
                return $"sign-in smoke: {(why is null ? $"exited {r.Code}" : SigninError().Replace(why, "", 1))}";
            lines.Add($"step: try {attempt} hit Entra replication; retrying in {O.SigninRetry} s");
            pause.Sleep(TimeSpan.FromSeconds(O.SigninRetry));
        }
    }

    private string Setting(string name) => dotEnv.Get(name) ?? throw new FactoryException($"{name} is not set in .env; run factory previews-env");

    private void SetVariable(string scope, string name, string value)
    {
        var body = new JsonObject { ["name"] = name, ["value"] = value };
        var r = github.Send(HttpMethod.Post, $"{scope}/variables", body);
        if (r.Status == 409) r = github.Send(HttpMethod.Patch, $"{scope}/variables/{name}", body.DeepClone());
        if (r.Status is not (201 or 204)) throw new FactoryException($"cannot set {name}: {GitHubErrors.Text(r)}");
    }

    private List<JsonObject> Runs(string path) =>
        (github.Send(HttpMethod.Get, path).Body?["workflow_runs"] as JsonArray ?? []).OfType<JsonObject>().ToList();

    private static long Id(JsonObject run) => long.TryParse(PsJsonReader.Text(run["id"]), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private void Write(string path, IEnumerable<string> lines)
    {
        files.EnsureDirectory(Path.GetDirectoryName(path)!);
        files.WriteAtomic(path, new UTF8Encoding(false).GetBytes(PsText.Content(lines, Nl)));
    }

    [GeneratedRegex("^error: ", RegexOptions.IgnoreCase)] private static partial Regex SigninError();
    [GeneratedRegex("AADSTS9002326", RegexOptions.IgnoreCase)] private static partial Regex Replicating();
}
