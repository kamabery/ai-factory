using System.Text;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>skips &lt;id&gt;</c> (contract, "Nothing to look at"; ISS-5): after the builder, which of the devops author pass and
/// the UI reviewer have nothing to look at in this job, one <c>skip &lt;agent&gt;: &lt;why&gt;</c> line each. It moves nothing. For a skipped
/// UI review it writes review-ui.md itself, so <c>read-reviews</c> still finds four verdicts.
/// </summary>
public sealed class SkipsCommand(IFactoryPaths paths, IFileStore files, IGitClient git, IDotEnv dotEnv) : ICommand
{
    public string Name => "skips";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var j = session.Board.Job(args.Arg(1));
        Transitions.RequireStage(j, [Stages.Build, Stages.Review], "skips");
        var wt = paths.WorkDir(j.Id);
        // --no-renames: a file moved out of the front end is named by its old path too.
        var diff = git.Run(wt, "-c", "core.quotePath=false", "diff", "--name-only", "--no-renames", "refs/remotes/factory/base...HEAD");
        if (diff.Code != 0) return new CommandResult(0, [], []);

        var changed = diff.Out.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var skips = new List<string>();
        // The author pass also keeps the provider lock file in step, so a change to the infrastructure always gets it.
        if (!changed.Any(p => $"/{p}".Contains("/IaC/", StringComparison.OrdinalIgnoreCase)) && Preview.NoPreview(files, wt, j.Target, dotEnv.Get("FACTORY_TEMPLATES_REPO")) is { } noPreview)
            skips.Add($"skip devops: {noPreview.Replace("deploy skipped: ", "", StringComparison.Ordinal)}");
        // A spec that cannot be read may have a - Design: line.
        if (files.ReadText(Path.Combine(paths.JobDir(j.Id), "spec.md")) is { } spec && SpecText.DesignLine(PsText.Lines(spec)) is null
            && !changed.Any(FrontEnd.Has))
        {
            skips.Add("skip ui-reviewer: no UI changes");
            var review = Path.Combine(paths.JobDir(j.Id), $"round-{j.Round}", "review-ui.md");
            // A review that is there was written by the reviewer, or by an earlier call: a resumed session asks again.
            if (files.Stat(review) is null) files.WriteAtomic(review, Encoding.UTF8.GetBytes(Review(j.Id, j.Round)));
        }
        return new CommandResult(0, skips, []);
    }

    private static string Review(string id, int round) =>
        $"""
        Verdict: PASS

        # ui review: {id} — round {round}

        ## Findings
        None.

        ## Notes
        None.

        ## Checked
        No UI changes: the diff has no front-end file and the spec has no `- Design:` line. Written by `factory skips`; the UI reviewer did not run.

        """.ReplaceLineEndings("\n");
}
