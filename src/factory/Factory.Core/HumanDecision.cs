using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// Something only the human can decide (contract, "A decision for the human"; spec 43): the question, and the three
/// sections they need to answer it.
/// </summary>
public sealed partial record HumanDecision(string Question, string Text)
{
    private const string Shape = "a decision for the human has '## Decision needed' (one question), '## Options' (at least two bullets) and '## Recommendation'";

    /// <summary>Reads the three sections; throws, exit 2, naming what is missing.</summary>
    public static HumanDecision Read(string? text, string file)
    {
        string Need(string heading) => SpecText.Section(text, heading) ?? throw Refused($"{file} has no '## {heading}'");
        var needed = Need("Decision needed");
        var question = needed.Split('\n')[0].Trim();
        if (!question.EndsWith('?')) throw Refused($"{file}'s '## Decision needed' must start with one question, ending in '?'");
        var options = Need("Options");
        if (Bullet().Count(options) < 2) throw Refused($"{file}'s '## Options' needs at least two bullets");
        return new(question, $"## Decision needed\n{needed}\n\n## Options\n{options}\n\n## Recommendation\n{Need("Recommendation")}");
    }

    private static FactoryException Refused(string why) => new($"{why}: {Shape}", 2);

    [GeneratedRegex(@"^(?:[-*]|\d+\.)\s+\S", RegexOptions.Multiline)] private static partial Regex Bullet();
}
