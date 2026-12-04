using System.Text.Json;
using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// <c>factory check flags</c>'s rules (contract, "factory commands", spec 28): <c>flags.json</c> is a valid array of flags, each
/// key once, every key read in code is declared and every declared key is read, and each <c>--flag</c> key is declared.
/// </summary>
public static partial class FlagCheck
{
    public const string Manifest = "flags.json";

    /// <summary>What a pass with no manifest prints.</summary>
    public const string NoManifest = "flags: no flags.json, nothing to check";

    /// <summary>The source extensions scanned for flag reads.</summary>
    public static readonly string[] Extensions = [".cs", ".razor", ".ts", ".tsx"];

    /// <summary>The folders never scanned: git, build output and packages.</summary>
    public static readonly string[] SkippedFolders = [".git", "bin", "obj", "node_modules", "dist"];

    /// <summary>Whether a path (from the clone's root) is scanned for flag reads.</summary>
    /// <remarks>
    /// A source file outside <see cref="SkippedFolders"/>, and not a test: a test may read a key made up for it, and a key
    /// only tests read is still unused. A test is under a <c>test</c> or <c>tests</c> folder or a project folder ending in
    /// <c>Tests</c> after a dot (<c>Api.Tests</c>, <c>Api.UnitTests</c>), or named <c>*Tests.cs</c>, <c>*.test.ts(x)</c> or
    /// <c>*.spec.ts(x)</c>.
    /// </remarks>
    public static bool IsScanned(string path)
    {
        var parts = path.Split('/', '\\');
        var name = parts[^1];
        if (!Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase)) return false;
        if (name.EndsWith("Tests.cs", StringComparison.Ordinal) || TestScript().IsMatch(name)) return false;
        return !parts[..^1].Any(d => SkippedFolders.Contains(d, StringComparer.OrdinalIgnoreCase)
            || d.Equals("test", StringComparison.OrdinalIgnoreCase) || d.Equals("tests", StringComparison.OrdinalIgnoreCase)
            || TestProject().IsMatch(d));
    }

    [GeneratedRegex(@"\.(test|spec)\.tsx?$", RegexOptions.IgnoreCase)]
    private static partial Regex TestScript();

    [GeneratedRegex(@"\.\w*Tests$")]
    private static partial Regex TestProject();

    /// <summary>One <c>check failed:</c> line per problem; a missing (null) or unparseable manifest fails once.</summary>
    public static IReadOnlyList<string> Failures(FlagCheckRequest request, string? manifest, IReadOnlyList<FlagSource> sources)
    {
        if (manifest is null) return request.Flags.Count == 0 ? [] : [Failed("does not exist")];
        JsonElement root;
        try { root = JsonDocument.Parse(manifest).RootElement; }
        catch (JsonException e) { return [Failed($"is not valid JSON: {e.Message}")]; }
        if (root.ValueKind != JsonValueKind.Array || root.EnumerateArray().Any(f => f.ValueKind != JsonValueKind.Object))
            return [Failed("is not an array of flags")];

        var failures = new List<string>();
        var keys = new List<string>();
        var n = 0;
        foreach (var flag in root.EnumerateArray())
        {
            n++;
            var key = flag.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            if (string.IsNullOrEmpty(key)) { failures.Add(Failed($"flag {n} has no key")); continue; }
            if (!flag.TryGetProperty("default", out var d) || d.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                failures.Add(Failed($"flag '{key}' has no boolean default"));
            keys.Add(key);
        }
        var declared = new HashSet<string>(keys, StringComparer.Ordinal);
        failures.AddRange(keys.GroupBy(k => k, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => Failed($"has '{g.Key}' more than once")));

        var uses = Uses(sources);
        failures.AddRange(uses.Where(u => !declared.Contains(u.Key)).Select(u => Failed($"has no '{u.Key}', used in {u.Value}")));
        failures.AddRange(declared.Where(k => !uses.ContainsKey(k)).Select(k => Failed($"has '{k}', used nowhere")));
        failures.AddRange(request.Flags.Where(f => !declared.Contains(f)).Distinct().Select(f => Failed($"has no '{f}', which --flag names")));
        return failures;
    }

    /// <summary>Each key read in code, with its first use as <c>path:line</c>, in the order first seen.</summary>
    private static Dictionary<string, string> Uses(IReadOnlyList<FlagSource> sources)
    {
        var uses = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in sources)
        {
            var lines = s.Text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                foreach (Match m in Read().Matches(lines[i]))
                    uses.TryAdd(m.Groups["key"].Value, $"{s.Path}:{i + 1}");
        }
        return uses;
    }

    private static string Failed(string what) => $"check failed: {Manifest} {what}";

    [GeneratedRegex(@"\b(?:GetBooleanValueAsync|GetBooleanValue|getBooleanValue|useBooleanFlagValue|IsEnabledAsync)\(\s*(?<q>[""'])(?<key>[^""'\r\n]+)\k<q>")]
    private static partial Regex Read();
}
