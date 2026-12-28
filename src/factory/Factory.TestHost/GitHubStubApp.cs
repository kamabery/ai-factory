using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Factory.TestHost;

/// <summary>
/// A stand-in for the slice of the GitHub REST API the factory uses, so targets and
/// deploys can be tested without a GitHub credential or a network (it was factory/tests/fixtures/github-stub.ps1).
/// <para>
/// Repos are bare git repos at &lt;GitBase&gt;/&lt;owner&gt;/&lt;name&gt;.git, which is also what the factory clones
/// (FACTORY_GIT_BASE). Pull requests live in &lt;owner&gt;/&lt;name&gt;.prs.json beside them. Every request is appended to
/// &lt;GitBase&gt;/requests.jsonl as { method, path, auth, body }. The token's user is the login. Served:
/// GET /user · GET /user/repos · GET /repos/o/n · GET /repos/o/n/branches/&lt;b&gt; · POST /user/repos · POST /orgs/o/repos ·
/// GET|POST /repos/o/n/pulls · GET|PATCH /repos/o/n/pulls/N · PUT /repos/o/n/pulls/N/merge · DELETE /repos/o/n/git/refs/heads/&lt;b&gt;.
/// A merge is a real <c>git merge --no-ff</c> pushed to the PR's base: 405 on a conflict, 409 when <c>sha</c> is not the head.
/// GET / answers 200 (a liveness probe).
/// </para>
/// <para>
/// Deploys: POST /repos/o/n/actions/workflows/(deploy|destroy).yml/dispatches · GET /repos/o/n/actions/workflows/destroy.yml
/// (404 while &lt;owner&gt;/&lt;name&gt;.unmigrated exists) and its /runs · GET /repos/o/n/actions/runs[/&lt;id&gt;[/jobs]] ·
/// GET /repos/o/n/actions/jobs/&lt;id&gt;/logs · PUT /repos/o/n/environments/&lt;e&gt; · GET /repos/o/n/actions/oidc/customization/sub
/// (&lt;owner&gt;/&lt;name&gt;.oidc.json, else {use_default:true}) · POST|PATCH /repos/o/n/environments/&lt;e&gt;/variables[/&lt;name&gt;] ·
/// POST|PATCH /repos/o/n/actions/variables[/&lt;name&gt;]. A write under /actions or /environments answers 403 with
/// X-Accepted-GitHub-Permissions when &lt;owner&gt;/&lt;name&gt;.deny lists the permission it needs. A dispatched run completes at
/// once: <c>failure</c> when the branch head has deploy-fail.txt (its text is the error) or &lt;owner&gt;/&lt;name&gt;.orphan exists (its text is
/// the id of a resource that Azure has and the state does not; a destroy run deletes it), else <c>success</c>, which writes
/// the preview's Terraform state (&lt;GitBase&gt;/tfstate/&lt;name&gt;/&lt;env&gt;.tfstate, which <see cref="ToolFake"/>'s az reads);
/// a destroy run deletes it (&lt;owner&gt;/&lt;name&gt;.slow keeps a run in_progress until the file goes). A preview's urls are under /preview/&lt;o&gt;/&lt;n&gt;/&lt;env&gt;/: web/api/health
/// answers 200 Healthy, or 503 while &lt;owner&gt;/&lt;name&gt;.unhealthy exists; api/health answers 401 and web 200. &lt;owner&gt;/&lt;name&gt;.telemetry adds
/// the telemetry proof's outputs, application_insights_app_id (<c>app-&lt;env&gt;</c>) and trace_page_path (<c>/items</c>).
/// </para>
/// </summary>
public sealed partial class GitHubStubApp(string gitBase, string login, int port)
{
    public string GitBase { get; } = gitBase;

    public async Task<StubReply> Handle(HttpContext ctx)
    {
        Directory.CreateDirectory(GitBase);   // the simulator's -Reset may have deleted it
        var method = ctx.Request.Method;
        var path = ctx.Request.Path.Value ?? "/";
        var raw = await StubHost.BodyText(ctx);
        // GitHub's OAuth endpoint takes a form; everything else JSON.
        var body = raw.Length == 0 ? [] : ctx.Request.HasFormContentType ? Form(raw) : JsonNode.Parse(raw) as JsonObject ?? [];
        var log = new JsonObject { ["method"] = method, ["path"] = path, ["auth"] = ctx.Request.Headers.Authorization.ToString(), ["body"] = body.DeepClone() };
        File.AppendAllText(Path.Combine(GitBase, "requests.jsonl"), log.ToJsonString() + "\n");
        return Route(method, path, body, ctx.Request.Query, ctx.Request.Headers.Authorization.ToString());
    }

