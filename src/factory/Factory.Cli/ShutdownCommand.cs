using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>factory shutdown [--yes]</c> (contract, "Deploy"; roadmap spec 34): the emergency stop, with az alone. Lists every
/// preview's and the canary's resource group, and with <c>--yes</c> deletes them and puts the platform to sleep. It
/// touches no board state, so it works while the board is stuck.
/// </summary>
public sealed partial class ShutdownCommand(IToolRunner tools, IDotEnv dotEnv, IPlatform platform) : IStandaloneCommand
{
    public string Name => "shutdown";

    public int Run(IReadOnlyList<string> args, TextReader stdin, TextWriter stdout, TextWriter stderr)
    {
        try
        {
            if (args is not ([] or ["--yes"])) throw new FactoryException("shutdown refused: usage: factory shutdown [--yes]", 2);
            // Named on every call: a deletion must never land in whatever subscription az happens to have selected.
            var subscription = dotEnv.Get("AZURE_SUBSCRIPTION_ID")
                ?? throw new FactoryException("shutdown refused: AZURE_SUBSCRIPTION_ID is not set in .env; run factory previews-env");
            var groups = Groups(subscription);
            foreach (var g in groups) stdout.WriteLine($"preview: {g}");
            if (groups.Count == 0) stdout.WriteLine("preview: none");
            var refused = PlatformLine(stdout);
            if (args.Count == 0)
            {
                stdout.WriteLine("nothing changed; factory shutdown --yes deletes these previews and puts the platform to sleep");
                return refused ? 1 : 0;
            }
            foreach (var g in groups)
            {
                var r = tools.Az(["group", "delete", "--subscription", subscription, "--name", g, "--yes", "--no-wait", "--only-show-errors"]);
                stdout.WriteLine(r.Code == 0 ? $"deleting: {g}" : $"refused: {g}: {FirstLine(r)}");
                refused |= r.Code != 0;
            }
            if (platform.Configured)
                try { stdout.WriteLine(platform.Sleep()); }
                catch (FactoryException e) { stdout.WriteLine(e.Message); refused = true; }
            return refused ? 1 : 0;
        }
        catch (FactoryException e)
        {
            stderr.WriteLine($"factory: {e.Message}");
            return e.ExitCode;
        }
    }

    /// <summary>The platform's line; true when az refused to say.</summary>
    private bool PlatformLine(TextWriter stdout)
    {
        try { stdout.WriteLine(platform.Configured ? $"platform: {platform.Status()}" : "platform: not configured"); return false; }
        catch (FactoryException e) { stdout.WriteLine(e.Message); return true; }
    }

    private List<string> Groups(string subscription)
    {
        var r = tools.Az(["group", "list", "--subscription", subscription, "--query", "[].name", "--output", "json", "--only-show-errors"]);
        if (r.Code != 0) throw new FactoryException($"shutdown refused: az group list failed: {FirstLine(r)}");
        try { return [.. (JsonNode.Parse(r.Out) as JsonArray ?? []).Select(PsJsonReader.Text).Where(n => PreviewGroup().IsMatch(n)).Order(StringComparer.Ordinal)]; }
        catch (JsonException) { throw new FactoryException("shutdown refused: az group list did not answer JSON"); }
    }

    private static string FirstLine(ToolResult r) => r.Lines.FirstOrDefault(l => l.Length > 0) ?? $"exited {r.Code}";

    [GeneratedRegex(@"^rg-.+-j\d{3,7}$", RegexOptions.IgnoreCase)] private static partial Regex PreviewGroup();
}
