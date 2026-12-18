using System.Text.Json.Nodes;

namespace Factory.Core;

/// <summary>
/// Which approved prototype an idea's spec set must build to (contract, "Ideas", "The <c>- Design:</c> line"; spec 30):
/// the idea's own, or, for a feature of a list epic, the epic's until a feature of it has merged a spec built to it.
/// </summary>
public static class DesignRule
{
    /// <summary>The idea whose prototype a spec must cite with <c>- Design: prototype I-NNN</c>, or null.</summary>
    /// <param name="jobSpec">A job's spec.md text, or null.</param>
    public static string? Required(JsonObject board, string ideaId, Func<string, string?> jobSpec)
    {
        var ideas = (board["ideas"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        JsonObject? Find(string? id) => id is null ? null : ideas.FirstOrDefault(i => PsJsonReader.Str(i["id"]) == id);
        static bool Approved(JsonObject? i) => PsJsonReader.Str(i?["prototype"]) == "approved";

        var idea = Find(ideaId);
        if (idea is null) return null;
        if (Approved(idea)) return ideaId;
        if (Find(PsJsonReader.Str(idea["from"])) is not { } epic || !Approved(epic)) return null;
        var epicId = PsJsonReader.Str(epic["id"])!;
        var done = (board["jobs"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(j => PsJsonReader.Str(j["stage"]) == "done").Select(j => PsJsonReader.Str(j["id"])).ToHashSet();
        var merged = ideas.Where(i => PsJsonReader.Str(i["from"]) == epicId)
            .SelectMany(i => (i["jobs"] as JsonArray ?? []).Select(j => PsJsonReader.Str(j)))
            .Where(j => j is not null && done.Contains(j))
            .Any(j => SpecText.DesignPrototype(SpecText.DesignLine(PsText.Lines(jobSpec(j!)))) == epicId);
        return merged ? null : epicId;
    }
}