    private StubReply Route(string method, string path, JsonObject body, IQueryCollection q, string auth)
    {
        if (method == "GET" && path == "/") return new(200);
        if (method == "GET" && Preview().Match(path) is { Success: true } pv)
        {
            if (pv.Groups[3].Value == "web") return new(200, Text: "<!doctype html>");
            if (pv.Groups[3].Value == "api/health") return new(401);
            if (File.Exists(Path.Combine(GitBase, pv.Groups[1].Value, pv.Groups[2].Value + ".unhealthy"))) return new(503, Text: "Unhealthy");
            return new(200, Text: "Healthy");
        }
        if (App(method, path, body, auth, q) is { } app) return app;
        if (method == "GET" && path == "/user") return StubReply.Json(200, new JsonObject { ["login"] = login });
        if (method == "GET" && path == "/user/repos")
        {
            var dir = new DirectoryInfo(Path.Combine(GitBase, login));
            var repos = dir.Exists ? dir.GetDirectories("*.git").OrderByDescending(d => d.LastWriteTimeUtc).ToList() : [];
            return StubReply.Json(200, new JsonArray([.. repos.Select(d => (JsonNode)new JsonObject { ["full_name"] = $"{login}/{d.Name[..^4]}" })]));
        }
        if (method == "POST" && path == "/user/repos") return NewRepo(login, Str(body["name"]) ?? "", body);
        if (method == "POST" && OrgRepos().Match(path) is { Success: true } org) return NewRepo(org.Groups[1].Value, Str(body["name"]) ?? "", body);
        if (Repo().Match(path) is not { Success: true } m) return StubReply.Message(404, "Not Found");
        var (o, n, rest) = (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
        var bare = Bare(o, n);
        if (!Directory.Exists(bare)) return StubReply.Message(404, "Not Found");
        if (method == "GET" && rest == "")
        {
            var meta = File.Exists(Path.Combine(GitBase, o, n + ".repo.json")) ? JsonNode.Parse(File.ReadAllText(Path.Combine(GitBase, o, n + ".repo.json"))) : null;
            return StubReply.Json(200, new JsonObject { ["full_name"] = $"{o}/{n}", ["private"] = meta?["private"]?.GetValue<bool>() == true, ["default_branch"] = "main" });
        }
        if (method == "GET" && rest.StartsWith("/branches/", StringComparison.Ordinal))
        {
            var b = rest["/branches/".Length..];
            var sha = Head(bare, b);
            if (sha.Length == 0) return StubReply.Message(404, "Branch not found");
            return StubReply.Json(200, new JsonObject { ["name"] = b, ["commit"] = new JsonObject { ["sha"] = sha } });
        }
        // A file as GitHub's contents API answers it (base64, wrapped), from the branch q["ref"] (default main).
        if (method == "GET" && rest.StartsWith("/contents/", StringComparison.Ordinal))
        {
            var at = q["ref"].ToString() is { Length: > 0 } rf ? rf : "main";
            var show = Git(bare, "show", $"refs/heads/{at}:{rest["/contents/".Length..]}");
            if (show.Code != 0) return StubReply.Message(404, "Not Found");
            var b64 = System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(show.Out + "\n"));
            return StubReply.Json(200, new JsonObject { ["encoding"] = "base64", ["content"] = string.Join('\n', b64.Chunk(60).Select(c => new string(c))) });
        }
        if (method == "GET" && rest == "/pulls")
        {
            var state = q["state"].ToString();
            var head = q["head"].ToString() is { Length: > 0 } h ? h.Split(':', 2)[^1] : "";
            var list = Prs(o, n).OfType<JsonObject>().Where(p => (state.Length == 0 || state == "all" || Str(p["state"]) == state) && (head.Length == 0 || Str(p["head"]) == head));
            return StubReply.Json(200, new JsonArray([.. list.Select(p => (JsonNode)new JsonObject
            {
                ["number"] = p["number"]?.DeepClone(), ["html_url"] = p["html_url"]?.DeepClone(), ["state"] = p["state"]?.DeepClone(),
                ["head"] = new JsonObject { ["ref"] = p["head"]?.DeepClone() }, ["base"] = new JsonObject { ["ref"] = p["base"]?.DeepClone() },
            })]));
        }
        if (method == "POST" && rest == "/pulls")
        {
            var head = Str(body["head"]) ?? "";
            if (Head(bare, head).Length == 0) return StubReply.Message(422, "Validation Failed: head");
            var prs = Prs(o, n);
            if (prs.OfType<JsonObject>().Any(p => Str(p["head"]) == head && Str(p["state"]) == "open")) return StubReply.Message(422, $"A pull request already exists for {o}:{head}.");
            var num = prs.Count + 1;
            var pr = new JsonObject
            {
                ["number"] = num, ["head"] = head, ["base"] = body["base"]?.DeepClone(), ["title"] = body["title"]?.DeepClone(), ["state"] = "open",
                ["merged"] = false, ["html_url"] = $"https://github.test/{o}/{n}/pull/{num}",
            };
            prs.Add(pr);
            SavePrs(o, n, prs);
            return StubReply.Json(201, new JsonObject { ["number"] = num, ["html_url"] = pr["html_url"]!.DeepClone(), ["state"] = "open" });
        }
        if (Pull().Match(rest) is { Success: true } pm)
        {
            var num = int.Parse(pm.Groups[1].Value);
            if (pm.Groups[2].Value == "/merge") return method == "PUT" ? Merge(o, n, num, body) : StubReply.Message(404, "Not Found");
            var prs = Prs(o, n);
            if (prs.OfType<JsonObject>().FirstOrDefault(p => p["number"]?.GetValue<int>() == num) is not { } pr) return StubReply.Message(404, "Not Found");
            if (method == "GET")
            {
                var head = pr["merged"]?.GetValue<bool>() == true ? Str(pr["head_sha"]) : Head(bare, Str(pr["head"]) ?? "");
                return StubReply.Json(200, new JsonObject
                {
                    ["number"] = num, ["html_url"] = pr["html_url"]?.DeepClone(), ["state"] = pr["state"]?.DeepClone(), ["merged"] = pr["merged"]?.GetValue<bool>() == true,
                    ["merge_commit_sha"] = pr["merge_commit_sha"]?.DeepClone(), ["head"] = new JsonObject { ["ref"] = pr["head"]?.DeepClone(), ["sha"] = head },
                    ["base"] = new JsonObject { ["ref"] = pr["base"]?.DeepClone() },
                });
            }
            if (method == "PATCH")
            {
                if (Str(body["state"]) is { Length: > 0 } st) pr["state"] = st;
                if (Str(body["base"]) is { Length: > 0 } nb)
                {
                    if (Head(bare, nb).Length == 0) return StubReply.Message(422, "Validation Failed: base");
                    pr["base"] = nb;
                }
                SavePrs(o, n, prs);
                return StubReply.Json(200, new JsonObject { ["number"] = num, ["state"] = pr["state"]?.DeepClone(), ["base"] = new JsonObject { ["ref"] = pr["base"]?.DeepClone() } });
            }
        }
        if (ActionsOrEnvironments().IsMatch(rest))
        {
            if (Denied(o, n, method, rest) is { } need)
                return new(403, new JsonObject { ["message"] = "Resource not accessible by personal access token" }, Headers: new Dictionary<string, string> { ["X-Accepted-GitHub-Permissions"] = need });
            return Actions(method, o, n, rest, body, q);
        }
        if (method == "DELETE" && rest.StartsWith("/git/refs/heads/", StringComparison.Ordinal))
        {
            var gone = rest["/git/refs/heads/".Length..];
            if (Git(bare, "branch", "--delete", "--force", gone).Code != 0) return StubReply.Message(422, "Reference does not exist");
            // As GitHub does: an open PR whose base branch is deleted is closed.
            var prs = Prs(o, n);
            var closed = prs.OfType<JsonObject>().Where(p => Str(p["state"]) == "open" && Str(p["base"]) == gone).ToList();
            foreach (var p in closed) p["state"] = "closed";
            if (closed.Count > 0) SavePrs(o, n, prs);
            return new(204);
        }
        return StubReply.Message(404, "Not Found");
    }

