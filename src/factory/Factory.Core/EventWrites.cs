using System.Text.Json;

namespace Factory.Core;

/// <summary><c>check telemetry -Writes</c>'s file (contract, "factory commands", spec 29): a JSON array of the writes that publish an event.</summary>
public static class EventWrites
{
    private static readonly string[] Methods = ["POST", "PUT", "PATCH", "DELETE"];

    /// <summary>Null when <paramref name="text"/> is sound, else why it is refused. Every write stays under the front end's <c>/api/</c>.</summary>
    public static string? Refusal(string path, string? text)
    {
        if (text is null) return $"no file {path}";
        var shape = $"{path} is not a JSON array of 1 to 10 writes";
        JsonElement root;
        try { root = JsonDocument.Parse(text).RootElement; }
        catch (JsonException) { return shape; }
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() is < 1 or > 10 || root.EnumerateArray().Any(w => w.ValueKind != JsonValueKind.Object)) return shape;

        var n = 0;
        foreach (var write in root.EnumerateArray())
        {
            n++;
            if (Text(write, "path") is not { } to || !to.StartsWith("/api/", StringComparison.Ordinal) || to.Contains("..", StringComparison.Ordinal))
                return $"{path}'s write {n} needs a path that starts with /api/";
            if (write.TryGetProperty("method", out _) && !Methods.Contains(Text(write, "method")))
                return $"{path}'s write {n} has a method that is not POST, PUT, PATCH or DELETE";
        }
        return null;
    }

    private static string? Text(JsonElement write, string name) =>
        write.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
