using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>factory check telemetry &lt;J-NNN&gt;</c> (spec 26; contract, "factory commands"): deploy step 7b re-run against the
/// job's live preview, by hand or for an agent. Nothing is written to the board.
/// <c>check file</c> is the standalone <see cref="CheckCommand"/>, which leaves <c>telemetry</c> to this one.
/// </summary>
public sealed class CheckTelemetryCommand(IPreviewState state, ITelemetryProof telemetry, IFactoryPaths paths, IFileStore files) : ICommand
{
    public string Name => "check";

    public CommandResult Run(CommandArgs args, IBoardSession session)
    {
        if (!string.Equals(args.Arg(1), "telemetry", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(args.Arg(2)))
            throw new FactoryException("check refused: usage: factory check telemetry <J-NNN> [-Read <path>] [-Event <type> -Writes <file>]");
        var j = session.Board.Job(args.Arg(2));
        var d = j.Node["deploy"] as JsonObject;
        if (!PsJsonReader.Is(PsJsonReader.Str(d?["status"]), "up"))
            throw new FactoryException($"check telemetry refused: {j.Id} has no live preview");

        var read = Page(args.Get("Read"));
        var proof = Event(args.Get("Event"), args.Get("Writes"));
        var lines = new List<string>();
        var outcome = TelemetryOutcome.Pass;
        var shots = Path.Combine(paths.JobDir(j.Id), "telemetry");
        // The read and the polls take minutes: the board is not held for them.
        session.Unlocked(() =>
        {
            var outs = state.Outputs(j.Target ?? "", Preview.Env(j.Id), ["qa_password"]) ?? throw new FactoryException($"{j.Id}'s preview has no Terraform state");
            // -Read (spec 27): the SRE agent proves the job's own page in place of the template's.
            // trace_resource (spec 42) names the trace page's resource, so it does not go with another page.
            if (read is not null)
                outs = new Dictionary<string, string?>(outs)
                {
                    ["trace_resource"] = PsJsonReader.Is(read.Trim('/'), outs.GetValueOrDefault("trace_page_path")?.Trim('/')) ? outs.GetValueOrDefault("trace_resource") : null,
                    ["trace_page_path"] = read,
                };
            outcome = proof is { } e
                ? telemetry.ProveEvent(outs, Preview.Urls(outs), shots, e.Type, e.Writes, lines)
                : telemetry.Prove(outs, Preview.Urls(outs), shots, lines);
        });
        lines.Add(outcome.ToString());
        return new CommandResult(outcome.Status == "miss" ? 1 : 0, lines, []);
    }

    /// <summary><c>-Event</c> and <c>-Writes</c> (spec 29), checked before anything runs; null for neither.</summary>
    private (string Type, string Writes)? Event(string? type, string? writes)
    {
        if (string.IsNullOrEmpty(type) && string.IsNullOrEmpty(writes)) return null;
        var why = string.IsNullOrEmpty(type) || string.IsNullOrEmpty(writes) ? "-Event and -Writes go together"
            : !EventCheck.IsType(type) ? $"'{type}' is not an event type (<resource>.<past-tense>.v<n>)"
            : EventWrites.Refusal(writes, files.ReadText(writes));
        return why is null ? (type!, Path.GetFullPath(writes!)) : throw new FactoryException($"check telemetry refused: {why}");
    }

    /// <summary>
    /// <c>-Read</c>'s page: <c>.</c> is <c>/</c>, and any other has its leading <c>/</c> added when it has none (<c>notes</c> reads <c>/notes</c>); a drive path,
    /// what Git Bash makes of <c>/notes</c> before the CLI sees it, is refused (contract, "factory check telemetry").
    /// </summary>
    private static string? Page(string? read)
    {
        if (string.IsNullOrEmpty(read)) return null;
        if (read.Length >= 3 && char.IsAsciiLetter(read[0]) && read[1] == ':' && read[2] is '/' or '\\')
            throw new FactoryException($"check telemetry refused: -Read '{read}' is a file path, not a page (Git Bash rewrites a leading /): write it without the /, as -Read notes, or -Read . for the page at /");
        if (read == ".") return "/";
        return read.StartsWith('/') ? read : "/" + read;
    }
}
