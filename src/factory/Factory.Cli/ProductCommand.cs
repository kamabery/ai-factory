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
/// Both with the human's changes applied ("Changing a feature"). It changes nothing.
/// </summary>
public sealed class ProductCommand(IGitHub github, IFactoryPaths paths, IFileStore files) : ICommand
{
    public string Name => "product";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var idea = session.Board.Idea(args.Arg(1));
        var isEpic = EpicDocument.IsEpic(idea);
        var text = EpicDocument.Read(Name, github, paths, files, idea);
        var features = isEpic ? EpicText.Parse(text).Features : ProductText.Parse(text).Features;
        var home = isEpic ? null : ProductText.Parse(text).Home;
        if (features.Count == 0) throw new FactoryException($"product refused: {EpicDocument.PathOf(idea)} on main has no feature to start");

        var list = new JsonArray();
        int? next = null;
        for (var k = 1; k <= features.Count; k++)
        {
            var f = features[k - 1];
            var by = EpicDocument.StartedBy(idea, f.Heading);
            if (by is null) next ??= k;
            list.Add(new JsonObject { ["k"] = k, ["heading"] = f.Heading, ["text"] = f.Text, ["idea"] = by });
        }
        return CommandResult.Ok(new JsonObject { ["features"] = list, ["next"] = next, ["home"] = home }.ToJsonString(IdeaFiles.Compact));
    }
}
