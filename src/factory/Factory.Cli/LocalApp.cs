using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// The job's app through the aspire CLI: <c>aspire start --isolated</c>, which takes random ports, so it does not collide
/// with an app the human has open. Every wait is bounded, and the caller always stops it (contract, "The app before the deploy").
/// </summary>
public sealed partial class LocalApp(IProcessRunner processes, IFileStore files, IContainerRuntime docker) : ILocalApp
{
    private const string AppHost = ".aspire/apphost.cs";

    /// <summary>A first start pulls images, restores packages and boots a database and an identity provider: 3 to 4 minutes on 2026-12-28.</summary>
    private const int WaitSeconds = 480;

    /// <summary>One wait at a time this long, then a look at the rest: a front end that waits for a failed API never says so.</summary>
    private const int LookSeconds = 15;

    private static readonly Dictionary<string, string?> Quiet = new() { ["ASPIRE_NON_INTERACTIVE"] = "true" };

    /// <summary>The flag store, and its preview rows, where a new flag starts on (docs/FLAGS.md in a target).</summary>
    private static readonly Dictionary<string, string?> WithFlags = new(Quiet) { ["Flags__Store"] = "azurite", ["Flags__Environment"] = "preview" };

    public string? Unavailable(string workDir, string? flag)
    {
        if (Host(workDir) is not { } host) return $"the target has no AppHost ({AppHost})";
        if (FrontEnd(host) is null) return "the target's AppHost starts no web front end";
        if (flag is not null && !host.Contains("Flags:Environment", StringComparison.Ordinal))
            return $"the feature is behind the flag '{flag}', and this AppHost always runs the dev flags, where it is off ({AppHost} reads no Flags:Environment)";
        try { processes.Run("aspire", ["--version"], workDir); }
        catch (Win32Exception) { return "the aspire CLI is not installed (no aspire on PATH)"; }
        return docker.Problem();
    }

    public LocalSite Start(string workDir, string? flag)
    {
        var host = Host(workDir) ?? "";
        var frontEnd = FrontEnd(host) ?? "ui";
        // One left by a run that was killed would answer the wait below in this one's place.
        Stop(workDir);
        // Only for a feature behind a flag: the store's emulator can take 5 minutes to count as healthy (2026-12-28).
        var start = Aspire(workDir, flag is null ? Quiet : WithFlags, "start", "--isolated");
        if (start.ExitCode != 0) throw NotStarted(string.Join('\n', Tail(start.StdOut + "\n" + start.StdErr)));
        WaitFor(workDir, frontEnd);
        var url = Resources(workDir).Where(r => Text(r["displayName"]) == frontEnd).SelectMany(r => r["urls"] as JsonArray ?? [])
            .Select(u => Text(u?["url"])).FirstOrDefault(u => u?.StartsWith("http", StringComparison.Ordinal) == true) ?? throw NotStarted($"{frontEnd} has no address");
        var (user, password) = User(host, workDir);
        return new LocalSite(url, user, password);
    }

    /// <summary>
    /// <c>aspire stop</c>, then the app's own containers, which on Windows it leaves up until the next start. Their data is in
    /// volumes, which stay; a persistent container stays too, since other runs share it.
    /// </summary>
    public void Stop(string workDir)
    {
        string[] own = [.. Resources(workDir).Where(r => Text(r["properties"]?["container.lifetime"]) == "Session")
            .Select(r => Text(r["properties"]?["container.id"])).OfType<string>()];
        Aspire(workDir, "stop");
        if (own.Length > 0) processes.Run("docker", ["rm", "--force", .. own], workDir);
    }

