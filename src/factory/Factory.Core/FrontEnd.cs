using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// Which files of a diff a person could see on a screen (contract, "Agents with nothing to look at"). When in doubt a file is
/// one: a review of nothing costs seconds, a UI change nobody reviewed costs a rework.
/// </summary>
public static partial class FrontEnd
{
    private static readonly string[] Endings =
    [
        ".html", ".htm", ".cshtml", ".razor", ".xaml", ".vue", ".svelte", ".css", ".scss", ".sass", ".less",
        ".razor.cs", ".cshtml.cs", ".xaml.cs",
        ".svg", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".ico", ".ttf", ".otf", ".woff", ".woff2", ".webmanifest",
    ];

    public static bool Has(string path) =>
        path.Equals("docs/DESIGN.md", StringComparison.OrdinalIgnoreCase)
        || Endings.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase))
        || (Script().IsMatch(path) && !TestOrConfig().IsMatch(path))
        || (UiCSharp().IsMatch(path) && !NotUiCSharp().IsMatch(path));

    [GeneratedRegex(@"\.[cm]?[jt]sx?$", RegexOptions.IgnoreCase)] private static partial Regex Script();

    [GeneratedRegex(@"\.(test|spec|config)\.\w+$|(^|/)\.[^/]*rc\.\w+$|(^|/)(tests?|__tests__|e2e)/", RegexOptions.IgnoreCase)] private static partial Regex TestOrConfig();

    /// <summary>C# in a front-end folder: the Blazor template's view models and stores (<c>src/ui/blazor</c>).</summary>
    [GeneratedRegex(@"(^|/)ui/.*\.cs$", RegexOptions.IgnoreCase)] private static partial Regex UiCSharp();

    /// <summary>Its tests, and the API client any change to the API regenerates.</summary>
    [GeneratedRegex(@"\.(generated|g)\.cs$|Tests?\.cs$|(^|/)([^/]*\.)?tests?/", RegexOptions.IgnoreCase)] private static partial Regex NotUiCSharp();
}
