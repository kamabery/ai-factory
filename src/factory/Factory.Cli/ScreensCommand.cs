using System.Globalization;
using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Cli;

/// <summary>
/// <c>factory screens &lt;J-NNN&gt; -File &lt;json&gt;</c> (spec 38; contract, "The SRE stage"): pictures of the live preview, signed
/// in as the QA user, and of the approved prototype, for the UI reviewer's second pass. The CLI does it because only it
/// holds the QA password. It writes nothing to the board. <c>-Local</c> (spec 43) takes the app from the job's work directory,
/// started here and stopped again, in place of the preview.
/// </summary>
public sealed class ScreensCommand(IPreviewState state, IToolRunner tools, IFileStore files, IFactoryPaths paths, IOptions<DeployOptions> options, ILocalApp app) : ICommand
{
    public string Name => "screens";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        if (string.IsNullOrEmpty(args.Arg(1)) || args.Get("File") is not { Length: > 0 } list)
            throw new FactoryException("screens refused: usage: factory screens <J-NNN> [-Local] -File <json>");
        var j = session.Board.Job(args.Arg(1));
        if (args.Has("Local")) return Local(session, j, list);
        var dir = paths.JobDir(j.Id);
        var prototype = Path.Combine(dir, "prototype");
        if (files.ReadText(Path.Combine(prototype, "index.html")) is null) throw new FactoryException($"screens refused: {j.Id} has no prototype");
        var d = j.Node["deploy"] as JsonObject;
        if (!PsJsonReader.Is(PsJsonReader.Str(d?["status"]), "up") || PsJsonReader.Str(d?["urls"]?["frontend"]) is not { Length: > 0 } frontend)
            throw new FactoryException($"screens refused: {j.Id} has no live preview with a front end");
        if (ScreenList.Error(files.ReadText(list)) is { } bad) throw new FactoryException($"screens refused: screens.json: {bad}");

        IReadOnlyList<string> lines = [];
        // A sign-in and a dozen pictures take a minute or more: the board is not held for them.
        session.Unlocked(() =>
        {
            var outs = state.Outputs(j.Target ?? "", Preview.Env(j.Id), ["qa_password"]);
            var user = outs?.GetValueOrDefault("qa_user");
            var pw = outs?.GetValueOrDefault("qa_password");
            var signedIn = !string.IsNullOrEmpty(user) && !string.IsNullOrEmpty(pw);
            lines = Take(frontend, signedIn ? user : null, signedIn ? pw : null, Path.Combine(dir, $"round-{j.Round}", "screens"), list, prototype,
                l => signedIn ? l.Replace(pw!, "***", StringComparison.Ordinal) : l);
        });
        return CommandResult.Ok([.. lines]);
    }

    /// <summary><c>-Local</c>: the job's own app on this machine, before the deploy (contract, "The app before the deploy").</summary>
    private CommandResult Local(IBoardSession session, Job j, string list)
    {
        if (!PsJsonReader.Is(j.Stage, Stages.Review)) throw new FactoryException($"screens refused: {j.Id} is in '{j.Stage}', needs review");
        var (dir, wt) = (paths.JobDir(j.Id), paths.WorkDir(j.Id));
        var round = Path.Combine(dir, $"round-{j.Round}");
        var prototype = Path.Combine(dir, "prototype");
        var hasPrototype = files.ReadText(Path.Combine(prototype, "index.html")) is not null;
        var flag = SpecText.FlagDecision(PsText.Lines(files.ReadText(Path.Combine(dir, "spec.md")) ?? ""));
        if (flag == "none") flag = null;
        string? why = null;
        // Docker may take its time to answer: the board is not held for it either.
        session.Unlocked(() => why = app.Unavailable(wt, flag));
        if (why is not null)
        {
            files.WriteAtomic(Path.Combine(round, "review-ui-local.md"), System.Text.Encoding.UTF8.GetBytes($"Verdict: SKIPPED\n\n{why}\n"));
            return CommandResult.Ok($"skipped: {why}");
        }
        if (ScreenList.Error(files.ReadText(list), hasPrototype) is { } bad) throw new FactoryException($"screens refused: screens.json: {bad}");
        IReadOnlyList<string> lines = [];
        session.Unlocked(() =>
        {
            try
            {
                var site = app.Start(wt, flag);
                lines = Take(site.Url, site.User, site.Password, Path.Combine(round, "screens-local"), list, hasPrototype ? prototype : null, l => l);
            }
            catch (FactoryException e) when (!e.Message.StartsWith("screens failed: ", StringComparison.Ordinal)) { throw new FactoryException($"screens failed: {e.Message}"); }
            finally { app.Stop(wt); }
        });
        return CommandResult.Ok([.. lines]);
    }

    /// <summary>The browser's <c>screen:</c> and <c>problem:</c> lines; a sign-in that fails throws its reason.</summary>
    private IReadOnlyList<string> Take(string url, string? user, string? password, string shots, string list, string? prototype, Func<string, string> clean)
    {
        files.EnsureDirectory(shots);
        List<string> a = ["--url", url];
        if (user is not null) a.AddRange(["--user", user]);
        a.AddRange(["--shots", shots, "--seconds", options.Value.Signin.ToString(CultureInfo.InvariantCulture), "--screens", list]);
        if (prototype is not null) a.AddRange(["--prototype", prototype]);
        var r = tools.Signin(a, password ?? "");
        List<string> lines = [.. r.Lines.Select(clean)];
        if (r.Code != 0) throw new FactoryException($"screens failed: {lines.LastOrDefault(l => l.StartsWith("error: ", StringComparison.Ordinal))?["error: ".Length..] ?? $"exited {r.Code}"}");
        return [.. lines.Where(l => l.StartsWith("screen: ", StringComparison.Ordinal) || l.StartsWith("problem: ", StringComparison.Ordinal))];
    }
}