    /// <summary>Until the front end is healthy; a resource that failed, or the time running out, throws.</summary>
    private void WaitFor(string workDir, string frontEnd)
    {
        for (var waited = 0; Aspire(workDir, "wait", frontEnd, "--timeout", $"{LookSeconds}").ExitCode != 0;)
        {
            var resources = Resources(workDir);
            // What exited comes first: what failed to start was mostly waiting for it.
            var failed = resources.Where(r => Exit(r) is not (null or 0)).Select(r => (Name: Name(r), Says: $"{Name(r)} exited {Exit(r)}"))
                .Concat(resources.Where(r => Exit(r) is null && Text(r["state"]) is "FailedToStart" or "Exited").Select(r => (Name: Name(r), Says: $"{Name(r)} {Text(r["state"])}"))).ToList();
            if (failed.Count > 0) throw NotStarted(string.Join('\n', [string.Join(", ", failed.Select(f => f.Says)), .. Log(workDir, failed[0].Name).Select(l => $"{failed[0].Name}: {l}")]));
            if ((waited += LookSeconds) >= WaitSeconds)
                throw NotStarted($"not up after {WaitSeconds} s: " + string.Join(", ", resources.Where(r => Text(r["state"]) is not ("Running" or "Finished") || Text(r["healthStatus"]) == "Unhealthy")
                    .Select(r => $"{Name(r)} {(Text(r["state"]) == "Running" ? "Unhealthy" : Text(r["state"]))}")));
        }
    }

    private string? Host(string workDir) => files.ReadText(Path.Combine(workDir, ".aspire", "apphost.cs"));

    private static string? FrontEnd(string host) =>
        Vite().Match(host) is { Success: true } m ? m.Groups[1].Value : host.Contains("\"blazor-web\"", StringComparison.Ordinal) ? "blazor-web" : null;

    /// <summary>The local realm's first user with a password: the template's qa. No secret: the realm file is in the repo.</summary>
    private (string? User, string? Password) User(string host, string workDir)
    {
        if (!host.Contains("AddKeycloak", StringComparison.Ordinal)) return (null, null);
        var users = JsonNode.Parse(files.ReadText(Path.Combine(workDir, ".aspire", "keycloak", "app-realm.json")) ?? "{}")?["users"] as JsonArray ?? [];
        return users.Select(u => (Text(u?["username"]), (u?["credentials"] as JsonArray ?? []).Where(c => Text(c?["type"]) == "password").Select(c => Text(c?["value"])).FirstOrDefault()))
            .FirstOrDefault(u => u.Item2 is not null);
    }

    private IReadOnlyList<JsonNode> Resources(string workDir) => Json(workDir, "resources", "describe");

    /// <summary>The resource's last log lines. As JSON, since the table is wrapped at a console's width.</summary>
    private IEnumerable<string> Log(string workDir, string resource) =>
        Json(workDir, "logs", "logs", resource, "--tail", "20").Select(l => Text(l["content"])?.TrimEnd()).OfType<string>().Where(l => l.Length > 0);

    /// <summary>The array <paramref name="name"/> of what the command prints as JSON, after any status line; empty when it prints none.</summary>
    private IReadOnlyList<JsonNode> Json(string workDir, string name, params string[] args)
    {
        var text = Ansi().Replace(Aspire(workDir, [.. args, "--format", "Json"]).StdOut, "");
        var at = text.IndexOf('{');
        try { return at < 0 ? [] : [.. (JsonNode.Parse(text[at..])?[name] as JsonArray ?? []).OfType<JsonNode>()]; }
        catch (JsonException) { return []; }
    }

    private static string Name(JsonNode resource) => Text(resource["displayName"]) ?? "?";

    private static int? Exit(JsonNode resource) => resource["exitCode"] is JsonValue v && v.TryGetValue<int>(out var code) ? code : null;

    private ProcessResult Aspire(string workDir, params string[] args) => Aspire(workDir, Quiet, args);

    private ProcessResult Aspire(string workDir, Dictionary<string, string?> environment, params string[] args) =>
        processes.Run("aspire", [.. args, "--apphost", AppHost, "--nologo", "--non-interactive"], workDir, null, environment);

    private static FactoryException NotStarted(string why) => new($"the app did not start: {why}");

    private static IEnumerable<string> Tail(string text) =>
        Ansi().Replace(text, "").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).TakeLast(20);

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    [GeneratedRegex("""AddViteApp\(\s*"([^"]+)" """, RegexOptions.IgnorePatternWhitespace)] private static partial Regex Vite();
    [GeneratedRegex(@"\x1b\[[0-9;]*m")] private static partial Regex Ansi();
}