    // --- repos and pull requests --------------------------------------------------------------

    private string Bare(string o, string n) => Path.Combine(GitBase, o, n + ".git");

    private string Head(string bare, string branch) => Git(bare, "rev-parse", "--verify", "--quiet", $"refs/heads/{branch}") is { Code: 0 } r ? r.Out : "";

    private StubReply NewRepo(string o, string n, JsonObject body)
    {
        var bare = Bare(o, n);
        if (Directory.Exists(bare)) return StubReply.Message(422, "name already exists on this account");
        Directory.CreateDirectory(bare);
        Git(bare, "init", "-q", "--bare", "-b", "main");
        File.WriteAllText(Path.Combine(GitBase, o, n + ".repo.json"), body.ToJsonString());
        return StubReply.Json(201, new JsonObject { ["full_name"] = $"{o}/{n}", ["private"] = body["private"]?.GetValue<bool>() == true, ["default_branch"] = "main" });
    }

    private JsonArray Prs(string o, string n)
    {
        var f = Path.Combine(GitBase, o, n + ".prs.json");
        return File.Exists(f) ? JsonNode.Parse(File.ReadAllText(f)) switch { JsonArray a => a, JsonObject one => [one.DeepClone()], _ => [] } : [];
    }

    private void SavePrs(string o, string n, JsonArray prs) => File.WriteAllText(Path.Combine(GitBase, o, n + ".prs.json"), prs.ToJsonString());

