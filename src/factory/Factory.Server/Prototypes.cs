using System.Text.Json.Nodes;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Server;

/// <summary>
/// An idea's prototype (spec 30): whether a session waits on one (contract, "The phase"), and its files, served for the
/// session's sandboxed frame (contract, "Dashboard API").
/// </summary>
public sealed class Prototypes(IFactoryPaths paths, IFileStore files, BoardFile board)
{
    /// <summary>The policy every prototype file carries: scripts run in an opaque origin, and nothing leaves the dashboard.</summary>
    public const string Policy = "sandbox allow-scripts; default-src 'self' 'unsafe-inline' data:";

    private string Dir(string idea) => Path.Combine(paths.Home, "ideas", idea, "prototype");

    /// <summary>
    /// The file count while the session's idea has a brief or product saying <c>- Prototype: yes</c> and the board has
    /// not approved its prototype; null otherwise.
    /// </summary>
    public int? Waiting(JsonObject session, IEnumerable<JsonObject>? ideas = null)
    {
        if (BoardFile.Str(session, "idea") is not { } id) return null;
        var idea = (ideas ?? board.Ideas()).FirstOrDefault(i => BoardFile.Str(i, "id") == id);
        if (BoardFile.Str(idea, "prototype") == "approved") return null;
        var document = files.ReadText(Path.Combine(paths.Home, "ideas", id, "brief.md")) ?? files.ReadText(Path.Combine(paths.Home, "ideas", id, "product.md"));
        return PrototypeDecision.Of(document) == "yes" ? files.Files(Dir(id)).Count : null;
    }

    /// <summary>GET /api/ideas/&lt;I&gt;/prototype/&lt;path&gt;: a file of the kinds write_prototype writes, with <see cref="Policy"/>.</summary>
    public Reply Serve(string idea, string rest)
    {
        if (PrototypeUpload.Segments(rest) is not { } parts || PrototypeUpload.Error([(rest, "")]) is not null) return Reply.BadPath();
        return Reply.File(Path.Combine([Dir(idea), .. parts])) with { Headers = new Dictionary<string, string> { ["Content-Security-Policy"] = Policy } };
    }
}
