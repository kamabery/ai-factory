using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Store;

/// <summary>
/// factory.ps1's Get-Provenance: the paths this round's own commits changed (base work merged in excluded) whose
/// adding commit came from a template, that is reachable from the target's bootstrap merge, or a <c>scaffold:</c>
/// or <c>addon:</c> commit.
/// </summary>
public sealed partial class TemplateProvenance(IFactoryPaths paths, IFileStore files, IGitClient git) : ITemplateProvenance
{
    private static readonly StringComparer PsOrder = StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true);

    public Provenance For(JsonObject board, Job job)
    {
        var wt = paths.WorkDir(job.Id);
        var roundStart = PsJsonReader.Str(job.Node["roundStart"]);
        if (string.IsNullOrEmpty(roundStart) && IsClone(wt)) roundStart = BeforeBuild(wt, job);
        if (string.IsNullOrEmpty(roundStart) || !IsClone(wt))
            return new Provenance(null, $"no round start recorded for {job.Id}");
        var boot = Bootstraps(board, job);
        var note = boot.Count == 0 ? $"no bootstrap merge on record for {job.Target}: only scaffold: and addon: commits count as template-sourced" : null;
        // `--not <base>`, not `^<base>`: the caret does not survive the trip through Invoke-Git intact.
        string[] excl = git.Run(wt, "rev-parse", "--verify", "--quiet", "refs/remotes/factory/base").Code == 0 ? ["--not", "refs/remotes/factory/base"] : [];
        var changed = git.Run(wt, ["-c", "core.quotePath=false", "log", "--no-merges", "--format=", "--name-only", $"{roundStart}..HEAD", .. excl]).Out
            .Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, PsOrder);
        return new Provenance([.. changed.Where(p => FromTemplate(wt, p, boot))], note);
    }

    public IReadOnlyList<string> Of(JsonObject board, Job job, IEnumerable<string> files)
    {
        var wt = paths.WorkDir(job.Id);
        if (!IsClone(wt)) return [];
        var boot = Bootstraps(board, job);
        return [.. files.Distinct(StringComparer.OrdinalIgnoreCase).Where(p => FromTemplate(wt, p, boot))];
    }

    /// <summary>The target's bootstrap merges: on the board, or from a purged job's evaluation.</summary>
    private List<string> Bootstraps(JsonObject board, Job job)
    {
        var boot = board.Jobs()
            .Where(j => PsJsonReader.Is(PsJsonReader.Str(j.Node["kind"]), "bootstrap") && PsJsonReader.Is(j.Target, job.Target) && PsJsonReader.Truthy(j.Node["merged"]))
            .Select(j => PsJsonReader.Text(j.Node["merged"]?["sha"])).ToList();
        return boot.Count > 0 ? boot : [.. EvaluatedBootstraps(job.Target)];
    }

    /// <summary>Whether the commit that added the path came with the bootstrap, or is a scaffold's or an add-on's.</summary>
    private bool FromTemplate(string wt, string path, List<string> boot)
    {
        var add = git.Run(wt, "log", "--diff-filter=A", "--format=%H", "--", path).Out.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return add is not null && (TemplateCommit().IsMatch(git.Run(wt, "log", "-1", "--format=%s", add).Out)
            || boot.Any(b => git.Run(wt, "merge-base", "--is-ancestor", add, b).Code == 0));
    }

    /// <summary>
    /// The branch as it was at the job's last move into build: a pass the factory started by itself runs no checkout, which
    /// is what records <c>roundStart</c> (spec 43). First parents only, so a merge of the base does not lead off the branch.
    /// </summary>
    private string? BeforeBuild(string wt, Job job) =>
        (job.Node["history"] as JsonArray ?? []).LastOrDefault(h => PsJsonReader.Is(PsJsonReader.Str(h?["to"]), Stages.Build)) is { } moved
            ? git.Run(wt, "rev-list", "-1", "--first-parent", $"--before={PsJsonReader.Str(moved["ts"])}", "HEAD").Out : null;

    /// <summary>Test-Path &lt;wt&gt;/.git: a clone's .git folder (or a worktree's .git file).</summary>
    private bool IsClone(string wt) => files.DirectoryExists(Path.Combine(wt, ".git")) || files.Stat(Path.Combine(wt, ".git")) is not null;

    /// <summary>A purged bootstrap job leaves its merge sha in its eval.</summary>
    private IEnumerable<string> EvaluatedBootstraps(string? target)
    {
        foreach (var f in files.Files(Path.Combine(paths.Home, "evals")))
        {
            var name = Path.GetFileName(f.Path);
            if (Path.GetDirectoryName(f.Path) != Path.GetFullPath(Path.Combine(paths.Home, "evals")) || !EvalFile().IsMatch(name)) continue;
            JsonObject? e;
            try { e = JsonNode.Parse(files.ReadText(f.Path) ?? "") as JsonObject; } catch (JsonException) { continue; }
            if (e is not null && PsJsonReader.Is(PsJsonReader.Str(e["kind"]), "bootstrap") && PsJsonReader.Is(PsJsonReader.Str(e["target"]), target) && PsJsonReader.Truthy(e["merged"]))
                yield return PsJsonReader.Text(e["merged"]);
        }
    }

    [GeneratedRegex("^(scaffold|addon):", RegexOptions.IgnoreCase)] private static partial Regex TemplateCommit();
    [GeneratedRegex(@"^J-.*\.json$", RegexOptions.IgnoreCase)] private static partial Regex EvalFile();
}
