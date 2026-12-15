using System.Text;
using System.Text.Json.Nodes;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// A list epic's document (contract, "Ideas"): a repo idea's <c>docs/PRODUCT.md</c> on its target's <c>main</c>; an epic
/// idea's <c>epic</c> path there, or its own <c>epic.md</c> while its first feature has not merged. Either way with the
/// human's changes applied ("Changing a feature").
/// </summary>
internal static class EpicDocument
{
    public static bool IsEpic(Idea idea) => PsJsonReader.Is(PsJsonReader.Str(idea.Node["kind"]), "epic");

    public static bool IsList(Idea idea) => IsEpic(idea) || PsJsonReader.Is(PsJsonReader.Str(idea.Node["kind"]), "repo");

    public static string PathOf(Idea idea) => IsEpic(idea) ? PsJsonReader.Text(idea.Node["epic"]) : "docs/PRODUCT.md";

    public static string Read(string command, IGitHub github, IFactoryPaths paths, IFileStore files, Idea idea)
    {
        if (!IsList(idea)) throw new FactoryException($"{command} refused: {idea.Id} is not a repo or epic idea");
        var path = PathOf(idea);
        var res = github.Send(HttpMethod.Get, $"/repos/{idea.Target}/contents/{path}?ref=main");
        string text;
        if (res.Status == 200 && res.Body is JsonObject body)
            text = Encoding.UTF8.GetString(Convert.FromBase64String(PsJsonReader.Text(body["content"]).Replace("\n", "", StringComparison.Ordinal)));
        else if (IsEpic(idea) && res.Status == 404)
            text = files.ReadText(Path.Combine(paths.Home, "ideas", idea.Id, "epic.md"))
                ?? throw new FactoryException($"{command} refused: {path} on main: {GitHubErrors.Text(res)}, and {idea.Id} has no epic.md");
        else throw new FactoryException($"{command} refused: {path} on main: {GitHubErrors.Text(res)}");
        return FeatureEdits.Apply(text, idea.Node["edits"] as JsonArray);
    }

    /// <summary>The idea that started the feature with this heading, or null.</summary>
    public static string? StartedBy(Idea idea, string heading) =>
        (idea.Node["features"] as JsonArray ?? []).OfType<JsonObject>()
            .FirstOrDefault(s => ProductText.SameHeading(PsJsonReader.Str(s["heading"]), heading)) is { } s ? PsJsonReader.Str(s["idea"]) : null;
}
