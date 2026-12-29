using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Factory.Server;

/// <summary>The contract's "Dashboard API" table, mapped. Anything else is a 404 with <c>{ ok, message }</c>.</summary>
public static partial class DashboardRoutes
{
    private const string Job = "{id:regex(^[A-Z]+-\\d+$)}";
    private const string Session = "{sid:regex(^S-\\d+$)}";

    public static WebApplication MapDashboard(this WebApplication app, bool requireSignin = false)
    {
        if (requireSignin) app.UseMiddleware<SigninGate>();
        app.Use(async (ctx, next) =>
        {
            if (Uri.UnescapeDataString(ctx.Request.Path.Value ?? "").Contains("..", StringComparison.Ordinal))
            {
                await ReplyWriter.WriteAsync(ctx, Reply.BadPath());
                return;
            }
            // Writes take the gate, except a move: it may be a merge, so IdeaSessions.Move takes it itself.
            var gate = ctx.RequestServices.GetRequiredService<WriteGate>();
            var write = ctx.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method);
            var job = JobPath().Match(ctx.Request.Path.Value ?? "");
            using var held = write && job.Groups[2].Value != "move" ? await gate.EnterAsync(ctx.RequestAborted) : null;
            if (held is not null && gate.IsMerging(job.Groups[1].Value))
            {
                await ReplyWriter.WriteAsync(ctx, IdeaSessions.IsMerging(job.Groups[1].Value));
                return;
            }
            try { await next(ctx); }
            catch (Exception e) when (!ctx.Response.HasStarted)
            {
                app.Logger.LogWarning("{Method} {Path}: {Message}", ctx.Request.Method, ctx.Request.Path, e.Message);
                await ReplyWriter.WriteAsync(ctx, Reply.Error(500, e.Message));
            }
        });

        Get(app, "/", (StaticFiles f) => f.Index());
        Get(app, "/index.html", (StaticFiles f) => f.Index());
        Get(app, "/state/{**rest}", (StaticFiles f, string rest) => f.State(rest));
        Get(app, "/assets/{**rest}", (StaticFiles f, string rest) => f.Assets(rest));
        foreach (var name in StaticFiles.AppFiles) Get(app, "/" + name, (StaticFiles f) => f.App(name));

        Get(app, "/api/agents/{agentId:regex(^[A-Za-z0-9_-]+$)}/transcript", (JobsApi j, string agentId) => j.Transcript(agentId));
        Get(app, $"/api/jobs/{Job}/files", (JobsApi j, string id) => j.Files(id));
        Map(app, "PUT", $"/api/jobs/{Job}/spec", (JobsApi j, string id, string body) => j.EditSpec(id, body));
        Map(app, "POST", $"/api/jobs/{Job}/move", (IdeaSessions s, string id, string body) => s.Move(id, body));
        Map(app, "POST", $"/api/jobs/{Job}/resume", (JobsApi j, string id, string _) => j.Resume(id));
        Map(app, "POST", $"/api/jobs/{Job}/redeploy", (JobsApi j, string id, string _) => j.Redeploy(id));
        Map(app, "POST", $"/api/jobs/{Job}/destroy", (JobsApi j, string id, string _) => j.Destroy(id));
        Get(app, $"/api/jobs/{Job}/qa-login", (JobsApi j, string id) => j.QaLogin(id));
        app.MapPost("/api/canary", (HttpContext ctx, JobsApi j) => ReplyWriter.WriteAsync(ctx, j.Canary()));
        Get(app, "/api/canary", (CanaryDue d) => d.Read());
        Get(app, "/api/platform", (PlatformApi p) => p.Read());
        app.MapPost("/api/platform/start", (HttpContext ctx, PlatformApi p) => ReplyWriter.WriteAsync(ctx, p.Start()));
        app.MapPost("/api/platform/sleep", (HttpContext ctx, PlatformApi p) => ReplyWriter.WriteAsync(ctx, p.Sleep()));

