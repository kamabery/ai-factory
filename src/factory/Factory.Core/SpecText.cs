using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// The markdown factory.ps1 parses: spec sections, scope globs, report sections and first lines.
/// Its <c>-match</c> ignores case, so these regexes do too.
/// </summary>
public static partial class SpecText
{
    const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary><c>## Target</c> (<c>- Repo: owner/name</c>, the last one wins) and <c>## Gate</c> (<c>- name: `cmd`</c>).</summary>
    public static SpecMeta Meta(IEnumerable<string> lines)
    {
        string? repo = null;
        var gate = new List<GateCommand>();
        var section = "";
        foreach (var line in lines)
        {
            if (Heading2().Match(line) is { Success: true } h) { section = h.Groups[1].Value.ToLowerInvariant(); continue; }
            if (section == "target" && RepoLine().Match(line) is { Success: true } r) repo = r.Groups[1].Value;
            if (section == "gate" && GateLine().Match(line) is { Success: true } g) gate.Add(new GateCommand(g.Groups[1].Value, g.Groups[2].Value));
        }
        return new SpecMeta(repo, gate);
    }

    /// <summary>
    /// The globs of each sub-bullet under <c>## Scope</c> <c>- In:</c>: its leading backticked spans joined only by commas,
    /// once parentheses are dropped. <c>`CLAUDE.md`, `README.md` (prose)</c> gives both; <c>`a`, and `b` is prose</c> gives
    /// <c>a</c> (contract, "Targets").
    /// </summary>
    public static ScopeIn ScopeIn(IReadOnlyList<string> lines)
    {
        var globs = new List<string>();
        int at = -1;
        bool inScope = false, inIn = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (AnyHeading().Match(line) is { Success: true } h) { inScope = string.Equals(h.Groups[1].Value, "Scope", StringComparison.OrdinalIgnoreCase); inIn = false; continue; }
            if (!inScope) continue;
            if (InLine().IsMatch(line)) { inIn = true; at = i; continue; }
            if (Unindented().IsMatch(line)) { inIn = false; continue; }
            if (inIn && GlobBullet().IsMatch(line))
            {
                var run = LeadingGlobs().Match(Parenthetical().Replace(line, "")).Groups[1].Value;
                globs.AddRange(Backticked().Matches(run).Select(m => m.Groups[1].Value.Trim()));
                at = i;
            }
            else if (inIn && Indented().IsMatch(line)) at = i;
        }
        return new ScopeIn(globs, at);
    }

    /// <summary>A new app's Home decision (contract, "Ideas"): the value of the <c>- Home:</c> line under <c>## Home</c>, or null.</summary>
    public static string? HomeDecision(IReadOnlyList<string> lines)
    {
        var inHome = false;
        foreach (var line in lines)
        {
            if (AnyHeading().Match(line) is { Success: true } h) { inHome = string.Equals(h.Groups[1].Value, "Home", StringComparison.OrdinalIgnoreCase); continue; }
            if (inHome && HomeLine().Match(line) is { Success: true } m) return m.Groups[1].Value.Trim();
        }
        return null;
    }

    /// <summary>A feature's flag decision on a repo with <c>flags.json</c> (contract, "Ideas", spec 28): the key or <c>none</c> under <c>## Flag</c>, or null.</summary>
    /// <summary>The value of the <c>- Design:</c> line under <c>## Design</c> (spec 30), or null when there is none.</summary>
    public static string? DesignLine(IReadOnlyList<string> lines)
    {
        var inDesign = false;
        foreach (var line in lines)
        {
            if (AnyHeading().Match(line) is { Success: true } h) { inDesign = string.Equals(h.Groups[1].Value, "Design", StringComparison.OrdinalIgnoreCase); continue; }
            if (inDesign && DesignLineRx().Match(line) is { Success: true } m) return m.Groups[1].Value;
        }
        return null;
    }

    /// <summary>The idea a <c>- Design:</c> value builds to (<c>prototype I-NNN</c>), or null.</summary>
    public static string? DesignPrototype(string? value) =>
        value is not null && DesignPrototypeRx().Match(value) is { Success: true } m ? m.Groups[1].Value.ToUpperInvariant() : null;

    /// <summary>A <c>- Design:</c> value of one of the two forms: <c>prototype I-NNN</c> or <c>new</c>.</summary>
    public static bool DesignValid(string value) => DesignPrototype(value) is not null || string.Equals(value, "new", StringComparison.OrdinalIgnoreCase);

    public static string? FlagDecision(IReadOnlyList<string> lines)
    {
        var inFlag = false;
        foreach (var line in lines)
        {
            if (AnyHeading().Match(line) is { Success: true } h) { inFlag = string.Equals(h.Groups[1].Value, "Flag", StringComparison.OrdinalIgnoreCase); continue; }
            if (inFlag && FlagLine().Match(line) is { Success: true } m) return m.Groups[1].Value;
        }
        return null;
    }

    /// <summary>A feature's integration events on a repo with <c>events/asyncapi.yaml</c> (contract, "Ideas", spec 29): the types on the
    /// <c>- Events:</c> line under <c>## Events</c>, published then consumed; empty for <c>none</c>, null for no decision.</summary>
    public static IReadOnlyList<string>? EventsDecision(IReadOnlyList<string> lines)
    {
        var inEvents = false;
        foreach (var line in lines)
        {
            if (AnyHeading().Match(line) is { Success: true } h) { inEvents = string.Equals(h.Groups[1].Value, "Events", StringComparison.OrdinalIgnoreCase); continue; }
            if (inEvents && EventsLine().Match(line) is { Success: true } m) return [.. m.Groups["type"].Captures.Select(c => c.Value)];
        }
        return null;
    }

    /// <summary>The ambiguous scope lines of a spec (contract, "Targets"): one message per path written after other words.</summary>
    public static IReadOnlyList<string> AmbiguousScope(IReadOnlyList<string> lines)
    {
        var name = lines.Select(l => SpecName().Match(l)).FirstOrDefault(m => m.Success)?.Groups[1].Value.Trim() ?? "the spec";
        var found = new List<string>();
        bool inScope = false, inIn = false;
        foreach (var line in lines)
        {
            if (AnyHeading().Match(line) is { Success: true } h) { inScope = string.Equals(h.Groups[1].Value, "Scope", StringComparison.OrdinalIgnoreCase); inIn = false; continue; }
            if (!inScope) continue;
            if (InLine().IsMatch(line)) { inIn = true; continue; }
            if (Unindented().IsMatch(line)) { inIn = false; continue; }
            if (!inIn || !GlobBullet().IsMatch(line)) continue;
            var bare = Parenthetical().Replace(line, "");
            var run = LeadingGlobs().Match(bare);
            foreach (Match m in Backticked().Matches(bare[(run.Index + run.Length)..]))
                if (LooksLikePath().IsMatch(m.Groups[1].Value))
                    found.Add($"{name}'s Scope line names `{m.Groups[1].Value}` after other words, so the scope check would miss it: give it its own sub-bullet, or comma-join it at the start of the line");
        }
        return found;
    }

    /// <summary>
    /// The body of a markdown file's <c>## heading</c> section, trimmed; null when the file or the section is
    /// absent, or the body is empty or <c>N/A</c>.
    /// </summary>
    public static string? Section(string? text, string heading)
    {
        if (text is null) return null;
        var m = Regex.Match(text.Replace("\r", ""), $"^## {Regex.Escape(heading)}[ \\t]*\\n(.*?)(?=^## |\\z)", I | RegexOptions.Multiline | RegexOptions.Singleline);
        if (!m.Success) return null;
        var body = m.Groups[1].Value.Trim();
        return body.Length == 0 || string.Equals(body, "N/A", StringComparison.OrdinalIgnoreCase) ? null : body;
    }

    /// <summary>A file's first line, trimmed at the end; null for a missing or empty file.</summary>
    public static string? FirstLine(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var end = text.IndexOfAny(['\r', '\n']);
        return (end < 0 ? text : text[..end]).TrimEnd();
    }

    /// <summary>Null for a target written owner/name, else why it is refused (contract, "Targets").</summary>
    public static string? TargetError(string? target)
    {
        if (string.IsNullOrEmpty(target)) return "a target repo (owner/name) is required";
        if (!TargetPattern().IsMatch(target)) return $"target '{target}' is not a GitHub repo written owner/name";
        return null;
    }

    [GeneratedRegex(@"^##\s+(.+?)\s*$", I)] private static partial Regex Heading2();
    [GeneratedRegex(@"^\s*-\s*Repo:\s*(.+?)\s*$", I)] private static partial Regex RepoLine();
    [GeneratedRegex(@"^\s*-\s*([a-z0-9-]+):\s*`(.+)`\s*$", I)] private static partial Regex GateLine();
    [GeneratedRegex(@"^#{1,6}\s+(.*?)\s*$", I)] private static partial Regex AnyHeading();
    [GeneratedRegex(@"^[-*]\s*In:", I)] private static partial Regex InLine();
    [GeneratedRegex(@"^\S", I)] private static partial Regex Unindented();
    [GeneratedRegex(@"^\s+[-*]\s+`([^`]+)`", I)] private static partial Regex GlobBullet();
    [GeneratedRegex(@"`([^`]+)`")] private static partial Regex Backticked();
    [GeneratedRegex(@"^\s+[-*]\s+(`[^`]+`(?:\s*,\s*`[^`]+`)*)", I)] private static partial Regex LeadingGlobs();
    [GeneratedRegex(@"\([^()]*\)")] private static partial Regex Parenthetical();
    [GeneratedRegex(@"[/*]|\.[a-z0-9]+$", I)] private static partial Regex LooksLikePath();
    [GeneratedRegex(@"^#\s*Spec:\s*(.+)$", I)] private static partial Regex SpecName();
    [GeneratedRegex(@"^\s*[-*]\s+Home:\s*((?:replace|redirect|keep):\s*\S.*)$", I)] private static partial Regex HomeLine();
    [GeneratedRegex(@"^\s*[-*]\s+(?i:flag):\s*(none|[a-z0-9]+(?:-[a-z0-9]+)*)\s*$", RegexOptions.CultureInvariant)] private static partial Regex FlagLine();
    private const string EventTypeName = @"(?<type>[a-z][a-z0-9.-]*\.v[1-9][0-9]*)";
    private const string EventTypeNames = EventTypeName + @"(?:\s*,\s*" + EventTypeName + ")*";
    [GeneratedRegex(@"^\s*[-*]\s+(?i:events):\s*(?:none|publishes\s+" + EventTypeNames + @"(?:\s*;\s*consumes\s+" + EventTypeNames + @")?|consumes\s+" + EventTypeNames + @")\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex EventsLine();
    [GeneratedRegex(@"^\s+\S", I)] private static partial Regex Indented();
    [GeneratedRegex(@"^\s*[-*]\s+Design:\s*(.*?)\s*$", I)] private static partial Regex DesignLineRx();
    [GeneratedRegex(@"^prototype\s+(I-\d+)$", I)] private static partial Regex DesignPrototypeRx();
    [GeneratedRegex(@"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$", I)] private static partial Regex TargetPattern();
}
