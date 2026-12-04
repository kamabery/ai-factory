using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>factory check telemetry &lt;J-NNN&gt;</c> (spec 26; contract, "factory commands"): deploy step 7b re-run against the
/// job's live preview, by hand or for an agent. The outputs come from HCP; nothing is written to the board.
/// <c>check file</c> is the standalone <see cref="CheckCommand"/>, which leaves <c>telemetry</c> to this one.
/// </summary>
public sealed class CheckTelemetryCommand(IHcpClient hcp, ITelemetryProof telemetry, IFactoryPaths paths) : ICommand
{
    public string Name => "check";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        if (!string.Equals(args.Arg(1), "telemetry", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(args.Arg(2)))
            throw new FactoryException("check refused: usage: factory check telemetry <J-NNN> [-Read <path>]");
        var j = session.Board.Job(args.Arg(2));
        var d = j.Node["deploy"] as JsonObject;
        var wsId = PsJsonReader.Str(d?["workspaceId"]);
        if (!PsJsonReader.Is(PsJsonReader.Str(d?["status"]), "up") || string.IsNullOrEmpty(wsId))
            throw new FactoryException($"check telemetry refused: {j.Id} has no live preview");

        var read = Page(args.Get("Read"));
        var lines = new List<string>();
        var outcome = TelemetryOutcome.Pass;
        var shots = Path.Combine(paths.JobDir(j.Id), "telemetry");
        // The read and the polls take minutes: the board is not held for them.
        session.Unlocked(() =>
        {
            var outs = hcp.Outputs(wsId, ["qa_password"]);
            // -Read (spec 27): the SRE agent proves the job's own page in place of the template's.
            if (read is not null) outs = new Dictionary<string, string?>(outs) { ["trace_page_path"] = read };
            outcome = telemetry.Prove(outs, Preview.Urls(outs), shots, lines);
        });
        lines.Add(outcome.ToString());
        return new CommandResult(outcome.Status == "miss" ? 1 : 0, lines, []);
    }

    /// <summary>
    /// <c>-Read</c>'s page, with its leading <c>/</c> added when it has none (<c>notes</c> reads <c>/notes</c>); a drive path,
    /// what Git Bash makes of <c>/notes</c> before the CLI sees it, is refused (contract, "factory check telemetry").
    /// </summary>
    private static string? Page(string? read)
    {
        if (string.IsNullOrEmpty(read)) return null;
        if (read.Length >= 3 && char.IsAsciiLetter(read[0]) && read[1] == ':' && read[2] is '/' or '\\')
            throw new FactoryException($"check telemetry refused: -Read '{read}' is a file path, not a page (Git Bash rewrites a leading /): write it without the /, as -Read notes");
        return read.StartsWith('/') ? read : "/" + read;
    }
}