        Get(app, "/api/merging", (WriteGate g) => Reply.Data(new JsonArray([.. g.Merging.Select(id => (JsonNode)id)])));
        Get(app, "/api/issues", (ReadsApi r) => r.Issues());
        app.MapPost("/api/issues", async (HttpContext ctx, ReadsApi r) => await ReplyWriter.WriteAsync(ctx, r.ChangeIssue(await Body(ctx))));
        Get(app, "/api/checklist", (ReadsApi r) => r.Checklist());
        app.MapPost("/api/checklist", async (HttpContext ctx, ReadsApi r) => await ReplyWriter.WriteAsync(ctx, r.ChangeChecklist(await Body(ctx))));
        Get(app, "/api/evals", (ReadsApi r) => r.Evals());
        Map(app, "PUT", $"/api/evals/{Job}/feedback", (ReadsApi r, string id, string body) => r.Feedback(id, body));
        Get(app, "/api/ideate/config", (ReadsApi r) => r.IdeateConfig());
        Get(app, "/api/repos", (ReadsApi r) => r.Repos());
        Get(app, "/api/sessions", (ReadsApi r) => r.Sessions());
        Get(app, $"/api/sessions/{Session}", (ReadsApi r, string sid) => r.Session(sid));
        app.MapPost("/api/purge", (HttpContext ctx, ReadsApi r) => ReplyWriter.WriteAsync(ctx, r.Purge()));
        Map(app, "POST", "/api/ideas/{id:regex(^I-\\d+$)}/abandon", (ReadsApi r, string id, string _) => r.AbandonIdea(id));
        Get(app, "/api/ideas/{id:regex(^I-\\d+$)}/product", (ProductReads p, string id) => p.Read(id));
        Map(app, "POST", "/api/ideas/{id:regex(^I-\\d+$)}/implement", (IdeaSessions s, string id, string _) => s.Implement(id));
        Get(app, "/api/ideas/{id:regex(^I-\\d+$)}/session", (ReadsApi r, string id) => r.IdeaSession(id));
        Map(app, "POST", "/api/ideas/{id:regex(^I-\\d+$)}/session", (IdeaSessions s, string id, string _) => s.Resume(id));
        Map(app, "POST", "/api/ideas/{id:regex(^I-\\d+$)}/dismiss", (IdeaSessions s, string id, string _) => s.Dismiss(id));
        Map(app, "POST", "/api/ideas/{id:regex(^I-\\d+$)}/feature", (IdeaSessions s, string id, string body) => s.EditFeature(id, body));
        app.MapGet("/api/ideas/{id:regex(^I-\\d+$)}/prototype/{**rest}",
            (HttpContext ctx, Prototypes p, string id, string rest) => ReplyWriter.WriteAsync(ctx, p.Serve(id, rest)));

        app.MapPost("/api/sessions", async (HttpContext ctx, IdeaSessions s) => await ReplyWriter.WriteAsync(ctx, s.New(await Body(ctx))));
        app.MapPost($"/api/sessions/{Session}/{{action:regex(^(reply|brief|write-specs|close)$)}}",
            async (HttpContext ctx, IdeaSessions s, string sid, string action) => await ReplyWriter.WriteAsync(ctx, s.Handle("POST", sid, action, null, await Body(ctx))));
        app.MapPost($"/api/sessions/{Session}/prototype/approve",
            async (HttpContext ctx, IdeaSessions s, string sid) => await ReplyWriter.WriteAsync(ctx, s.Handle("POST", sid, "prototype-approve", null, await Body(ctx))));
        app.MapMethods($"/api/sessions/{Session}/specs/{{k:regex(^\\d+$)}}", ["POST", "PUT"],
            async (HttpContext ctx, IdeaSessions s, string sid, string k) => await ReplyWriter.WriteAsync(ctx, s.Handle(ctx.Request.Method, sid, "specs", k, await Body(ctx))));

        app.MapFallback((HttpContext ctx) => ReplyWriter.WriteAsync(ctx, Reply.NotFound()));
        return app;
    }

    /// <summary>/api/jobs/&lt;id&gt;/&lt;action&gt;: the job a write is about.</summary>
    [GeneratedRegex("^/api/jobs/([^/]+)/([^/]+)$", RegexOptions.IgnoreCase)] private static partial Regex JobPath();

    private static void Get<T>(WebApplication app, string pattern, Func<T, Reply> handler) where T : notnull =>
        app.MapGet(pattern, (HttpContext ctx, T svc) => ReplyWriter.WriteAsync(ctx, handler(svc)));

    private static void Get<T>(WebApplication app, string pattern, Func<T, string, Reply> handler) where T : notnull =>
        app.MapGet(pattern, (HttpContext ctx, T svc) => ReplyWriter.WriteAsync(ctx, handler(svc, RouteValue(ctx))));

    private static void Map<T>(WebApplication app, string method, string pattern, Func<T, string, string, Reply> handler) where T : notnull =>
        app.MapMethods(pattern, [method], async (HttpContext ctx, T svc) => await ReplyWriter.WriteAsync(ctx, handler(svc, RouteValue(ctx), await Body(ctx))));

    /// <summary>The pattern's one route value (id, agentId or rest).</summary>
    private static string RouteValue(HttpContext ctx) =>
        ctx.Request.RouteValues.Values.OfType<string>().FirstOrDefault() ?? "";

    private static async Task<string> Body(HttpContext ctx)
    {
        using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
        return await reader.ReadToEndAsync(ctx.RequestAborted);
    }
}
