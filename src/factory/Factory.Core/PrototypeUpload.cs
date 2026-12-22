using System.Text;
using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// What <c>write_prototype</c> accepts (contract, "Idea sessions", Tools; spec 30): 1-20 relative files of the kinds a
/// browser runs, 1 MiB in all, none loading anything over the network.
/// </summary>
public static partial class PrototypeUpload
{
    public const int MaxFiles = 20;
    public const int MaxBytes = 1024 * 1024;
    private static readonly string[] Kinds = [".html", ".css", ".js", ".svg", ".json"];

    /// <summary>Why the upload is refused, or null.</summary>
    public static string? Error(IReadOnlyList<(string Path, string Content)> files)
    {
        if (files.Count is < 1 or > MaxFiles) return $"write 1 to {MaxFiles} files";
        foreach (var (path, _) in files)
            if (!Allowed(path)) return $"'{path}' must be a relative path inside the prototype ending in .html, .css, .js, .svg or .json";
        if (files.Sum(f => (long)Encoding.UTF8.GetByteCount(f.Content)) > MaxBytes)
            return "the prototype is over 1 MiB: keep it to its screens and a little fake data";
        foreach (var (path, content) in files)
            if (Network().IsMatch(content)) return $"'{path}' loads something over the network: inline it or leave it out, the prototype is self-contained";
        return null;
    }

    /// <summary>The path's segments, '/' or '\' separated; null for a path that is not a plain relative one.</summary>
    public static string[]? Segments(string path)
    {
        if (path.Length == 0 || path.Contains(':') || path[0] is '/' or '\\') return null;
        var parts = path.Split('/', '\\');
        return parts.Any(p => p is "" or "." or "..") ? null : parts;
    }

    private static bool Allowed(string path) =>
        Segments(path) is not null && Kinds.Any(k => path.EndsWith(k, StringComparison.OrdinalIgnoreCase));

    // src= / href= values, CSS url( and @import, and JS import ... from / import(): each followed by http:, https: or //.
    [GeneratedRegex("""(?:\b(?:src|href)\s*=\s*["']?|\burl\(\s*["']?|@import\s+["']|\bimport\b[^;'"]*["']|\bimport\s*\(\s*["'])\s*(?:https?:|//)""",
        RegexOptions.IgnoreCase)]
    private static partial Regex Network();
}
