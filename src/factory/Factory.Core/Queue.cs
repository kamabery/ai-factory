using System.Globalization;
using System.Text.Json.Nodes;

namespace Factory.Core;

/// <summary>The Approved queue: as many jobs build at once as the board allows, oldest approval first (contract, "Runner").</summary>
public static class Queue
{
    /// <summary>Whether as many jobs are in Building as may be (contract, "Runner", "How many at once").</summary>
    static bool Full(JsonObject board, int maxJobs) => board.Jobs().Count(j => PsJsonReader.In(j.Stage, Stages.Building)) >= maxJobs;

    /// <summary>A usage limit holds for every job until the human resumes the one it stopped.</summary>
    public static bool UsageLimited(JsonObject board) => board.Jobs().Any(j => PsJsonReader.Is(j.Flag?.Reason, "usage-limit"));

    /// <summary>The queue: approved jobs, and any an older factory left in <c>canary</c> (spec 41), oldest approval first.</summary>
    static IEnumerable<Job> Waiting(JsonObject board) => board.Jobs()
        .Where(j => PsJsonReader.In(j.Stage, Stages.Approved, Stages.Canary))
        .OrderBy(j => j.ApprovedAt, StringComparer.OrdinalIgnoreCase)
        .ThenBy(j => j.Id, StringComparer.OrdinalIgnoreCase);

    /// <summary>factory.ps1's Next-Runnable: the queue's head, what <c>next</c> prints, or null for nothing.</summary>
    public static Job? NextRunnable(JsonObject board, int maxJobs = 1) =>
        Full(board, maxJobs) || UsageLimited(board) ? null : Waiting(board).FirstOrDefault();

    /// <summary>Whether the runner may take <paramref name="job"/>: it heads the queue.</summary>
    public static bool IsNext(JsonObject board, Job job, int maxJobs = 1) => PsJsonReader.Is(NextRunnable(board, maxJobs)?.Id, job.Id);

    /// <summary>
    /// Whether <c>sweep</c> starts a destroy for a preview in this state (contract, "Deploy"): not when it is
    /// down, has failed five times (that waits for the human), or a destroy started under
    /// <paramref name="staleMinutes"/> ago may still be running.
    /// </summary>
    public static bool SweepDue(string? status, string? startedAt, int failures, DateTimeOffset now, int staleMinutes)
    {
        if (status is null || PsJsonReader.Is(status, "down") || failures >= 5) return false;
        return !(PsJsonReader.Is(status, "destroying") && DestroyRunning(startedAt, now, staleMinutes));
    }

    static bool DestroyRunning(string? startedAt, DateTimeOffset now, int staleMinutes) =>
        !string.IsNullOrEmpty(startedAt) &&
        DateTimeOffset.Parse(startedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal).AddMinutes(staleMinutes) > now;
}
