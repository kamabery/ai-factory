namespace Factory.Core;

/// <summary>What is still open when the passes run out (contract, "Passes"): each CHANGES file's findings, then the builder's own list.</summary>
public static class OpenItems
{
    /// <summary>The flag's <c>why</c>, in markdown; null when no file says anything.</summary>
    public static string? Why(IEnumerable<(string Who, string? Text)> asked, string? buildMd)
    {
        var open = asked.Select(a => (a.Who, Text: SpecText.Section(a.Text, "Findings") ?? AfterFirstLine(a.Text)))
            .Where(a => a.Text.Length > 0).Select(a => $"**{a.Who}**\n\n{a.Text}").ToList();
        var parts = new List<string>();
        if (open.Count > 0) parts.Add($"## Still open\n\n{string.Join("\n\n", open)}");
        if (SpecText.Section(buildMd, "Intent") is { } intent) parts.Add($"## What the builder tried\n\n{intent}");
        return parts.Count == 0 ? null : string.Join("\n\n", parts);
    }

    private static string AfterFirstLine(string? text)
    {
        var lines = (text ?? "").Replace("\r", "").Split('\n', 2);
        return lines.Length < 2 ? "" : lines[1].Trim();
    }
}
