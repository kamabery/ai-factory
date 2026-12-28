using System.Text.Json.Nodes;

namespace Factory.Server;

/// <summary>
/// Contract, "Idea sessions (dashboard)", "The phase": brief, prototype, scaffold, specs or build, from session.json and the
/// board. <c>prototype</c> is the prototype's file count while one waits (<see cref="Prototypes.Waiting"/>), else null.
/// </summary>
public static class SessionPhase
{
    public static JsonObject Of(JsonObject session, IEnumerable<JsonObject> jobs, int? prototype = null)
    {
        var board = jobs.ToList();
        JsonObject? Job(string? id) => id is null ? null : board.FirstOrDefault(j => BoardFile.Str(j, "id") == id);

        // A New repo session (spec 22): grill → scaffold → review → merged; it writes no specs.
        if (BoardFile.Str(session, "kind") == "repo")
        {
            if (BoardFile.Str(session, "idea") is null) return new() { ["name"] = "grill" };
            if (prototype is { } n) return Prototype(n);
            if (Job(BoardFile.Str(session, "bootstrap")) is not { } j || BoardFile.Str(j, "stage") == "done") return new() { ["name"] = "merged" };
            return new()
            {
                ["name"] = BoardFile.Str(j, "stage") == "ready" ? "review" : "scaffold",
                ["job"] = BoardFile.Str(j, "id"), ["stage"] = BoardFile.Str(j, "stage"), ["pr"] = j["pr"]?.DeepClone(),
            };
        }
        if (BoardFile.Str(session, "idea") is null) return new() { ["name"] = "brief" };
        // Spec 30: the prototype comes before the scaffold, which builds meanwhile.
        if (prototype is { } files) return Prototype(files);
        // A bootstrap purged off the board was done or discarded: either way the scaffold is behind the session.
        if (Job(BoardFile.Str(session, "bootstrap")) is { } boot && BoardFile.Str(boot, "stage") != "done")
            return new() { ["name"] = "scaffold", ["job"] = BoardFile.Str(boot, "id"), ["stage"] = BoardFile.Str(boot, "stage"), ["pr"] = boot["pr"]?.DeepClone() };

        var specs = (session["specs"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        // Not yet is not decided (spec 40, U1): its job waits in backlog, and the conversation is still open.
        var undecided = specs.Count(s => BoardFile.Str(s, "decision") is null or ""
            || BoardFile.Str(s, "decision") == "backlog" && BoardFile.Str(Job(BoardFile.Str(s, "job")), "stage") == "backlog");
        if (specs.Count == 0 || undecided > 0) return Specs(undecided);
        var built = specs.Select(s => Job(BoardFile.Str(s, "job"))).OfType<JsonObject>().ToList();
        if (built.Count == 0) return Specs(undecided);
        return new()
        {
            ["name"] = "build",
            ["jobs"] = new JsonArray([.. built.Select(j => (JsonNode)new JsonObject
            {
                ["id"] = BoardFile.Str(j, "id"), ["title"] = BoardFile.Str(j, "title"), ["stage"] = BoardFile.Str(j, "stage"),
                ["pr"] = j["pr"]?.DeepClone(), ["deploy"] = j["deploy"]?.DeepClone(),
            })]),
        };
    }

    private static JsonObject Specs(int undecided) => new() { ["name"] = "specs", ["undecided"] = undecided };

    private static JsonObject Prototype(int files) => new() { ["name"] = "prototype", ["files"] = files };
}
