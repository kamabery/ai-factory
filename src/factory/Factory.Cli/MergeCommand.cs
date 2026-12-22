using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>merge &lt;id&gt;</c>: the human's drag to Done (contract, "Gate and merge"). A PR merged on GitHub already is recorded;
/// otherwise a clean tree with commits beyond main and a green gate at its head is published and merged on GitHub at the
/// gated sha. Anything in the way leaves the job in ready, flagged.
/// </summary>
public sealed class MergeCommand(IFactoryPaths paths, IGitClient git, IGitHub github, IJobWork work, IPause pause, TimeProvider clock) : ICommand
{
    public string Name => "merge";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        var id = args.Arg(1);
        var j = session.Board.Job(id);
        Transitions.RequireStage(j, [Stages.Ready], "merge");
        // The human may have merged the PR on GitHub already: that merge is the acceptance.
        if (work.GitHubMerge(j) is { } onGitHub) return CommandResult.Ok([.. work.CompleteGitHubMerge(session, j, onGitHub)]);
        if (MergeRules.NeverBuilt(j)) throw new FactoryException($"merge refused: {j.Id} was never built ({j.Flag!.Detail}); Rework it");
        MergeRules.RequireBaseMerged(session.Board, j);
        if (work.EnsureClone(session.Board, j.Id) is { } err) throw Blocked(session, j, "human", "merge-blocked", err, $"merge blocked: {err}");
        var wt = paths.WorkDir(j.Id);
        if (work.Fetch(wt) is { Code: not 0 } f) throw Blocked(session, j, "human", "merge-blocked", $"fetch failed: {f.Out}", "merge blocked: fetch failed");
        // By content, not status: an EOL-only rewrite (autocrlf + a generator) is not a change, and untracked gate output
        // is not work. safecrlf=false: the CRLF warning is not a path.
        var dirty = git.Run(wt, "-c", "core.quotepath=false", "-c", "core.safecrlf=false", "diff", "--name-only", "HEAD").Out;
        var ahead = dirty.Length > 0 ? "" : git.Run(wt, "rev-list", "--count", $"origin/main..factory/{j.Id}").Out;
        if (MergeRules.WorkBlock(j.Id, dirty, ahead) is { } wb) throw Blocked(session, j, "human", "merge-blocked", wb.Detail, wb.Refusal);
        // The gate must judge the job and main together (contract, "Gate and merge", the re-check).
        if (MainMoved(wt, id) && MergeMain(wt) is { } conflict) throw Blocked(session, j, "human", "merge-blocked", conflict.Detail, conflict.Refusal);
        if (!work.GateGreen(j))
        {
            var g = work.Gate(session, j.Id);
            j = session.Board.Job(id);
            // The board was unlocked while the gate ran: sync-prs or the human may have moved the job.
            Transitions.RequireStage(j, [Stages.Ready], "merge");
            if (g is not null) throw Blocked(session, j, "gate", "merge-blocked", g, $"merge blocked: {g}");
            if (!work.GateGreen(j)) throw Blocked(session, j, "gate", "gate-failed", "gate red at merge; see gate.log", "merge refused: gate red");
            const string Again = "main moved while the gate ran; merge again";
            if (work.Fetch(wt).Code != 0 || MainMoved(wt, id)) throw Blocked(session, j, "human", "merge-blocked", Again, $"merge blocked: {Again}");
        }
        var (_, perr) = work.Publish(session, j);
        if (perr is not null) throw Blocked(session, j, "human", "merge-blocked", perr, $"merge blocked: {perr}");
        var pr = PsJsonReader.Int(j.Node["pr"]?["number"]);
        // A stacked job's PR may still point at its base's branch (the base merged outside the factory).
        if (!string.IsNullOrEmpty(j.Base) && github.Send(HttpMethod.Patch, $"/repos/{j.Target}/pulls/{pr}", new JsonObject { ["base"] = "main" }) is { Status: not 200 } rb)
            throw Blocked(session, j, "human", "merge-blocked", GitHubErrors.Text(rb), $"merge blocked: {GitHubErrors.Text(rb)}");
        // sha pins the gated head: GitHub refuses the merge if the branch moved since.
        GitHubResponse Merge() => github.Send(HttpMethod.Put, $"/repos/{j.Target}/pulls/{pr}/merge", new JsonObject
        {
            ["merge_method"] = "merge", ["sha"] = PsJsonReader.Str(j.Node["gate"]?["sha"]),
            ["commit_title"] = $"Merge factory/{j.Id}: {PsJsonReader.Text(j.Node["title"])}",
        });
        var res = Merge();
        if (res.Status == 405)
        {
            // GitHub answers 405 until it has worked out the head just pushed (J-065): wait for that, then ask once more.
            var target = j.Target!;
            var mergeable = false;
            session.Unlocked(() => mergeable = Mergeable(target, pr));
            j = session.Board.Job(id);
            Transitions.RequireStage(j, [Stages.Ready], "merge");
            if (mergeable) res = Merge();
        }
        if (res.Status != 200) throw Blocked(session, j, "human", "merge-blocked", GitHubErrors.Text(res), $"merge blocked: {GitHubErrors.Text(res)}");
        return CommandResult.Ok([.. work.CompleteMerge(session, j, PsJsonReader.Text((res.Body as JsonObject)?["sha"]))]);
    }

    /// <summary>Whether GitHub says the PR can merge, once it knows: its <c>mergeable</c> is null until then. Up to 60 s.</summary>
    private bool Mergeable(string target, int number)
    {
        for (var waits = 0; ; waits++)
        {
            if (github.Pr(target, number) is not { } p || !p.ContainsKey("mergeable")) return false;
            if (p["mergeable"] is { } known) return PsJsonReader.Truthy(known);
            if (waits == 30) return false;
            pause.Sleep(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Whether origin/main has commits the job's branch does not.</summary>
    private bool MainMoved(string wt, string id) => git.Run(wt, "merge-base", "--is-ancestor", "origin/main", $"factory/{id}").Code != 0;

    /// <summary>Merges origin/main into the job's branch, or undoes a merge that conflicts and says where.</summary>
    private (string Detail, string Refusal)? MergeMain(string wt)
    {
        var m = git.Run(wt, "-c", "user.name=factory", "-c", "user.email=factory@localhost", "merge", "--no-edit", "origin/main");
        if (m.Code == 0) return null;
        var files = git.Run(wt, "-c", "core.quotepath=false", "diff", "--name-only", "--diff-filter=U").Out
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        git.Run(wt, "merge", "--abort");
        return files.Length > 0
            ? ($"conflicts with main in {string.Join(", ", files)}; Rework it, and the builder merges main first", "merge blocked: conflicts with main")
            : ($"cannot merge main: {m.Out}", "merge blocked: cannot merge main");
    }

    /// <summary>The job stays in ready, flagged; the command refuses.</summary>
    private FactoryException Blocked(IBoardSession session, Job j, string by, string reason, string detail, string refusal)
    {
        BoardMoves.Move(session, j, Stages.Ready, by, clock, reason, detail);
        return new FactoryException(refusal);
    }
}
