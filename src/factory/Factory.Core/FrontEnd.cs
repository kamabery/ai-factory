using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// Which files of a diff a person could see on a screen (contract, "Nothing to look at"). When in doubt a file is
/// one: a review of nothing costs seconds, a UI change nobody reviewed costs a rework.
/// </summary>
public static partial class FrontEnd
{
    private static readonly string[] Endings =
    [
        ".html", ".htm", ".cshtml", ".razor", ".xaml", ".axaml", ".vue", ".svelte", ".astro", ".mdx", ".resx", ".css", ".scss", ".sass", ".less",
        ".razor.cs", ".cshtml.cs", ".xaml.cs",
        ".svg", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".ico", ".ttf", ".otf", ".woff", ".woff2", ".webmanifest",
    ];

    public static bool Has(string path) =>
        path.Equals("docs/DESIGN.md", StringComparison.OrdinalIgnoreCase)
        || Endings.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase))
        || Words().IsMatch(path)
        || (Script().IsMatch(path) && !TestOrConfig().IsMatch(path))
        || (UiCSharp().IsMatch(path) && !NotUiCSharp().IsMatch(path));

    [GeneratedRegex(@"\.[cm]?[jt]sx?$", RegexOptions.IgnoreCase)] private static partial Regex Script();

    /// <summary>Locale files, MAUI's Android resources, and the configuration that holds the colours.</summary>
    [GeneratedRegex(@"(^|/)(locales?|i18n|translations)/.*\.json$|(^|/)Resources/.*\.xml$|(^|/)(tailwind|theme)\.config\.\w+$", RegexOptions.IgnoreCase)] private static partial Regex Words();

    /// <summary>A test folder counts only at the repo's root: deeper, <c>tests</c> can be a page's route.</summary>
    [GeneratedRegex(@"\.(test|spec|config)\.\w+$|(^|/)\.[^/]*rc\.\w+$|^(tests?|e2e)/|(^|/)__tests__/", RegexOptions.IgnoreCase)] private static partial Regex TestOrConfig();

    /// <summary>C# in a front-end folder: the Blazor template's view models and stores (<c>src/ui/blazor</c>).</summary>
    [GeneratedRegex(@"(^|/)ui/.*\.cs$", RegexOptions.IgnoreCase)] private static partial Regex UiCSharp();

    /// <summary>Its tests, and the API client any change to the API regenerates.</summary>
    [GeneratedRegex(@"\.(generated|g)\.cs$|(?-i:Tests?)\.cs$|^tests?/|\.tests?/", RegexOptions.IgnoreCase)] private static partial Regex NotUiCSharp();
}
