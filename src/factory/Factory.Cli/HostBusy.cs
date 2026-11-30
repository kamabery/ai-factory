using System.Globalization;
using System.Text.Json.Nodes;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// The host's busy guard (contract, "Host", Busy): a building job, the canary, a live runner, then a live idea turn. Read
/// with the board lock taken and released at once; nothing is changed.
/// </summary>
public sealed class HostBusy(IFactoryStore store, IFileStore files, IFactoryPaths paths, IPidProbe pids) : IHostBusy
{
    public string? Holder()
    {
        using (var session = store.Open())
        {
            if (session.Board.Jobs().FirstOrDefault(j => PsJsonReader.In(j.Stage, Stages.Building)) is { } job)
                return $"{job.Id} is building";
        }
        if (files.ReadText(Path.Combine(paths.Home, "canary.json")) is { } text && JsonNode.Parse(text) is JsonObject c
            && PsJsonReader.Is(PsJsonReader.Str(c["status"]), "running"))
            return "the canary is running";
        if (Live(Path.Combine(paths.Home, "runner.lock"))) return "the runner is draining the queue";
        var sessions = Path.Combine(paths.Home, "sessions");
        foreach (var f in files.Files(sessions).Where(f => Path.GetFileName(f.Path) == "turn.lock").OrderBy(f => f.Path, StringComparer.Ordinal))
            if (Live(f.Path)) return $"{Path.GetFileName(Path.GetDirectoryName(f.Path))} has a turn running";
        return null;
    }

    private bool Live(string lockFile) =>
        files.ReadText(lockFile) is { } text
        && int.TryParse(text.Split('\n')[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)
        && pid > 0 && pids.IsAlive(pid);
}
