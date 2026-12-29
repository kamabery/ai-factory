using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>Reads an evaluation's <c>## Checklist</c> section (contract, "The checklist"): what to change, and why.</summary>
public static partial class ChecklistAdviceText
{
    /// <summary>The recommendations that make sense, and a line on each bullet that does not. A bullet may wrap over several lines.</summary>
    public static (IReadOnlyList<ChecklistAdvice> Advice, IReadOnlyList<string> Skipped) Read(string? evalMd)
    {
        var advice = new List<ChecklistAdvice>();
        var skipped = new List<string>();
        foreach (var bullet in Bullets(SpecText.Section(evalMd, "Checklist") ?? ""))
        {
            if (None().IsMatch(bullet)) continue;
            var why = Why().Match(bullet);
            if (!why.Success)
            {
                skipped.Add($"no reason given: {bullet}");
                continue;
            }
            var m = Change().Match(bullet[..why.Index].Trim());
            if (!m.Success)
            {
                skipped.Add($"not a checklist change: {bullet}");
                continue;
            }
            advice.Add(new(m.Groups["add"].Success ? "add" : m.Groups["reword"].Success ? "reword" : "remove", m.Groups["name"].Value,
                m.Groups["app"].Value == "every app", m.Groups["text"] is { Success: true } t ? t.Value : null, why.Groups[1].Value.Trim()));
        }
        return (advice, skipped);
    }

    private static List<string> Bullets(string section)
    {
        var bullets = new List<string>();
        foreach (var line in PsText.Lines(section))
        {
            if (line.StartsWith("- ", StringComparison.Ordinal)) bullets.Add(line[2..].Trim());
            else if (bullets.Count > 0 && line.Trim().Length > 0) bullets[^1] += " " + line.Trim();
        }
        return bullets;
    }

    [GeneratedRegex(@"^none\.?$", RegexOptions.IgnoreCase)] private static partial Regex None();
    [GeneratedRegex(@"\sWhy:\s*(\S.*)$")] private static partial Regex Why();

    [GeneratedRegex(@"^(?:(?<add>add) `(?<name>[^`]+)` \((?<app>this app|every app)\): (?<text>.+)|(?<reword>reword) `(?<name>[^`]+)`: (?<text>.+)|remove `(?<name>[^`]+)`\.?)$")]
    private static partial Regex Change();
}