    private StubReply Merge(string o, string n, int num, JsonObject body)
    {
        var prs = Prs(o, n);
        if (prs.OfType<JsonObject>().FirstOrDefault(p => p["number"]?.GetValue<int>() == num) is not { } pr || Str(pr["state"]) != "open")
            return StubReply.Message(404, "Not Found");
        var bare = Bare(o, n);
        var head = Head(bare, Str(pr["head"]) ?? "");
        if (Str(body["sha"]) is { Length: > 0 } want && want != head) return StubReply.Message(409, "Head branch was modified. Review and try the merge again.");
        var tmp = Path.Combine(Path.GetTempPath(), $"gh-stub-{Guid.NewGuid():N}");
        // Into the PR's base branch, as GitHub does: main, or the branch a stacked PR points at.
        var into = Str(pr["base"]) is { Length: > 0 } b ? b : "main";
        string sha;
        try
        {
            Git(GitBase, "clone", "-q", "--branch", into, bare, tmp);
            if (Git(tmp, "merge", "--no-ff", $"origin/{Str(pr["head"])}", "-m", Str(body["commit_title"]) ?? $"Merge pull request #{num}").Code != 0)
                return StubReply.Message(405, "Pull Request is not mergeable");
            if (Git(tmp, "push", "-q", "origin", $"HEAD:{into}") is { Code: not 0 } push) return StubReply.Message(500, push.Out);
            sha = Git(tmp, "rev-parse", "HEAD").Out;
        }
        finally { DeleteTree(tmp); }
        pr["state"] = "closed";
        pr["merged"] = true;
        pr["merge_commit_sha"] = sha;
        pr["head_sha"] = head;
        SavePrs(o, n, prs);
        return StubReply.Json(200, new JsonObject { ["sha"] = sha, ["merged"] = true, ["message"] = "Pull Request successfully merged" });
    }

    // --- Actions and environments -------------------------------------------------------------

    /// <summary>A GitHub App installation that lacks a permission: &lt;owner&gt;/&lt;name&gt;.deny lists the ones it does not have.</summary>
    private string? Denied(string o, string n, string method, string rest)
    {
        var f = Path.Combine(GitBase, o, n + ".deny");
        if (method == "GET" || !File.Exists(f)) return null;
        var need = rest.StartsWith("/environments/", StringComparison.Ordinal) ? "environments=write"
            : rest.StartsWith("/actions/variables", StringComparison.Ordinal) ? "variables=write"
            : Dispatches().IsMatch(rest) ? "actions=write" : null;
        return need is not null && File.ReadAllLines(f).Select(l => l.Trim()).Contains(need) ? need : null;
    }

