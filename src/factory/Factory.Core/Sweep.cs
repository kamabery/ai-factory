using System.Globalization;

namespace Factory.Core;

/// <summary>
/// deploy.ps1's Destroy-Running and Sweep-Due: which previews <c>sweep</c> tears down (contract, "Deploy"). A finished
/// job's preview is swept, and one past its 24 hours while its job waits for a human. Any other job's next deploy
/// applies over its preview, and a destroy there is the J-022 race.
/// </summary>
public static class Sweep
{
    /// <summary>A preview whose destroy failed this many times waits for the human.</summary>
    public const int MaxFailures = 5;

    /// <summary>True while a destroy that started at <paramref name="startedAt"/> may still be running.</summary>
    public static bool DestroyRunning(string? startedAt, DateTimeOffset now, int staleMinutes) =>
        !string.IsNullOrEmpty(startedAt)
        && DateTimeOffset.Parse(startedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal).AddMinutes(staleMinutes) > now;

    /// <summary>Whether a job in this stage has outlived its preview: it is over, or it waits for a human past the preview's time.</summary>
    public static bool Outlived(string? stage, string? destroyAt, DateTimeOffset now) =>
        PsJsonReader.In(stage, Stages.Done, Stages.Discarded)
        || (PsJsonReader.In(stage, Stages.Blocked, Stages.Ready)
            && DateTimeOffset.TryParse(destroyAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && at <= now);

    /// <summary>Whether sweep should start a destroy for a preview in this state.</summary>
    public static bool Due(string? status, string? startedAt, int failures, DateTimeOffset now, int staleMinutes)
    {
        if (status is null || PsJsonReader.Is(status, "down") || failures >= MaxFailures) return false;
        return !(PsJsonReader.Is(status, "destroying") && DestroyRunning(startedAt, now, staleMinutes));
    }
}
