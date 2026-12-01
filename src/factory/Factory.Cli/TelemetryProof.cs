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
        var skip = string.IsNullOrEmpty(appId) ? "no application_insights_app_id"
            : string.IsNullOrEmpty(page) ? "no trace_page_path"
            : string.IsNullOrEmpty(frontend) ? "no front end" : null;
        if (skip is not null)
        {
            lines.Add($"skipped: {skip}");
            return TelemetryOutcome.Skipped(skip);
        }
        lines.Add($"app: {appId}");

        // A minute early, for the clock skew between this machine and Azure's.
        var start = clock.GetUtcNow().AddMinutes(-1);
        if (Read(outputs, frontend!, page!, shots, lines) is { } failed) return TelemetryOutcome.Miss($"read step: {failed}");

        var file = Path.Combine(factory.Value.TempPath, $"tmp{Guid.NewGuid():N}.tmp");
        files.EnsureDirectory(factory.Value.TempPath);
        // Through a file (@path): az on Windows is a .cmd, and cmd strips the quotes of inline JSON.
        files.WriteAtomic(file, new UTF8Encoding(false).GetBytes(new JsonObject { ["query"] = Kql(start, Resource(page!)) }.ToJsonString()));
        try
        {
            var began = clock.GetUtcNow();
            var deadline = began.AddSeconds(O.Telemetry);
            string[] args = ["rest", "--method", "post", "--resource", Api, "--url", $"{Api}/v1/apps/{appId}/query", "--body", $"@{file}"];
            for (var poll = 1; ; poll++)
            {
                var r = tools.Az(args);
                var row = r.Code == 0 ? FirstRow(r.Out) : null;
                lines.Add(row is { Length: > 0 } ? $"poll {poll}: request {row}"
                    : row is not null ? $"poll {poll}: no request yet"
                    : $"poll {poll}: az failed: {r.Lines.FirstOrDefault() ?? $"exited {r.Code}"}");
                if (row is { Length: > 0 })
                {
                    lines.Add($"pass in {Seconds(began)}s");
                    return TelemetryOutcome.Pass;
                }
                if (clock.GetUtcNow() >= deadline) break;
                pause.Sleep(Every);
            }
            lines.Add($"miss after {Seconds(began)}s");
            Arrived(appId!, start, file, lines);
            return TelemetryOutcome.Miss($"no request reached Application Insights {appId} in {O.Telemetry}s");
        }
        finally { files.DeleteFile(file); }
    }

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

    /// <summary>The trace page's resource, its last path segment (<c>/items</c> → <c>items</c>): what the read asks the API for.</summary>
    public static string Resource(string page) =>
        page.Split('?', '#')[0].Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";

    /// <summary>
    /// The query: a request for <paramref name="resource"/> since <paramref name="start"/>. Not any request: canary 42's
    /// probes still hit the traced /openapi/v1.json, and "any request" passed on one.
    /// </summary>
    public static string Kql(DateTimeOffset start, string resource) =>
        $"requests | where timestamp > datetime({Stamp(start)})"
        + $" and url has \"{resource}\" | project timestamp, operation_Id, name, resultCode, cloud_RoleName | take 1";

    /// <summary>The read step: null when the page's /api/ call answered 200, else why not.</summary>
    private string? Read(IReadOnlyDictionary<string, string?> outputs, string frontend, string page, string shots, List<string> lines)
    {
        var user = outputs.GetValueOrDefault("qa_user");
        var pw = outputs.GetValueOrDefault("qa_password");
        var signedIn = !string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(pw);
        List<string> a = ["--url", frontend];
        if (signedIn) a.AddRange(["--user", user!]);
        a.AddRange(["--shots", shots, "--seconds", O.Signin.ToString(CultureInfo.InvariantCulture), "--read", page]);
        files.EnsureDirectory(shots);
        var r = tools.Signin(a, signedIn ? pw! : "");
        var said = r.Lines.Select(l => signedIn ? l.Replace(pw!, "***", StringComparison.Ordinal) : l).ToList();
        lines.AddRange(said);
        if (r.Code == 0) return null;
        var why = said.LastOrDefault(l => l.StartsWith("error: ", StringComparison.OrdinalIgnoreCase));
        return why is null ? $"exited {r.Code}" : why["error: ".Length..];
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
