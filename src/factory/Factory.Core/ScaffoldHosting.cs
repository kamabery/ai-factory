using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// The scaffold's <c>hosting</c> option (contract, "Targets"): the template sets it in <c>IaC/envs/&lt;env&gt;.tfvars</c>, not
/// through a <c>dotnet new</c> option, so <c>factory scaffold-hosting</c> writes the lines.
/// </summary>
public static partial class ScaffoldHosting
{
    public const string ContainerApps = "containerapps";
    public const string AppServiceFree = "appservice-free";

    /// <summary>The <c>hosting</c> values, the default first.</summary>
    public static readonly IReadOnlyList<string> Values = [ContainerApps, AppServiceFree];

    /// <summary>The one region with App Service F1 quota in the factory's subscription (template spec B's spike).</summary>
    public const string Location = "westus2";

    public const string Comment = "# App Service F1 (factory scaffold-hosting): F1 quota is zero in centralus, eastus and eastus2.";

    /// <summary>
    /// The tfvars text with <c>hosting = "appservice-free"</c> and <c>location = "westus2"</c>: each line setting either is
    /// replaced, and a missing one is added at the end (hosting after <see cref="Comment"/>). Keeps the text's line endings.
    /// </summary>
    public static string Rewrite(string text)
    {
        var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split(nl).ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var (hasHosting, hasLocation) = (false, false);
        for (var i = 0; i < lines.Count; i++)
        {
            if (HostingLine().IsMatch(lines[i])) { lines[i] = $"hosting = \"{AppServiceFree}\""; hasHosting = true; }
            else if (LocationLine().IsMatch(lines[i])) { lines[i] = $"location = \"{Location}\""; hasLocation = true; }
        }
        if (!hasLocation) lines.Add($"location = \"{Location}\"");
        if (!hasHosting) lines.AddRange([Comment, $"hosting = \"{AppServiceFree}\""]);
        return string.Join(nl, lines) + nl;
    }

    [GeneratedRegex(@"^\s*hosting\s*=")] private static partial Regex HostingLine();
    [GeneratedRegex(@"^\s*location\s*=")] private static partial Regex LocationLine();
}
