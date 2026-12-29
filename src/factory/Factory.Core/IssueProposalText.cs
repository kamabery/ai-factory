using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>Reads the issue-fixer's <c>proposal.md</c>.</summary>
public static partial class IssueProposalText
{
    /// <summary>The proposal; refuses one without its heading, or a fix that does not say the cause, where it belongs or what changes.</summary>
    public static IssueProposal Read(string? md)
    {
        var lines = PsText.Lines(md ?? "");
        var head = Head().Match(lines.FirstOrDefault(l => l.Trim().Length > 0) ?? "");
        if (!head.Success) throw new FactoryException("issue refused: proposal.md does not start with '# Fix: ' or '# Ask: '");
        var title = head.Groups[2].Value.Trim();
        if (head.Groups[1].Value == "Ask")
        {
            var body = string.Join("\n", lines.SkipWhile(l => !Head().IsMatch(l)).Skip(1)).Trim();
            return new("", [], "", Ask: body.Length == 0 ? title : $"{title}\n{body}");
        }
        var parts = lines.TakeWhile(l => !l.StartsWith("## ", StringComparison.Ordinal)).Select(l => Part().Match(l)).Where(m => m.Success)
            .DistinctBy(m => m.Groups[1].Value).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Trim());
        var changes = PsText.Lines(SpecText.Section(md, "Changes") ?? "").Where(l => l.StartsWith("- ", StringComparison.Ordinal)).Select(l => l[2..].Trim()).ToList();
        string Need(string name) => parts.GetValueOrDefault(name) is { Length: > 0 } v ? v : throw new FactoryException($"issue refused: proposal.md has no '- {name}: ' line");
        if (changes.Count == 0) throw new FactoryException("issue refused: proposal.md lists nothing under '## Changes'");
        return new(title, changes, Need("Size"), Need("Cause"), Need("Belongs"),
            JobId().Match(parts.GetValueOrDefault("From") ?? "") is { Success: true } from ? from.Value : null,
            parts.GetValueOrDefault("Templates"), parts.GetValueOrDefault("Kind"), parts.GetValueOrDefault("Person"));
    }

    [GeneratedRegex(@"^# (Fix|Ask):\s*(\S.*)$")] private static partial Regex Head();
    [GeneratedRegex(@"^- (Cause|Belongs|From|Templates|Kind|Person|Size):\s*(\S.*)$")] private static partial Regex Part();
    [GeneratedRegex(@"J-\d+")] private static partial Regex JobId();
}
