using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Cli;

/// <summary>
/// Deploy step 7b, the telemetry proof (spec 26; contract, "Deploy"). The read step (signin-smoke.mjs --read) loads the
/// trace page, signed in when the preview has a QA user, then the preview's Application Insights is polled through
/// <c>az rest</c> for a request since then. Probes hit /alive, which the templates do not trace, so only the read makes
/// one. It proves the Azure wiring; the template's AppHost test proves the spans at build time.
/// </summary>
public sealed class TelemetryProof(IToolRunner tools, IFileStore files, IPause pause, TimeProvider clock, IOptions<DeployOptions> options,
    IOptions<FactoryOptions> factory) : ITelemetryProof
{
    private const string Api = "https://api.applicationinsights.io";
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(30);
    private DeployOptions O => options.Value;

    public TelemetryOutcome Prove(IReadOnlyDictionary<string, string?> outputs, JsonObject? urls, string shots, List<string> lines)
    {
        var appId = outputs.GetValueOrDefault("application_insights_app_id");
        var page = outputs.GetValueOrDefault("trace_page_path");
        var frontend = PsJsonReader.Str(urls?["frontend"]);
        if (Skip(outputs, urls, lines) is { } skipped) return skipped;
        if (Unnamed(outputs, lines) is { } unnamed) return unnamed;

        // A minute early, for the clock skew between this machine and Azure's.
        var start = clock.GetUtcNow().AddMinutes(-1);
        var signedIn = !string.IsNullOrEmpty(outputs.GetValueOrDefault("qa_user")) && !string.IsNullOrEmpty(outputs.GetValueOrDefault("qa_password"));
        var (failed, miss) = Read(outputs, frontend!, page!, shots, lines);
        if (failed is not null) return TelemetryOutcome.Miss($"read step: {failed}");

        var file = Path.Combine(factory.Value.TempPath, $"tmp{Guid.NewGuid():N}.tmp");
        files.EnsureDirectory(factory.Value.TempPath);
        // Through a file (@path): az on Windows is a .cmd, and cmd strips the quotes of inline JSON.
        Query(file, Kql(start, Named(outputs) ?? Resource(page!)));
        try
        {
            var began = clock.GetUtcNow();
            var deadline = began.AddSeconds(O.Telemetry);
            string[] args = ["rest", "--method", "post", "--resource", Api, "--url", $"{Api}/v1/apps/{appId}/query", "--body", $"@{file}"];
            var poll = 0;
            while (true)
            {
                poll++;
                var r = tools.Az(args);
                var row = r.Code == 0 ? FirstRow(r.Out) : null;
                lines.Add(row is { Length: > 0 } ? $"poll {poll}: request {row}"
                    : row is not null ? $"poll {poll}: no request yet"
                    : $"poll {poll}: az failed: {Failure(r)}");
                if (row is { Length: > 0 }) break;
                if (clock.GetUtcNow() >= deadline)
                {
                    lines.Add($"miss after {Seconds(began)}s");
                    Arrived(appId!, start, file, lines);
                    return TelemetryOutcome.Miss($"no request reached Application Insights {appId} in {O.Telemetry}s");
                }
                pause.Sleep(Every);
            }

            if (miss is null)
            {
                lines.Add("traces: skipped: no /api/ call from the browser");
                lines.Add($"pass in {Seconds(began)}s");
                return TelemetryOutcome.Pass;
            }

            // Spec 27: the miss read's not-found, logged at Information under the entity scope (the list logs at Debug).
            Query(file, TracesKql(start, MissPath(miss)));
            var why = "no log under the miss read's request";
            List<Func<string, string>> seen = [];
            while (true)
            {
                poll++;
                var r = tools.Az(args);
                var rows = r.Code == 0 ? Rows(r.Out) : null;
                if (rows is null) lines.Add($"poll {poll}: az failed: {Failure(r)}");
                else
                {
                    lines.Add($"poll {poll}: traces {rows.Count}");
                    seen = rows;
                    var logged = rows.Where(c => c("entityId") == "0" && c("entityType").Length > 0).ToList();
                    var log = signedIn ? logged.FirstOrDefault(c => c("endUser").Length > 0) : logged.FirstOrDefault();
                    if (log is not null)
                    {
                        lines.Add($"log: {log("message")} (entity {log("entityType")} 0{(log("endUser").Length > 0 ? ", enduser" : "")})");
                        lines.Add($"pass in {Seconds(began)}s");
                        return TelemetryOutcome.Pass;
                    }
                    why = rows.Count == 0 ? "no log under the miss read's request"
                        : logged.Count == 0 ? "no log with entity.id 0 and entity.type"
                        : "no enduser.id on the signed-in log";
                }
                if (clock.GetUtcNow() >= deadline) break;
                pause.Sleep(Every);
            }
            // The rows themselves, as the preview may be gone before anyone can look (canary 49).
            foreach (var c in seen)
                lines.Add($"row: {c("message")} (severity {c("severityLevel")}, entity.type {Dash(c("entityType"))}, entity.id {Dash(c("entityId"))}, enduser.id {Dash(c("endUser"))})");
            lines.Add($"miss after {Seconds(began)}s");
            return TelemetryOutcome.Miss(why);
        }
        finally { files.DeleteFile(file); }
    }

    public TelemetryOutcome ProveEvent(IReadOnlyDictionary<string, string?> outputs, JsonObject? urls, string shots, string type, string writes, List<string> lines)
    {
        if (Skip(outputs, urls, lines) is { } skipped) return skipped;
        if (Unnamed(outputs, lines) is { } unnamed) return unnamed;
        var appId = outputs["application_insights_app_id"];
        var trace = Guid.NewGuid().ToString("N");
        var (failed, _) = Read(outputs, PsJsonReader.Str(urls?["frontend"])!, outputs["trace_page_path"]!, shots, lines, "--writes", writes, "--trace", trace);
        if (failed is not null) return TelemetryOutcome.Miss($"read step: {failed}");

        var file = Path.Combine(factory.Value.TempPath, $"tmp{Guid.NewGuid():N}.tmp");
        files.EnsureDirectory(factory.Value.TempPath);
        Query(file, EventKql(trace, type));
        try
        {
            var began = clock.GetUtcNow();
            var deadline = began.AddSeconds(O.Telemetry);
            List<Func<string, string>> seen = [];
            for (var poll = 1; ; poll++)
            {
                var r = tools.Az(["rest", "--method", "post", "--resource", Api, "--url", $"{Api}/v1/apps/{appId}/query", "--body", $"@{file}"]);
                var rows = r.Code == 0 ? Rows(r.Out) : null;
                lines.Add(rows is null ? $"poll {poll}: az failed: {Failure(r)}" : $"poll {poll}: spans {rows.Count}");
                seen = rows ?? seen;
                var producers = seen.Where(c => c("itemType") == "dependency").ToList();
                foreach (var p in producers)
                    if (seen.FirstOrDefault(c => c("itemType") == "request" && c("eventId") == p("eventId")) is { } consumer)
                    {
                        lines.Add($"event: {type} {p("eventId")}: {p("cloud_RoleName")} -> {consumer("cloud_RoleName")}");
                        lines.Add($"pass in {Seconds(began)}s");
                        return TelemetryOutcome.Pass;
                    }
                if (clock.GetUtcNow() < deadline) { pause.Sleep(Every); continue; }

                lines.AddRange(seen.Select(c => $"row: {c("itemType")} {c("name")} {c("eventId")} ({c("cloud_RoleName")})"));
                lines.Add($"miss after {Seconds(began)}s");
                return TelemetryOutcome.Miss(producers.Count == 0 ? $"no producer span for {type} in trace {trace}"
                    : $"no consumer span for {type} {producers[0]("eventId")} in trace {trace}");
            }
        }
        finally { files.DeleteFile(file); }
    }

    /// <summary>The event query (spec 29): the producer (<c>dependencies</c>) and consumer (<c>requests</c>) spans of one event type in one trace.</summary>
    public static string EventKql(string trace, string type) =>
        $"union requests, dependencies | where operation_Id == \"{trace}\" and tostring(customDimensions[\"cloudevents.event_type\"]) == \"{type}\""
        + " | project itemType, eventId = tostring(customDimensions[\"cloudevents.event_id\"]), name, cloud_RoleName | take 50";

    /// <summary>The skip both proofs share, its line added: a preview with no Application Insights, trace page or front end.</summary>
    private static TelemetryOutcome? Skip(IReadOnlyDictionary<string, string?> outputs, JsonObject? urls, List<string> lines)
    {
        var skip = string.IsNullOrEmpty(outputs.GetValueOrDefault("application_insights_app_id")) ? "no application_insights_app_id"
            : string.IsNullOrEmpty(outputs.GetValueOrDefault("trace_page_path")) ? "no trace_page_path"
            : string.IsNullOrEmpty(PsJsonReader.Str(urls?["frontend"])) ? "no front end" : null;
        if (skip is null)
        {
            lines.Add($"app: {outputs["application_insights_app_id"]}");
            return null;
        }
        lines.Add($"skipped: {skip}");
        return TelemetryOutcome.Skipped(skip);
    }

    /// <summary>
    /// The miss both proofs share, before anything runs (spec 42): a trace page that names no API resource, as <c>/</c>
    /// does without <c>trace_resource</c>, whose read would take any call for it; or a <c>trace_resource</c> that is not a name.
    /// </summary>
    private static TelemetryOutcome? Unnamed(IReadOnlyDictionary<string, string?> outputs, List<string> lines)
    {
        var page = outputs["trace_page_path"]!;
        var named = Named(outputs);
        var why = named is not null
            ? named.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? null : $"trace_resource '{named}' is not one path segment (letters, digits, - and _)"
            : Resource(page).Length > 0 ? null : $"trace_page_path {page} names no API resource: set the trace_resource output in IaC/outputs.tf to the one the page reads";
        if (why is null) return null;
        lines.Add($"miss: {why}");
        return TelemetryOutcome.Miss(why);
    }

    /// <summary>The preview's <c>trace_resource</c> output (spec 42): the API resource the trace page reads; null when it has none.</summary>
    public static string? Named(IReadOnlyDictionary<string, string?> outputs) =>
        outputs.GetValueOrDefault("trace_resource") is { Length: > 0 } named ? named : null;

    private void Query(string file, string kql) =>
        files.WriteAtomic(file, new UTF8Encoding(false).GetBytes(new JsonObject { ["query"] = kql }.ToJsonString()));

    private static string Dash(string value) => value.Length > 0 ? value : "-";

    private static string Failure(ToolResult r) => r.Lines.FirstOrDefault() ?? $"exited {r.Code}";

    /// <summary>The miss read's path from its last segment but one (<c>/api/items/0</c> → <c>/items/0</c>), as the request's url ends.</summary>
    public static string MissPath(string path) =>
        "/" + string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries).TakeLast(2));

    /// <summary>The traces query (spec 27): the log records under the miss read's request, with the structured-logging fields.</summary>
    public static string TracesKql(DateTimeOffset start, string miss) =>
        $"let op = toscalar(requests | where timestamp > datetime({Stamp(start)}) and url endswith \"{miss}\""
        + " | top 1 by timestamp desc | project operation_Id); traces | where operation_Id == op"
        + " | project timestamp, severityLevel, message, entityType = tostring(customDimensions[\"entity.type\"]),"
        + " entityId = tostring(customDimensions[\"entity.id\"]),"
        + " endUser = coalesce(tostring(customDimensions[\"enduser.id\"]), user_AuthenticatedId) | take 20";

    /// <summary>
    /// On a miss, every request since <paramref name="start"/>, by name and role (canary 44): it tells a resource that
    /// got nothing from one that got only other requests.
    /// </summary>
    private void Arrived(string appId, DateTimeOffset start, string file, List<string> lines)
    {
        files.WriteAtomic(file, new UTF8Encoding(false).GetBytes(new JsonObject { ["query"] = Summary(start) }.ToJsonString()));
        var r = tools.Az(["rest", "--method", "post", "--resource", Api, "--url", $"{Api}/v1/apps/{appId}/query", "--body", $"@{file}"]);
        var rows = r.Code == 0 ? Rows(r.Out) : null;
        if (rows is null) lines.Add($"arrived: az failed: {r.Lines.FirstOrDefault() ?? $"exited {r.Code}"}");
        else if (rows.Count == 0) lines.Add("arrived: nothing");
        else lines.AddRange(rows.Select(c => $"arrived: {c("n")} {c("name")} ({c("cloud_RoleName")})"));
    }

    /// <summary>The miss's summary query: every request since <paramref name="start"/>, the ten commonest.</summary>
    public static string Summary(DateTimeOffset start) =>
        $"requests | where timestamp > datetime({Stamp(start)}) | summarize n = count() by name, cloud_RoleName | order by n desc | take 10";

    private static string Stamp(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    /// <summary>The trace page's resource, its last path segment (<c>/items</c> → <c>items</c>): what the read asks the API for, unless <see cref="Named"/> says.</summary>
    public static string Resource(string page) =>
        page.Split('?', '#')[0].Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";

    /// <summary>
    /// The query: a request for <paramref name="resource"/> since <paramref name="start"/>. Not any request: canary 42's
    /// probes still hit the traced /openapi/v1.json, and "any request" passed on one.
    /// </summary>
    public static string Kql(DateTimeOffset start, string resource) =>
        $"requests | where timestamp > datetime({Stamp(start)})"
        + $" and url has \"{resource}\" | project timestamp, operation_Id, name, resultCode, cloud_RoleName | take 1";

    /// <summary>
    /// The read step: <c>failed</c> null when the page's /api/ call answered 200, else why not; <c>miss</c> the miss read's
    /// path from its <c>step: miss &lt;path&gt; 404</c> line, null when there was none (no browser call to replay).
    /// </summary>
    private (string? failed, string? miss) Read(IReadOnlyDictionary<string, string?> outputs, string frontend, string page, string shots, List<string> lines, params string[] extra)
    {
        var user = outputs.GetValueOrDefault("qa_user");
        var pw = outputs.GetValueOrDefault("qa_password");
        var signedIn = !string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(pw);
        List<string> a = ["--url", frontend];
        if (signedIn) a.AddRange(["--user", user!]);
        a.AddRange(["--shots", shots, "--seconds", O.Signin.ToString(CultureInfo.InvariantCulture), "--read", page]);
        if (Named(outputs) is { } named) a.AddRange(["--resource", named]);
        a.AddRange(extra);
        files.EnsureDirectory(shots);
        var r = tools.Signin(a, signedIn ? pw! : "");
        var said = r.Lines.Select(l => signedIn ? l.Replace(pw!, "***", StringComparison.Ordinal) : l).ToList();
        lines.AddRange(said);
        if (r.Code == 0)
        {
            var miss = said.LastOrDefault(l => l.StartsWith("step: miss ", StringComparison.Ordinal))?["step: miss ".Length..].Split(' ')[0];
            return (null, miss);
        }
        var why = said.LastOrDefault(l => l.StartsWith("error: ", StringComparison.OrdinalIgnoreCase));
        return (why is null ? $"exited {r.Code}" : why["error: ".Length..], null);
    }

    /// <summary>The query API's rows, each as a column lookup by name; null for an answer that is not its JSON.</summary>
    private static List<Func<string, string>>? Rows(string json)
    {
        try
        {
            if (JsonNode.Parse(json)?["tables"]?[0] is not JsonObject table || table["rows"] is not JsonArray rows) return null;
            var cols = (table["columns"] as JsonArray ?? []).Select(c => PsJsonReader.Text(c?["name"])).ToList();
            return [.. rows.OfType<JsonArray>().Select(row => (Func<string, string>)(name =>
                cols.IndexOf(name) is var i and >= 0 && i < row.Count ? PsJsonReader.Text(row[i]) : ""))];
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The query API's first row as <c>&lt;operation_Id&gt; &lt;name&gt; &lt;resultCode&gt; (&lt;role&gt;)</c>; "" for none, null for an answer that is not its JSON.</summary>
    private static string? FirstRow(string json)
    {
        try
        {
            if (JsonNode.Parse(json)?["tables"]?[0] is not JsonObject table) return null;
            if (table["rows"] is not JsonArray rows) return null;
            if (rows.Count == 0 || rows[0] is not JsonArray row) return "";
            var cols = (table["columns"] as JsonArray ?? []).Select(c => PsJsonReader.Text(c?["name"])).ToList();
            string Col(string name) => cols.IndexOf(name) is var i and >= 0 && i < row.Count ? PsJsonReader.Text(row[i]) : "";
            return $"{Col("operation_Id")} {Col("name")} {Col("resultCode")} ({Col("cloud_RoleName")})";
        }
        catch (JsonException) { return null; }
    }

    private int Seconds(DateTimeOffset since) => (int)Math.Round((clock.GetUtcNow() - since).TotalSeconds, MidpointRounding.ToEven);
}