    private StubReply Actions(string method, string o, string n, string rest, JsonObject body, IQueryCollection q)
    {
        if (method == "POST" && rest == "/actions/workflows/deploy.yml/dispatches") return Dispatch(o, n, body);
        if (method == "POST" && rest == "/actions/workflows/destroy.yml/dispatches") return DispatchDestroy(o, n, body);
        if (method == "GET" && rest == "/actions/workflows/destroy.yml")
            return File.Exists(Path.Combine(GitBase, o, n + ".unmigrated")) ? StubReply.Message(404, "Not Found") : StubReply.Json(200, new JsonObject { ["path"] = ".github/workflows/destroy.yml" });
        var s = State();
        var runs = s["runs"]!.AsObject();
        if (method == "GET" && rest is "/actions/runs" or "/actions/workflows/destroy.yml/runs")
        {
            var branch = q["branch"].ToString();
            var list = runs.Select(kv => kv.Value!.AsObject()).Where(r => Str(r["repo"]) == $"{o}/{n}" && (branch.Length == 0 || Str(r["head_branch"]) == branch))
                .OrderByDescending(r => r["id"]!.GetValue<int>()).ToList();
            return StubReply.Json(200, new JsonObject { ["total_count"] = list.Count, ["workflow_runs"] = new JsonArray([.. list.Select(r => r.DeepClone())]) });
        }
        // Has the app deployed before (spec 41)? Its successful deploy runs, or <owner>/<name>.deployed says so.
        if (method == "GET" && rest == "/actions/workflows/deploy.yml/runs")
        {
            var deploys = runs.Select(kv => kv.Value!.AsObject()).Count(r => Str(r["repo"]) == $"{o}/{n}" && Str(r["environment"]) is { Length: > 0 }
                && (q["status"].ToString().Length == 0 || Str(r["conclusion"]) == q["status"].ToString()));
            return StubReply.Json(200, new JsonObject { ["total_count"] = deploys + (File.Exists(Path.Combine(GitBase, o, n + ".deployed")) ? 1 : 0), ["workflow_runs"] = new JsonArray() });
        }
        if (method == "GET" && RunById().Match(rest) is { Success: true } rm)
        {
            if (runs[rm.Groups[1].Value] is not JsonObject r) return StubReply.Message(404, "Not Found");
            if (rm.Groups[2].Value == "/jobs")
                return StubReply.Json(200, new JsonObject { ["jobs"] = new JsonArray(new JsonObject { ["id"] = r["id"]!.GetValue<int>(), ["name"] = "deploy", ["conclusion"] = r["conclusion"]?.DeepClone() }) });
            if (Str(r["status"]) != "completed" && !File.Exists(Path.Combine(GitBase, Str(r["repo"]) + ".slow")))
            {
                r["status"] = "completed";
                r["conclusion"] = r["final"]?.DeepClone();
                Save(s);
            }
            return StubReply.Json(200, r.DeepClone());
        }
        if (method == "GET" && JobLogs().Match(rest) is { Success: true } jm)
            return new(200, Text: Str(s["logs"]![$"job-{jm.Groups[1].Value}"]) ?? "deploy succeeded");
        if (method == "GET" && rest == "/actions/oidc/customization/sub")
        {
            var f = Path.Combine(GitBase, o, n + ".oidc.json");
            return StubReply.Json(200, File.Exists(f) ? JsonNode.Parse(File.ReadAllText(f)) : new JsonObject { ["use_default"] = true });
        }
        if (method == "PUT" && Environment().Match(rest) is { Success: true } em)
        {
            var vars = s["vars"]!.AsObject();
            vars[$"{o}/{n}/env/{em.Groups[1].Value}"] ??= new JsonObject();
            Save(s);
            return StubReply.Json(200, new JsonObject { ["name"] = em.Groups[1].Value });
        }
        if (Variables().Match(rest) is { Success: true } vm)
        {
            var scope = vm.Groups[2].Success ? $"{o}/{n}/env/{vm.Groups[2].Value}" : $"{o}/{n}/repo";
            var name = vm.Groups[4].Success ? vm.Groups[4].Value : "";
            var vars = s["vars"]!.AsObject();
            var set = vars[scope] as JsonObject ?? [];
            vars[scope] = set;
            if (method == "POST" && name.Length == 0)
            {
                var key = Str(body["name"]) ?? "";
                if (set.ContainsKey(key)) return StubReply.Message(409, "Already exists");
                set[key] = body["value"]?.DeepClone();
                Save(s);
                return StubReply.Json(201, new JsonObject());
            }
            if (method == "PATCH" && name.Length > 0)
            {
                set[name] = body["value"]?.DeepClone();
                Save(s);
                return new(204);
            }
        }
        return StubReply.Message(404, "Not Found");
    }

    private StubReply Dispatch(string o, string n, JsonObject body)
    {
        var bare = Bare(o, n);
        var branch = Str(body["ref"]) ?? "";
        var sha = Head(bare, branch);
        if (sha.Length == 0) return StubReply.Message(422, $"No ref found for: {branch}");
        // Like GitHub: an input the branch's deploy.yml does not declare is refused (environment is always declared;
        // the stub's branches carry no workflow file unless a test commits one).
        var wf = Git(bare, "show", $"{sha}:.github/workflows/deploy.yml").Out;
        var inputs = body["inputs"] as JsonObject ?? [];
        var extra = inputs.Select(kv => kv.Key).Where(k => k != "environment" && !Regex.IsMatch(wf, $@"(?m)^\s+{Regex.Escape(k)}:")).ToList();
        if (extra.Count > 0) return StubReply.Message(422, $"Unexpected inputs provided: [{string.Join(", ", extra)}]");
        var fail = Git(bare, "show", $"{sha}:deploy-fail.txt");
        var s = State();
        var id = NextId(s);
        var env = Str(inputs["environment"]) ?? "";
        var orphan = Path.Combine(GitBase, o, n + ".orphan");
        var error = fail.Code == 0 ? fail.Out : File.Exists(orphan)
            ? $"a resource with the ID \"{File.ReadAllText(orphan)}\" already exists - to be managed via Terraform this resource needs to be imported into the State." : null;
        var conclusion = error is null ? "success" : "failure";
        var run = new JsonObject
        {
            ["id"] = id, ["repo"] = $"{o}/{n}", ["head_branch"] = branch, ["head_sha"] = sha, ["event"] = "workflow_dispatch", ["status"] = "completed",
            ["conclusion"] = conclusion, ["environment"] = env, ["html_url"] = $"https://github.test/{o}/{n}/actions/runs/{id}", ["inputs"] = inputs.DeepClone(),
        };
        // <owner>/<name>.slow: the run stays in_progress until the file is gone (a real one takes about 60 minutes).
        if (File.Exists(Path.Combine(GitBase, o, n + ".slow"))) { run["status"] = "in_progress"; run["conclusion"] = null; run["final"] = conclusion; }
        s["runs"]![$"{id}"] = run;
        var logs = s["logs"]!.AsObject();
        if (conclusion == "failure")
        {
            logs[$"job-{id}"] = $"deploy\nRun terraform apply\nError: {error}\n##[error]Process completed with exit code 1.";
        }
        else
        {
            // Every deploy smoke-checks its urls, so they point back at this stub (see /preview).
            var outputs = new JsonObject
            {
                ["api_url"] = Output($"http://localhost:{port}/preview/{o}/{n}/{env}/api", false),
                ["react_url"] = Output($"http://localhost:{port}/preview/{o}/{n}/{env}/web", false),
                ["qa_user"] = Output($"qa-{env}@{n}.test", false),
                ["qa_password"] = Output($"pw-{env}", true),
            };
            // <owner>/<name>.noauth: a target without the auth add-on, so no QA user to sign in as.
            if (File.Exists(Path.Combine(GitBase, o, n + ".noauth"))) { outputs.Remove("qa_user"); outputs.Remove("qa_password"); }
            // <owner>/<name>.telemetry: a template with the telemetry proof's outputs (spec 26).
            if (File.Exists(Path.Combine(GitBase, o, n + ".telemetry")))
            {
                outputs["application_insights_app_id"] = Output($"app-{env}", false);
                outputs["trace_page_path"] = Output("/items", false);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(TfState(n, env))!);
            File.WriteAllText(TfState(n, env), new JsonObject { ["version"] = 4, ["outputs"] = outputs }.ToJsonString());
        }
        Save(s);
        return new(204);
    }

