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
/// <c>factory probe dependency &lt;J-NNN&gt; [-Restore]</c> (spec 27; contract, "factory commands"): the SRE stage's
/// advisory resiliency probe. The API's <c>appdb-connection</c> secret is pointed at TEST-NET-1, the read step is made,
/// and the Key Vault reference is always put back, so an agent learns how the API behaves with its database gone without
/// ever writing to Azure itself. Nothing it finds blocks the job; only a failed restore does (exit 2).
/// </summary>
public sealed class ProbeDependencyCommand(IPreviewState state, IToolRunner tools, IFileStore files, IFactoryPaths paths, TimeProvider clock, IPause pause,
    IOptions<DeployOptions> options) : ICommand
{
    private const string SecretName = "appdb-connection";
    private static readonly TimeSpan SettleEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SettleLimit = TimeSpan.FromSeconds(300);

    private static readonly Dictionary<string, string> Dead = new(StringComparer.OrdinalIgnoreCase)
    {
        ["postgres"] = "Host=192.0.2.1;Port=5432;Database=probe;Username=probe;Password=probe;Timeout=5",
        ["sqlserver"] = "Server=tcp:192.0.2.1,1433;Database=probe;User ID=probe;Password=probe;Connect Timeout=5;Encrypt=True",
    };

    public string Name => "probe";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        if (!string.Equals(args.Arg(1), "dependency", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(args.Arg(2)))
            throw new FactoryException("probe refused: usage: factory probe dependency <J-NNN> [-Restore]");
        var j = session.Board.Job(args.Arg(2));
        var d = j.Node["deploy"] as JsonObject;
        if (!PsJsonReader.Is(PsJsonReader.Str(d?["status"]), "up"))
            throw new FactoryException($"probe dependency refused: {j.Id} has no live preview");
        var dir = paths.JobDir(j.Id);
        var saved = Path.Combine(dir, "probe-secret.json");
        var restoreOnly = args.Has("Restore");
        if (restoreOnly && files.ReadText(saved) is null) throw new FactoryException($"probe refused: no saved secret for {j.Id}");

        var lines = new List<string>();
        var code = 0;
        // The restarts and reads take minutes: the board is not held for them.
        session.Unlocked(() =>
        {
            var outs = state.Outputs(j.Target ?? "", Preview.Env(j.Id), ["qa_password"]) ?? throw new FactoryException($"{j.Id}'s preview has no Terraform state");
            var shots = Path.Combine(dir, "resilience");
            code = restoreOnly
                ? Restore(JsonNode.Parse(files.ReadText(saved)!)!.AsObject(), saved, outs, shots, lines)
                : Probe(outs, saved, shots, lines);
        });
        files.EnsureDirectory(dir);
        files.WriteAtomic(Path.Combine(dir, $"resilience-{j.Round}.log"), new UTF8Encoding(false).GetBytes(string.Join('\n', lines) + "\n"));
        // A preview left without its database is broken: in sre, the job waits for a human (contract, "The SRE stage").
        j = session.Board.Job(j.Id);
        if (code == 2 && PsJsonReader.Is(j.Stage, Stages.Sre))
        {
            var why = lines[^1]["probe: restore failed: ".Length..];
            BoardMoves.Move(session, j, Stages.Blocked, "orchestrator", clock, "environment",
                $"probe dependency could not restore {SecretName}: {why}; run factory probe dependency {j.Id} -Restore");
        }
        return new CommandResult(code, lines, []);
    }

    private int Probe(IReadOnlyDictionary<string, string?> outs, string saved, string shots, List<string> lines)
    {
        var provider = outs.GetValueOrDefault("database_provider") ?? "";
        if (!Dead.TryGetValue(provider, out var dead)) return Skip($"database_provider {provider} has no server to lose", lines);
        var rg = outs.GetValueOrDefault("resource_group_name") ?? "";
        if (Find(rg) is not var (app, secret)) return Skip($"no container app in {rg} has {SecretName}", lines);
        var vault = PsJsonReader.Str(secret["keyVaultUrl"]);
        if (string.IsNullOrEmpty(vault)) return Skip($"{SecretName} on {app} is not a Key Vault reference", lines);

        var reference = new JsonObject
        {
            ["app"] = app, ["resourceGroup"] = rg, ["keyVaultUrl"] = vault, ["identity"] = PsJsonReader.Str(secret["identity"]) ?? "",
        };
        files.EnsureDirectory(Path.GetDirectoryName(saved)!);
        files.WriteAtomic(saved, new UTF8Encoding(false).GetBytes(reference.ToJsonString()));
        lines.Add($"app: {app} ({rg})");
        lines.Add($"saved: {SecretName} -> keyvaultref {vault}");
        int code;
        try
        {
            var set = tools.Az(["containerapp", "secret", "set", "-n", app, "-g", rg, "--secrets", $"{SecretName}={dead}"]);
            if (set.Code != 0) lines.Add($"dead: az failed: {First(set)}");
            else
            {
                lines.Add($"dead: {SecretName} -> 192.0.2.1 ({provider})");
                var since = clock.GetUtcNow();
                var (revision, failed) = Restart(app, rg);
                lines.Add($"restarted: {failed ?? revision}");
                // The old replica, with its database, serves until the new one is ready (J-048): read only once it has gone.
                if (failed is null && !Settle(app, rg, revision, since, lines))
                    lines.Add("probe: no read: a replica from before the restart still serves");
                else
                {
                    lines.Add($"start: {clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}");
                    var r = Read(outs, shots, 60);
                    lines.AddRange(r.Lines);
                    lines.Add($"probe: read exited {r.Code}");
                }
            }
        }
        finally { code = Restore(reference, saved, outs, shots, lines); }
        return code;
    }

    private int Restore(JsonObject s, string saved, IReadOnlyDictionary<string, string?> outs, string shots, List<string> lines)
    {
        string app = Text(s, "app"), rg = Text(s, "resourceGroup"), vault = Text(s, "keyVaultUrl");
        var set = tools.Az(["containerapp", "secret", "set", "-n", app, "-g", rg, "--secrets",
            $"{SecretName}=keyvaultref:{vault},identityref:{Text(s, "identity")}"]);
        if (set.Code != 0) return RestoreFailed(First(set), lines);
        lines.Add($"restored: {SecretName} -> keyvaultref {vault}");
        var since = clock.GetUtcNow();
        var (revision, failed) = Restart(app, rg);
        if (failed is not null) return RestoreFailed(failed, lines);
        lines.Add($"restarted: {revision}");
        Settle(app, rg, revision, since, lines);
        var r = Read(outs, shots, options.Value.Signin);
        lines.AddRange(r.Lines);
        if (r.Code != 0)
        {
            var why = r.Lines.LastOrDefault(l => l.StartsWith("error: ", StringComparison.OrdinalIgnoreCase))?["error: ".Length..] ?? $"exited {r.Code}";
            return RestoreFailed($"the read step did not pass again: {why}", lines);
        }
        files.DeleteFile(saved);
        lines.Add("probe: done");
        return 0;
    }

    private static string Text(JsonObject o, string key) => PsJsonReader.Str(o[key]) ?? "";

    private static int RestoreFailed(string why, List<string> lines)
    {
        lines.Add($"probe: restore failed: {why}");
        return 2;
    }

    private static int Skip(string why, List<string> lines)
    {
        lines.Add($"probe: skipped: {why}");
        return 0;
    }

    /// <summary>Restarts the app's latest revision, so it reads the secret again: the revision, or why it could not.</summary>
    private (string revision, string? failed) Restart(string app, string rg)
    {
        var show = tools.Az(["containerapp", "show", "-n", app, "-g", rg, "--query", "properties.latestRevisionName", "-o", "tsv"]);
        var revision = show.Code == 0 ? show.Lines.FirstOrDefault(l => l.Length > 0) ?? "" : "";
        if (revision.Length == 0) return ("", show.Code == 0 ? $"no latest revision for {app}" : $"az failed: {First(show)}");
        var restart = tools.Az(["containerapp", "revision", "restart", "-n", app, "-g", rg, "--revision", revision]);
        return (revision, restart.Code == 0 ? null : $"az failed: {First(restart)}");
    }

    /// <summary>
    /// Waits until every replica of <paramref name="revision"/> was created at or after <paramref name="since"/> and is
    /// running (none at all counts: the next request starts one with the new secret). False after the limit.
    /// </summary>
    private bool Settle(string app, string rg, string revision, DateTimeOffset since, List<string> lines)
    {
        var deadline = since + SettleLimit;
        var old = 0;
        while (true)
        {
            // The containerapp extension warns on stderr, which the output carries after the JSON (J-048).
            var r = tools.Az(["containerapp", "replica", "list", "-n", app, "-g", rg, "--revision", revision, "-o", "json", "--only-show-errors"]);
            if (r.Code != 0) lines.Add($"replicas: az failed: {First(r)}");
            else if (Replicas(r.Out) is not { } replicas) lines.Add($"replicas: unreadable: {First(r)}");
            else
            {
                old = replicas.Count(x => x.Created < since || !PsJsonReader.Is(x.State, "Running"));
                if (old == 0)
                {
                    lines.Add($"settled: {replicas.Count} replica(s) after {(int)(clock.GetUtcNow() - since).TotalSeconds}s");
                    return true;
                }
            }
            if (clock.GetUtcNow() >= deadline) break;
            pause.Sleep(SettleEvery);
        }
        lines.Add($"unsettled: {old} replica(s) from before the restart after {(int)SettleLimit.TotalSeconds}s");
        return false;
    }

    private static List<(DateTimeOffset Created, string? State)>? Replicas(string json)
    {
        try
        {
            return JsonNode.Parse(json) is JsonArray a
                ? [.. a.Select(x => (
                    DateTimeOffset.TryParse(PsJsonReader.Str(x?["properties"]?["createdTime"]), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : DateTimeOffset.MinValue,
                    PsJsonReader.Str(x?["properties"]?["runningState"])))]
                : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The container app in <paramref name="rg"/> whose secrets include <c>appdb-connection</c>, with that secret.</summary>
    private (string app, JsonObject secret)? Find(string rg)
    {
        var list = tools.Az(["containerapp", "list", "-g", rg, "--query", "[].name", "-o", "tsv"]);
        if (list.Code != 0) return null;
        foreach (var app in list.Lines.Where(l => l.Length > 0))
        {
            var secrets = tools.Az(["containerapp", "secret", "list", "-n", app, "-g", rg, "-o", "json"]);
            if (secrets.Code != 0) continue;
            try
            {
                if ((JsonNode.Parse(secrets.Out) as JsonArray)?.OfType<JsonObject>()
                    .FirstOrDefault(o => PsJsonReader.Str(o["name"]) == SecretName) is { } secret) return (app, secret);
            }
            catch (JsonException) { }
        }
        return null;
    }

    /// <summary>The read step on the preview's trace page (deploy step 7b's), signed in when there is a QA user, the password masked.</summary>
    private ToolResult Read(IReadOnlyDictionary<string, string?> outs, string shots, int seconds)
    {
        var user = outs.GetValueOrDefault("qa_user");
        var pw = outs.GetValueOrDefault("qa_password");
        var signedIn = !string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(pw);
        List<string> a = ["--url", PsJsonReader.Str(Preview.Urls(outs)?["frontend"]) ?? ""];
        if (signedIn) a.AddRange(["--user", user!]);
        a.AddRange(["--shots", shots, "--seconds", seconds.ToString(CultureInfo.InvariantCulture), "--read", outs.GetValueOrDefault("trace_page_path") ?? ""]);
        if (TelemetryProof.Named(outs) is { } named) a.AddRange(["--resource", named]);
        files.EnsureDirectory(shots);
        var r = tools.Signin(a, signedIn ? pw! : "");
        return signedIn ? r with { Out = r.Out.Replace(pw!, "***", StringComparison.Ordinal) } : r;
    }

    private static string First(ToolResult r) => r.Lines.FirstOrDefault() ?? $"exited {r.Code}";
}
