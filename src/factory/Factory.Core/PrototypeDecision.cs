using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// The brief's or product's <c>- Prototype:</c> line under <c>## Prototype</c> (contract, "Ideas", "A UI idea decides its
/// prototype"; spec 30).
/// </summary>
public static partial class PrototypeDecision
{
    /// <summary><c>yes</c> or <c>no</c>, or null when the document makes no decision.</summary>
    public static string? Of(string? markdown)
    {
        var inSection = false;
        foreach (var line in PsText.Lines(markdown))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal)) { inSection = line.Trim() == "## Prototype"; continue; }
            if (inSection && Line().Match(line) is { Success: true } m) return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    /// <summary>The tool error for a <paramref name="document"/> (<c>brief</c> or <c>product</c>) with no decision, or null.</summary>
    public static string? Error(string? markdown, string document) => Of(markdown) is null
        ? $"the {document} needs '## Prototype' with '- Prototype: yes - <why>' or '- Prototype: no - <why>'"
        : null;

    [GeneratedRegex(@"^\s*-\s*Prototype:\s*(yes|no)\b", RegexOptions.IgnoreCase)] private static partial Regex Line();
}
