using System.Text.Json.Nodes;

namespace Factory.Core;

/// <summary>A done job's evaluation while the factory still owes it: the board's <c>eval</c> (contract, "The factory's evaluation").</summary>
public static class JobEval
{
    public const string Pending = "pending", Running = "running", Failed = "failed";

    /// <summary>A second failure is the last.</summary>
    public const int MaxAttempts = 2;

    /// <summary>How long after a usage limit resets the evaluation is due again.</summary>
    private static readonly TimeSpan AfterReset = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The job whose evaluation is due, oldest first, or null. The runner asks only while none of its own runs, so one still
    /// <c>running</c> was left by a runner that died.
    /// </summary>
    public static string? Next(JsonObject board, DateTimeOffset now) =>
        Queue.UsageLimited(board) ? null : board.Jobs()
            .Where(j => PsJsonReader.Is(j.Stage, Stages.Done) && PsJsonReader.In(Status(j), Pending, Running))
            .Where(j => Iso.Parse(PsJsonReader.Str(j.Node["eval"]!["resetsAt"])) is not { } at || now >= at + AfterReset)
            .OrderBy(j => PsJsonReader.Str(j.Node["eval"]!["at"]), StringComparer.Ordinal).ThenBy(j => j.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault()?.Id;

    public static bool IsFailed(Job job) => PsJsonReader.Is(Status(job), Failed);

    private static string? Status(Job job) => PsJsonReader.Str((job.Node["eval"] as JsonObject)?["status"]);
}
