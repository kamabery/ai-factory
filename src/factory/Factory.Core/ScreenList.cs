using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// <c>screens.json</c> (contract, "The SRE stage"): the screens the UI reviewer wants pictures of, in the live preview and
/// in the prototype. An agent writes it, so every path is held to the preview's own origin and the prototype's own folder.
/// </summary>
public static partial class ScreenList
{
    private const string Shape = "not a JSON array of 1 to 12 screens";

    /// <summary>What is wrong with the list, or null. With <paramref name="prototype"/> false the job has none, and no screen needs that side.</summary>
    public static string? Error(string? json, bool prototype = true)
    {
        JsonArray? list;
        try { list = JsonNode.Parse(json ?? "") as JsonArray; }
        catch (JsonException) { return Shape; }
        if (list is null || list.Count is < 1 or > 12) return Shape;
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not JsonObject screen) return $"screen {i + 1} is not an object";
            if (Text(screen["name"]) is not { } name || !Name().IsMatch(name)) return $"screen {i + 1}'s name must be lower-case letters, digits and hyphens, at most 40";
            if (!names.Add(name)) return $"{name}: two screens have this name";
            if ((Screen(screen, prototype) ?? Steps(screen["preview"], "preview") ?? (prototype ? Steps(screen["prototype"], "prototype") : null)) is { } bad) return $"{name}: {bad}";
        }
        return null;
    }

    private static string? Screen(JsonObject screen, bool prototype)
    {
        if (Text((screen["preview"] as JsonObject)?["path"]) is not { } page || !PagePath().IsMatch(page)) return "preview.path must start with /";
        if (prototype && (Text((screen["prototype"] as JsonObject)?["path"]) is not { } file || !FilePath().IsMatch(file) || file.Contains("..", StringComparison.Ordinal)))
            return "prototype.path must be a file in the prototype folder";
        if (screen["theme"] is { } theme && Text(theme) is not ("light" or "dark")) return "theme must be light or dark";
        if (screen["width"] is { } width && !(width is JsonValue w && w.TryGetValue<int>(out var px) && px is >= 320 and <= 2560)) return "width must be 320 to 2560";
        return null;
    }

    private static string? Steps(JsonNode? side, string which)
    {
        if (side!["do"] is not { } steps) return null;
        if (steps is not JsonArray list) return $"{which}.do must be an array";
        for (var i = 0; i < list.Count; i++)
            if (list[i] is not JsonObject s || !(Text(s["click"]) is not null || Text(s["press"]) is not null || (Text(s["fill"]) is not null && Text(s["with"]) is not null)))
                return $"{which} step {i + 1} must be click, fill (with) or press";
        return null;
    }

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,39}\z")] private static partial Regex Name();
    // One leading slash: "//host" and "/\host" are other origins to a browser.
    [GeneratedRegex(@"^/(?![/\\])")] private static partial Regex PagePath();
    [GeneratedRegex(@"^[\w-][\w./-]*(#.*)?\z")] private static partial Regex FilePath();
}