    private StubReply DispatchDestroy(string o, string n, JsonObject body)
    {
        var sha = Head(Bare(o, n), "main");
        if (Str(body["ref"]) != "main" || sha.Length == 0) return StubReply.Message(422, "No ref found for: " + Str(body["ref"]));
        var env = Str(body["inputs"]?["environment"]) ?? "";
        var s = State();
        var id = NextId(s);
        s["runs"]![$"{id}"] = new JsonObject
        {
            ["id"] = id, ["repo"] = $"{o}/{n}", ["head_branch"] = "main", ["head_sha"] = sha, ["event"] = "workflow_dispatch", ["status"] = "completed",
            ["conclusion"] = "success", ["display_title"] = $"destroy {env}", ["html_url"] = $"https://github.test/{o}/{n}/actions/runs/{id}", ["inputs"] = body["inputs"]!.DeepClone(),
        };
        File.Delete(TfState(n, env));
        File.Delete(Path.Combine(GitBase, o, n + ".orphan"));
        Save(s);
        return new(204);
    }

    private string TfState(string n, string env) => Path.Combine(GitBase, "tfstate", n, env + ".tfstate");

    private static JsonObject Output(string value, bool sensitive) => new() { ["value"] = value, ["sensitive"] = sensitive };

    // --- deploy state: one JSON file ------------------------------------------------------------

    private string StateFile => Path.Combine(GitBase, "deploy-state.json");

    private JsonObject State()
    {
        var s = File.Exists(StateFile) ? JsonNode.Parse(File.ReadAllText(StateFile)) as JsonObject ?? [] : [];
        foreach (var k in new[] { "runs", "vars", "logs" })
            if (s[k] is not JsonObject) s[k] = new JsonObject();
        s["seq"] ??= 0;
        return s;
    }

