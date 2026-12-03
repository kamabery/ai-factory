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
/// <c>factory query telemetry &lt;J-NNN&gt; -File &lt;kql&gt;</c> (spec 27; contract, "factory commands"): one KQL query
/// against the job's Application Insights, the rows printed as a JSON array of objects. Read-only by construction: it
/// only ever posts to the query API, which is why the SRE agent gets it in place of an open <c>az rest</c>.
/// </summary>
public sealed class QueryTelemetryCommand(IHcpClient hcp, IToolRunner tools, IFileStore files, IOptions<FactoryOptions> factory) : ICommand
{
    private const string Api = "https://api.applicationinsights.io";

    public string Name => "query";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var kqlFile = args.Named("File");
        if (!string.Equals(args.Arg(1), "telemetry", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(args.Arg(2)) || kqlFile.Length == 0)
            throw new FactoryException("query refused: usage: factory query telemetry <J-NNN> -File <kql>");
        var kql = files.ReadText(kqlFile) ?? throw new FactoryException($"query telemetry refused: no file {kqlFile}");
        var j = session.Board.Job(args.Arg(2));
        var d = j.Node["deploy"] as JsonObject;
        var wsId = PsJsonReader.Str(d?["workspaceId"]);
        if (!PsJsonReader.Is(PsJsonReader.Str(d?["status"]), "up") || string.IsNullOrEmpty(wsId))
            throw new FactoryException($"query telemetry refused: {j.Id} has no live preview");

        CommandResult? result = null;
        session.Unlocked(() =>
        {
            var appId = hcp.Outputs(wsId, []).GetValueOrDefault("application_insights_app_id");
            if (string.IsNullOrEmpty(appId))
                throw new FactoryException($"query telemetry refused: {j.Id}'s workspace has no application_insights_app_id");
            var body = Path.Combine(factory.Value.TempPath, $"tmp{Guid.NewGuid():N}.tmp");
            files.EnsureDirectory(factory.Value.TempPath);
            // Through a file (@path): az on Windows is a .cmd, and cmd strips the quotes of inline JSON.
            files.WriteAtomic(body, new UTF8Encoding(false).GetBytes(new JsonObject { ["query"] = kql }.ToJsonString()));
            try
            {
                var r = tools.Az(["rest", "--method", "post", "--resource", Api, "--url", $"{Api}/v1/apps/{appId}/query", "--body", $"@{body}"]);
                result = r.Code == 0 && Rows(r.Out) is { } rows
                    ? new CommandResult(0, [rows.ToJsonString(new JsonSerializerOptions { WriteIndented = true })], [])
                    : new CommandResult(1, [$"query failed: {r.Lines.FirstOrDefault() ?? $"exited {r.Code}"}"], []);
            }
            finally { files.DeleteFile(body); }
        });
        return result!;
    }

    /// <summary>The query API's first table as an array of objects keyed by column; null for an answer that is not its JSON.</summary>
    private static JsonArray? Rows(string json)
    {
        try
        {
            if (JsonNode.Parse(json)?["tables"]?[0] is not JsonObject table || table["rows"] is not JsonArray rows) return null;
            var cols = (table["columns"] as JsonArray ?? []).Select(c => PsJsonReader.Text(c?["name"])).ToList();
            return [.. rows.OfType<JsonArray>().Select(row =>
            {
                var o = new JsonObject();
                for (var i = 0; i < cols.Count && i < row.Count; i++) o[cols[i]] = row[i]?.DeepClone();
                return (JsonNode)o;
            })];
        }
        catch (JsonException) { return null; }
    }
}
