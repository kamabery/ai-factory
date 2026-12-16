using System.Text.Json.Nodes;

namespace Factory.Cli.Abstractions;

/// <summary>
/// Deploy step 7b (spec 26; contract, "Deploy"): the read step loads the preview's trace page, then the preview's
/// Application Insights is polled until a request from it arrives. It proves the Azure wiring, not the spans.
/// </summary>
public interface ITelemetryProof
{
    /// <summary>
    /// Runs the step against a workspace's <paramref name="outputs"/> and the preview's <paramref name="urls"/>;
    /// <paramref name="lines"/> gets the <c>## Telemetry</c> section's lines, the read step's screenshots go to <paramref name="shots"/>.
    /// </summary>
    TelemetryOutcome Prove(IReadOnlyDictionary<string, string?> outputs, JsonObject? urls, string shots, List<string> lines);

    /// <summary>
    /// Proves one integration event (spec 29): the read step, then the writes in <paramref name="writes"/> (a checked JSON file)
    /// under a trace of their own, in which <paramref name="type"/>'s producer and consumer spans must share an event id.
    /// </summary>
    TelemetryOutcome ProveEvent(IReadOnlyDictionary<string, string?> outputs, JsonObject? urls, string shots, string type, string writes, List<string> lines);
}