    private void Save(JsonObject s) => File.WriteAllText(StateFile, s.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

    private static int NextId(JsonObject s)
    {
        var next = s["seq"]!.GetValue<int>() + 1;
        s["seq"] = next;
        return next;
    }

    // --- helpers ------------------------------------------------------------------------------

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n?.ToString();

    /// <summary><c>git -C dir</c> with a fixed identity; its exit code and its output, stdout then stderr, trimmed.</summary>
    private static (int Code, string Out) Git(string dir, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in (string[])["-C", dir, "-c", "user.name=github", "-c", "user.email=github@stub", .. args]) psi.ArgumentList.Add(a);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, (output + err.Result).Trim());
    }

    private static void DeleteTree(string dir)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [GeneratedRegex(@"^/preview/([^/]+)/([^/]+)/[^/]+/(api/health|web|web/api/health)$")] private static partial Regex Preview();
    [GeneratedRegex(@"^/orgs/([^/]+)/repos$")] private static partial Regex OrgRepos();
    [GeneratedRegex(@"^/repos/([^/]+)/([^/]+)(/.*)?$")] private static partial Regex Repo();
    [GeneratedRegex(@"^/pulls/(\d+)(/merge)?$")] private static partial Regex Pull();
    [GeneratedRegex(@"^/(actions|environments)/")] private static partial Regex ActionsOrEnvironments();
    [GeneratedRegex(@"^/actions/workflows/.+/dispatches$")] private static partial Regex Dispatches();
    [GeneratedRegex(@"^/actions/runs/(\d+)(/jobs)?$")] private static partial Regex RunById();
    [GeneratedRegex(@"^/actions/jobs/(\d+)/logs$")] private static partial Regex JobLogs();
    [GeneratedRegex(@"^/environments/([^/]+)$")] private static partial Regex Environment();
    [GeneratedRegex(@"^/(environments/([^/]+)|actions)/variables(/([^/]+))?$")] private static partial Regex Variables();
    [GeneratedRegex(@"^/app-manifests/([^/]+)/conversions$")] private static partial Regex ManifestConversion();
    [GeneratedRegex(@"^/app/installations/(\d+)/access_tokens$")] private static partial Regex AccessTokens();
    [GeneratedRegex(@"^/organizations/[^/]+/settings/apps/new$")] private static partial Regex OrgAppsNew();
    [GeneratedRegex(@"^/apps/[^/]+/installations/new$")] private static partial Regex AppInstallNew();

    // --- The GitHub App (spec 14) --------------------------------------------------------------------------------
    // The App lives in <GitBase>/app.json once a manifest code is converted (any code but "bad"), with a real RSA key, so
    // the factory's JWT is checked. Installations are <GitBase>/installations.json ([{ id, account, selection,
    // permissions }], written by a test or the simulator). An installation token is ghs_<id>_<n> and acts as its account;
    // like GitHub, it cannot read /user or create a user's repo. A user token is ghu_<n> (the code "sim-code", or a refresh
    // token ghr_<n>), lasting 8 hours.

    private string AppFile => Path.Combine(GitBase, "app.json");

    private StubReply? App(string method, string path, JsonObject body, string auth, IQueryCollection q)
    {
        // The browser's side of init: the manifest form, the install page and the sign-in, each answered as the human would.
        if (method == "POST" && (path == "/settings/apps/new" || OrgAppsNew().IsMatch(path)))
        {
            var manifest = JsonNode.Parse(Str(body["manifest"]) ?? "{}")!;
            File.WriteAllText(Path.Combine(GitBase, "pending-manifest.json"), manifest.ToJsonString());
            var redirect = Str(manifest["redirect_url"]) ?? "";
            return new(302, Headers: new Dictionary<string, string> { ["Location"] = $"{redirect}?code=sim-code&state={Uri.EscapeDataString(q["state"].ToString())}" });
        }
        if (method == "GET" && AppInstallNew().IsMatch(path))
        {
            var perms = File.Exists(AppFile) ? JsonNode.Parse(File.ReadAllText(AppFile))!["permissions"]?.DeepClone() : null;
            File.WriteAllText(Path.Combine(GitBase, "installations.json"),
                new JsonArray(new JsonObject { ["id"] = 77, ["account"] = login, ["selection"] = File.Exists(Path.Combine(GitBase, "install-selected")) ? "selected" : "all", ["permissions"] = perms ?? new JsonObject() }).ToJsonString());
            return new(200, Text: "<!doctype html><p>Installed.</p>", ContentType: "text/html");
        }
        if (method == "GET" && path == "/login/oauth/authorize")
            return new(302, Headers: new Dictionary<string, string> { ["Location"] = $"{q["redirect_uri"]}?code=sim-code&state={Uri.EscapeDataString(q["state"].ToString())}" });
        if (method == "POST" && ManifestConversion().Match(path) is { Success: true } mc) return Convert(mc.Groups[1].Value);
        if (method == "POST" && path == "/login/oauth/access_token") return OAuth(body);
        if (path == "/app" || path.StartsWith("/app/", StringComparison.Ordinal))
        {
            if (!JwtOk(auth)) return StubReply.Message(401, "A JSON web token could not be decoded");
            var app = JsonNode.Parse(File.ReadAllText(AppFile))!;
            if (method == "GET" && path == "/app") return StubReply.Json(200, new JsonObject { ["id"] = app["id"]!.GetValue<long>(), ["slug"] = Str(app["slug"]), ["name"] = Str(app["name"]) });
            if (method == "GET" && path == "/app/installations") return StubReply.Json(200, Installations());
            if (method == "POST" && AccessTokens().Match(path) is { Success: true } at)
            {
                var id = long.Parse(at.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                if (!Installations().OfType<JsonObject>().Any(i => i["id"]!.GetValue<long>() == id)) return StubReply.Message(404, "Not Found");
                var n = Counter("installation-tokens");
                return StubReply.Json(201, new JsonObject { ["token"] = $"ghs_{id}_{n}", ["expires_at"] = DateTimeOffset.UtcNow.AddHours(1).ToString("yyyy-MM-ddTHH:mm:ssZ") });
            }
            return StubReply.Message(404, "Not Found");
        }
        var installation = InstallationOf(auth);
        if (installation is null) return null;
        if (path == "/user" || (method == "POST" && path == "/user/repos")) return StubReply.Message(403, "Resource not accessible by integration");
        if (method == "GET" && path == "/installation/repositories")
        {
            var account = Str(installation["account"])!;
            var dir = new DirectoryInfo(Path.Combine(GitBase, account));
            var repos = dir.Exists ? dir.GetDirectories("*.git").OrderByDescending(d => d.LastWriteTimeUtc).ToList() : [];
            return StubReply.Json(200, new JsonObject
            {
                ["total_count"] = repos.Count,
                ["repositories"] = new JsonArray([.. repos.Select(d => (JsonNode)new JsonObject { ["full_name"] = $"{account}/{d.Name[..^4]}", ["pushed_at"] = d.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ") })]),
            });
        }
        return null;
    }

    private StubReply Convert(string code)
    {
        if (code == "bad") return StubReply.Message(404, "Not Found");
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var app = new JsonObject
        {
            ["id"] = 1001L, ["slug"] = "ai-factory-sim", ["name"] = "AI factory (sim)", ["client_id"] = "Iv1.sim", ["client_secret"] = "sim-secret",
            ["pem"] = rsa.ExportRSAPrivateKeyPem(), ["owner"] = new JsonObject { ["login"] = login },
            // The manifest the browser posted, kept for the install page to grant.
            ["permissions"] = File.Exists(Path.Combine(GitBase, "pending-manifest.json"))
                ? JsonNode.Parse(File.ReadAllText(Path.Combine(GitBase, "pending-manifest.json")))!["default_permissions"]?.DeepClone() : null,
        };
        File.WriteAllText(AppFile, app.ToJsonString());
        return StubReply.Json(201, app);
    }

    private StubReply OAuth(JsonObject form)
    {
        var refresh = Str(form["refresh_token"]);
        var ok = Str(form["grant_type"]) == "refresh_token" ? refresh?.StartsWith("ghr_", StringComparison.Ordinal) == true : Str(form["code"]) == "sim-code";
        if (!ok || Str(form["client_secret"]) != "sim-secret")
            return StubReply.Json(200, new JsonObject { ["error"] = "bad_verification_code", ["error_description"] = "The code passed is incorrect or expired." });
        var n = Counter("user-tokens");
        return StubReply.Json(200, new JsonObject { ["access_token"] = $"ghu_{n}", ["refresh_token"] = $"ghr_{n}", ["expires_in"] = 28800, ["token_type"] = "bearer" });
    }

    private JsonArray Installations()
    {
        var f = Path.Combine(GitBase, "installations.json");
        if (!File.Exists(f)) return [];
        return new JsonArray([.. JsonNode.Parse(File.ReadAllText(f))!.AsArray().OfType<JsonObject>().Select(i => (JsonNode)new JsonObject
        {
            ["id"] = i["id"]!.GetValue<long>(), ["account"] = new JsonObject { ["login"] = Str(i["account"]) },
            ["repository_selection"] = Str(i["selection"]) ?? "all", ["permissions"] = i["permissions"]?.DeepClone() ?? new JsonObject(),
        })]);
    }

    private JsonObject? InstallationOf(string auth)
    {
        if (!auth.StartsWith("Bearer ghs_", StringComparison.Ordinal)) return null;
        var id = auth["Bearer ghs_".Length..].Split('_')[0];
        var f = Path.Combine(GitBase, "installations.json");
        return File.Exists(f) ? JsonNode.Parse(File.ReadAllText(f))!.AsArray().OfType<JsonObject>().FirstOrDefault(i => i["id"]!.ToString() == id) : null;
    }

    private bool JwtOk(string auth)
    {
        if (!File.Exists(AppFile) || !auth.StartsWith("Bearer ", StringComparison.Ordinal)) return false;
        var parts = auth["Bearer ".Length..].Split('.');
        if (parts.Length != 3) return false;
        var app = JsonNode.Parse(File.ReadAllText(AppFile))!;
        using var rsa = System.Security.Cryptography.RSA.Create();
        rsa.ImportFromPem(Str(app["pem"]));
        static byte[] B64(string s) => System.Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
        if (!rsa.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), B64(parts[2]), System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.RSASignaturePadding.Pkcs1)) return false;
        var claims = JsonNode.Parse(B64(parts[1]))!;
        return Str(claims["iss"]) == app["id"]!.ToString() && claims["exp"]!.GetValue<long>() > DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    private int Counter(string name)
    {
        var f = Path.Combine(GitBase, $"{name}.count");
        var n = (File.Exists(f) ? int.Parse(File.ReadAllText(f), System.Globalization.CultureInfo.InvariantCulture) : 0) + 1;
        File.WriteAllText(f, n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return n;
    }

    private static JsonObject Form(string raw)
    {
        var o = new JsonObject();
        foreach (var pair in raw.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            o[Uri.UnescapeDataString(kv[0].Replace('+', ' '))] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "";
        }
        return o;
    }
}
