using System.Text.Json.Nodes;

namespace Factory.Core;

public static class Canary
{
    /// <summary>The names of the three inputs in canary.json (contract, "Canary", "Inputs").</summary>
    public const string Infra = "infra", Templates = "templates", Deploy = "deploy";

    private static string Since(JsonObject? canary, string what) =>
        Passes(canary).FirstOrDefault() is { } last ? $"{what} changed since pass #{PsJsonReader.Int(last["n"])}" : "no canary has passed yet";

    /// <summary>Whether the newest pass was run with this group of inputs (contract, "Canary", "Inputs").</summary>
    public static bool Proven(JsonObject? canary, string group, IReadOnlyDictionary<string, string> inputs) =>
        Passes(canary).FirstOrDefault()?["inputs"] is JsonObject was && inputs.TryGetValue(group, out var now) && PsJsonReader.Is(PsJsonReader.Str(was[group]), now);

    /// <summary>Why a job's deploy runs a canary first (contract, "When one runs", case 1), or null when it does not.</summary>
    public static string? BeforeDeploy(JsonObject? canary, IReadOnlyDictionary<string, string> inputs, Func<bool> firstDeploy) =>
        !Proven(canary, Infra, inputs) && firstDeploy() ? $"a new app's first deploy, and {Since(canary, "the templates' infrastructure")}" : null;

    /// <summary>
    /// Why a failed attempt runs a canary (contract, "When one runs", case 2), or null when it is the job's own to fix.
    /// <paramref name="provenCode"/> is the deploy code each job on the board last deployed with.
    /// </summary>
    public static string? AfterFailure(JsonObject? canary, IReadOnlyDictionary<string, string> inputs, IEnumerable<string?> provenCode, Func<bool> usesTemplates)
    {
        if (!Proven(canary, Deploy, inputs) && !provenCode.Any(c => PsJsonReader.Is(c, inputs.GetValueOrDefault(Deploy))))
            return "its deploy failed, and the factory's deploy code changed since a deploy last worked";
        return !Proven(canary, Templates, inputs) && usesTemplates() ? $"its deploy failed, and {Since(canary, "the templates it uses")}" : null;
    }

    /// <summary>Why a canary is due (contract, "Canary", "Why it is due").</summary>
    public static IReadOnlyList<string> Reasons(JsonObject? canary, IReadOnlyDictionary<string, string> inputs) =>
        Proven(canary, Infra, inputs) ? []
        : Passes(canary).FirstOrDefault() is null ? ["no pass on record"] : [Since(canary, "the templates' infrastructure")];

    /// <summary>
    /// Due: deploys on, nothing running, and the templates' infrastructure not proven. The inputs are read only when that could
    /// change the answer.
    /// </summary>
    public static bool Due(JsonObject? canary, Func<IReadOnlyDictionary<string, string>> inputs, bool deploysOn) =>
        deploysOn && !PsJsonReader.Is(PsJsonReader.Str(canary?["status"]), "running") && (canary is null || !Proven(canary, Infra, inputs()));

    /// <summary>The median of the recorded passes' durations in whole minutes, or 15 with fewer than three.</summary>
    public static int TypicalMinutes(JsonObject? canary)
    {
        var minutes = Passes(canary)
            .Select(p => (DateTimeOffset.TryParse(PsJsonReader.Str(p["startedAt"]), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var s),
                          DateTimeOffset.TryParse(PsJsonReader.Str(p["finishedAt"]), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var f), s, f))
            .Where(x => x.Item1 && x.Item2)
            .Select(x => (x.f - x.s).TotalMinutes)
            .Order().ToList();
        if (minutes.Count < 3) return 15;
        var mid = minutes.Count / 2;
        var median = minutes.Count % 2 == 1 ? minutes[mid] : (minutes[mid - 1] + minutes[mid]) / 2;
        return (int)Math.Floor(median);
    }

    private static IEnumerable<JsonObject> Passes(JsonObject? canary) =>
        canary?["passes"] is JsonArray a ? a.OfType<JsonObject>() : [];
}
