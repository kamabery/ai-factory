namespace Factory.Core;

/// <summary>
/// Whether a gate line starts containers (contract, "Gate", "Docker"): a <c>dotnet test</c> that covers a
/// <c>*.apphost.tests</c> project, or one that references Testcontainers. Read from the repo, never declared.
/// </summary>
public static class DockerNeed
{
    /// <summary>
    /// The project that needs Docker, or null. <paramref name="repo"/> holds the repo's project and solution files, by
    /// repo-relative path with <c>/</c> separators, and their text.
    /// </summary>
    public static string? Project(string line, IReadOnlyDictionary<string, string> repo)
    {
        var args = GateLine.Split(line);
        if (args.Count < 2 || !Same(args[0], "dotnet") || !Same(args[1], "test")) return null;
        var named = args.Skip(2).Where(a => !a.StartsWith('-')).Select(Normal).FirstOrDefault(a => a.Length == 0 || repo.Keys.Any(k => Same(k, a) || Under(k, a)));
        var filter = args.SkipWhile(a => !a.StartsWith("--filter", StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return Covered(named ?? "", repo).FirstOrDefault(p => StartsContainers(p, repo[p], string.Join(' ', filter)));
    }

    /// <summary>The projects a path covers: itself, what a solution lists, or what a folder's own solution lists, else all below it.</summary>
    private static IEnumerable<string> Covered(string path, IReadOnlyDictionary<string, string> repo)
    {
        var projects = repo.Keys.Where(IsProject).Order(StringComparer.Ordinal);
        if (repo.Keys.FirstOrDefault(k => Same(k, path)) is { } file)
            return IsProject(file) ? [file] : projects.Where(p => Lists(repo[file], p));
        var solutions = repo.Keys.Where(k => !IsProject(k) && !k.EndsWith(".slnf", StringComparison.OrdinalIgnoreCase) && Same(Folder(k), path)).ToList();
        return solutions.Count > 0 ? projects.Where(p => solutions.Any(s => Lists(repo[s], p))) : projects.Where(p => Under(p, path));
    }

    private static bool StartsContainers(string project, string text, string filter)
    {
        if (text.Contains("Testcontainers", StringComparison.OrdinalIgnoreCase)) return true;
        if (!project.EndsWith(".apphost.tests.csproj", StringComparison.OrdinalIgnoreCase)) return false;
        // The template's AppHost tests are all Category=AppHost: a filter on another category starts no AppHost.
        return !filter.Contains("Category", StringComparison.OrdinalIgnoreCase) || filter.Contains("Category=AppHost", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A solution names a project by its path from the solution, so the file name is what both have.</summary>
    private static bool Lists(string solution, string project) => solution.Contains(project[(project.LastIndexOf('/') + 1)..], StringComparison.OrdinalIgnoreCase);

    private static string Normal(string path)
    {
        path = path.Replace('\\', '/').TrimEnd('/');
        return path == "." ? "" : path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path;
    }

    private static string Folder(string path) => path.LastIndexOf('/') is >= 0 and var i ? path[..i] : "";
    private static bool Under(string path, string folder) => folder.Length == 0 || path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);
    private static bool IsProject(string path) => path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
