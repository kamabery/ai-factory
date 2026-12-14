using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>Reads and checks an epic document, <c>factory/templates/epic.md</c> (contract, "Ideas", "Epics", spec 32).</summary>
public static partial class EpicText
{
    public const int MinFeatures = 2;

    public static Epic Parse(string? text)
    {
        var name = PsText.Lines(text).Select(l => Title().Match(l)).FirstOrDefault(m => m.Success)?.Groups[1].Value;
        return new Epic(name, ProductText.Parse(text).Features);
    }

    /// <summary>Why an epic document is refused, or null.</summary>
    public static string? Error(string? text)
    {
        var e = Parse(text);
        if (e.Name is null) return "epic refused: the first line must be '# Epic: <name>'";
        if (e.Features.Count is < MinFeatures or > ProductText.MaxFeatures)
            return $"epic refused: list {MinFeatures} to {ProductText.MaxFeatures} features, each a ### heading under ## Features (it has {e.Features.Count})";
        for (var i = 0; i < e.Features.Count; i++)
            if (e.Features.Take(i).Any(f => ProductText.SameHeading(f.Heading, e.Features[i].Heading)))
                return $"epic refused: feature '{e.Features[i].Heading.Trim()}' is listed twice";
        return null;
    }

    /// <summary>Where an epic named <paramref name="name"/> lives on its target: <c>docs/epics/&lt;slug&gt;.md</c>.</summary>
    public static string PathFor(string name) => $"docs/epics/{NotSlug().Replace(name.ToLowerInvariant(), "-").Trim('-')}.md";

    [GeneratedRegex(@"^#\s+Epic:\s*(.+?)\s*$", RegexOptions.IgnoreCase)] private static partial Regex Title();
    [GeneratedRegex("[^a-z0-9]+")] private static partial Regex NotSlug();
}
