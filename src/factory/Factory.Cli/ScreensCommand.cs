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
/// holds the QA password. It writes nothing to the board.
/// </summary>
public sealed class ScreensCommand(IPreviewState state, IToolRunner tools, IFileStore files, IFactoryPaths paths, IOptions<DeployOptions> options) : ICommand
{
    public string Name => "screens";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        if (string.IsNullOrEmpty(args.Arg(1)) || args.Get("File") is not { Length: > 0 } list)
            throw new FactoryException("screens refused: usage: factory screens <J-NNN> -File <json>");
        var j = session.Board.Job(args.Arg(1));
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
            var shots = Path.Combine(dir, $"round-{j.Round}", "screens");
            files.EnsureDirectory(shots);
            List<string> a = ["--url", frontend];
            if (signedIn) a.AddRange(["--user", user!]);
            a.AddRange(["--shots", shots, "--seconds", options.Value.Signin.ToString(CultureInfo.InvariantCulture), "--screens", list, "--prototype", prototype]);
            var r = tools.Signin(a, signedIn ? pw! : "");
            lines = [.. r.Lines.Select(l => signedIn ? l.Replace(pw!, "***", StringComparison.Ordinal) : l)];
            if (r.Code != 0) throw new FactoryException($"screens failed: {lines.LastOrDefault(l => l.StartsWith("error: ", StringComparison.Ordinal))?["error: ".Length..] ?? $"exited {r.Code}"}");
        });
        return CommandResult.Ok([.. lines.Where(l => l.StartsWith("screen: ", StringComparison.Ordinal) || l.StartsWith("problem: ", StringComparison.Ordinal))]);
    }
}
