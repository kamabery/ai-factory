using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>edit-feature &lt;I-NNN&gt; -Feature &lt;heading&gt; (-File &lt;path&gt; | -Delete)</c>: changes or deletes a feature of a drafting list
/// epic that nothing has started. The change is recorded on the idea; the next feature's PR carries it to the target
/// (contract, "Ideas", "Changing a feature", spec 32).
/// </summary>
public sealed class EditFeatureCommand(IGitHub github, IFactoryPaths paths, IFileStore files, TimeProvider clock) : ICommand
{
    public string Name => "edit-feature";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var heading = args.Named("Feature").Trim();
        var file = args.Named("File");
        var delete = args.Has("Delete");
        if (heading.Length == 0 || delete == file.Length > 0) throw new FactoryException("usage: edit-feature <I-NNN> -Feature <heading> (-File <path> | -Delete)");
        var idea = session.Board.Idea(args.Arg(1));
        if (EpicDocument.IsList(idea) && !PsJsonReader.Is(idea.Status, "drafting")) throw Refuse($"{idea.Id} is {idea.Status}, not drafting");
        var features = ProductText.Parse(EpicDocument.Read(Name, github, paths, files, idea)).Features;
        var now = features.FirstOrDefault(f => ProductText.SameHeading(f.Heading, heading)) ?? throw Refuse($"{idea.Id} has no feature '{heading}'");
        if (EpicDocument.StartedBy(idea, heading) is { } by) throw Refuse($"'{now.Heading}' of {idea.Id} already has {by}; change its session or specs instead");
        if (delete && features.Count == 1) throw Refuse($"'{now.Heading}' is the only feature of {idea.Id}; dismiss the epic instead");
        var next = delete ? null : Section(file);
        if (next is not null && features.Any(f => f != now && ProductText.SameHeading(f.Heading, next.Heading)))
            throw Refuse($"{idea.Id} already has a feature '{next.Heading}'");

        if (idea.Node["edits"] is not JsonArray edits) idea.Node["edits"] = edits = [];
        edits.Add(FeatureEdits.Edit(now, next));
        session.Save();
        session.AddEvent(Events.Create(clock.GetUtcNow(), ("idea", idea.Id), ("kind", "note"), ("detail", $"feature '{now.Heading}' {(delete ? "deleted" : "changed")}")));
        return CommandResult.Ok();
    }

    private ProductFeature Section(string file)
    {
        var text = files.ReadText(file) ?? throw Refuse($"no file {file}");
        return FeatureEdits.Section(text) ?? throw Refuse("a feature is one ### heading and its text, with no other ## or ### heading");
    }

    private static FactoryException Refuse(string why) => new($"edit-feature refused: {why}");
}
