using System.Text.Json;

namespace Factory.Runner;

/// <summary>claude's <c>rate_limit_event</c> output line (contract, "Runner"): only a <c>rejected</c> one stopped the run.</summary>
public static class RateLimitEvent
{
    /// <summary>When the limit that rejected the run resets, or null for any other line.</summary>
    public static DateTimeOffset? ResetsAt(string line)
    {
        if (!line.Contains("\"rate_limit_event\"", StringComparison.Ordinal)) return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "rate_limit_event"
                && root.TryGetProperty("rate_limit_info", out var info) && info.ValueKind == JsonValueKind.Object
                && info.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String && status.GetString() == "rejected"
                && info.TryGetProperty("resetsAt", out var at) && at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out var seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : null;
        }
        catch (Exception e) when (e is JsonException or ArgumentOutOfRangeException) { return null; }
    }
}
