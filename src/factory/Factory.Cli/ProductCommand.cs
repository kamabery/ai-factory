using System.Text;
using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>product &lt;I-NNN&gt;</c>: a list epic's features, each with the idea that started it, and the next to start (contract,
/// "Ideas", "A New repo idea" and "Epics"). A repo idea's are read from <c>docs/PRODUCT.md</c> on its target's <c>main</c>;
/// an epic idea's from its <c>epic</c> path there, or its own <c>epic.md</c> while its first feature has not merged.
/// It changes nothing.
/// </summary>
public sealed class ProductCommand(IGitHub github, IFactoryPaths paths, IFileStore files) : ICommand
{
    public string Name => "product";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var idea = session.Board.Idea(args.Arg(1));
        var kind = PsJsonReader.Str(idea.Node["kind"]);
        var isEpic = PsJsonReader.Is(kind, "epic");
        if (!isEpic && !PsJsonReader.Is(kind, "repo")) throw new FactoryException($"product refused: {idea.Id} is not a repo or epic idea");
        var path = isEpic ? PsJsonReader.Text(idea.Node["epic"]) : "docs/PRODUCT.md";
        var res = github.Send(HttpMethod.Get, $"/repos/{idea.Target}/contents/{path}?ref=main");
        string text;
        if (res.Status == 200 && res.Body is JsonObject body)
            text = Encoding.UTF8.GetString(Convert.FromBase64String(PsJsonReader.Text(body["content"]).Replace("\n", "", StringComparison.Ordinal)));
        else if (isEpic && res.Status == 404)
            text = files.ReadText(Path.Combine(paths.Home, "ideas", idea.Id, "epic.md"))
                ?? throw new FactoryException($"product refused: {path} on main: {GitHubErrors.Text(res)}, and {idea.Id} has no epic.md");
        else throw new FactoryException($"product refused: {path} on main: {GitHubErrors.Text(res)}");
        var features = isEpic ? EpicText.Parse(text).Features : ProductText.Parse(text).Features;
        var home = isEpic ? null : ProductText.Parse(text).Home;
        if (features.Count == 0) throw new FactoryException($"product refused: {path} on main has no feature to start");

        var started = (idea.Node["features"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        var list = new JsonArray();
        int? next = null;
        for (var k = 1; k <= features.Count; k++)
        {
            var f = features[k - 1];
            var by = started.FirstOrDefault(s => ProductText.SameHeading(PsJsonReader.Str(s["heading"]), f.Heading)) is { } s ? PsJsonReader.Str(s["idea"]) : null;
            if (by is null) next ??= k;
            list.Add(new JsonObject { ["k"] = k, ["heading"] = f.Heading, ["text"] = f.Text, ["idea"] = by });
        }
        return CommandResult.Ok(new JsonObject { ["features"] = list, ["next"] = next, ["home"] = home }.ToJsonString(IdeaFiles.Compact));
    }
}
