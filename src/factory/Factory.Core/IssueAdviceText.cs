using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>Reads an evaluation's <c>## Issues</c> section (contract, "Issues", "From an evaluation").</summary>
public static partial class IssueAdviceText
{
    /// <summary>What the job met, and a line on each bullet that does not say enough. A bullet, and each of its parts, may wrap.</summary>
    public static (IReadOnlyList<IssueAdvice> Advice, IReadOnlyList<string> Skipped) Read(string? evalMd)
    {
        var advice = new List<IssueAdvice>();
        var skipped = new List<string>();
        foreach (var (head, parts) in Bullets(SpecText.Section(evalMd, "Issues") ?? ""))
        {
            if (None().IsMatch(head)) continue;
            string? Part(string name) => parts.GetValueOrDefault(name) is { Length: > 0 } v ? v : null;
            var serious = Part("Serious") is { } s && !No().IsMatch(s) ? s : null;
            if (Match().Match(head) is { Success: true } same)
            {
                advice.Add(new(same.Groups[2].Value, Id: same.Groups[1].Value.ToUpperInvariant(), Serious: serious));
                continue;
            }
            if (New().Match(head) is not { Success: true } m)
            {
                skipped.Add($"neither an issue nor a new one: {head}");
                continue;
            }
            var missing = new[] { "What", "Cause", "Belongs", "Here" }.Where(n => Part(n) is null).ToList();
            if (missing.Count > 0) skipped.Add($"no {string.Join(", ", missing)}: {head}");
            else advice.Add(new(Part("Here")!, Kind: m.Groups[1].Value, Title: m.Groups[2].Value, What: Part("What"), Cause: Part("Cause"), Belongs: Part("Belongs"), Serious: serious));
        }
        return (advice, skipped);
    }

    private static List<(string Head, Dictionary<string, string> Parts)> Bullets(string section)
    {
        var bullets = new List<(string Head, Dictionary<string, string> Parts)>();
        string? part = null;
        foreach (var line in PsText.Lines(section))
        {
            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                bullets.Add((line[2..].Trim(), new(StringComparer.Ordinal)));
                part = null;
            }
            else if (bullets.Count == 0 || line.Trim().Length == 0) { }
            else if (PartLine().Match(line) is { Success: true } p) bullets[^1].Parts[part = p.Groups[1].Value] = p.Groups[2].Value.Trim();
            else if (part is not null) bullets[^1].Parts[part] += " " + line.Trim();
            else bullets[^1] = (bullets[^1].Head + " " + line.Trim(), bullets[^1].Parts);
        }
        return bullets;
    }

    [GeneratedRegex(@"^none\.?$", RegexOptions.IgnoreCase)] private static partial Regex None();
    [GeneratedRegex(@"^(not serious\b|(no|none|n/a)\s*([.,;:(–—-]|$))", RegexOptions.IgnoreCase)] private static partial Regex No();
    [GeneratedRegex(@"^(ISS-\d+):\s*(\S.*)$", RegexOptions.IgnoreCase)] private static partial Regex Match();
    [GeneratedRegex(@"^new (template|factory|outside):\s*(\S.*)$")] private static partial Regex New();
    [GeneratedRegex(@"^\s+- (What|Cause|Belongs|Here|Serious):\s*(.*)$")] private static partial Regex PartLine();
}
