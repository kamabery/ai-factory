namespace Factory.Core;

/// <summary>
/// The loop towards the job's intent (contract, "Passes"; spec 43): a pass is one round, and the factory starts the next one
/// by itself while passes are left. They count from <c>passFrom</c>, the round the human's last rework started.
/// </summary>
public static class Passes
{
    public const int Default = 5;

    /// <summary>The pass the job is on, from 1.</summary>
    public static int On(Job job) => Math.Max(1, job.Round - From(job) + 1);

    public static bool Left(Job job, int max) => On(job) < max;

    /// <summary>Starts the next round, its reviews pending and no decision; returns its number. The caller moves the job to build.</summary>
    public static int Next(Job job)
    {
        var round = job.Round + 1;
        job.Node["round"] = round;
        Transitions.ResetReviews(job);
        if (job.Node["decision"] is not null) job.Node["decision"] = null;
        return round;
    }

    /// <summary>The flag's detail when the passes ran out: who still asked, and after how many.</summary>
    public static string RanOut(Job job, IEnumerable<string> asked) =>
        $"CHANGES from {string.Join(", ", asked)} after {Count(job)}";

    /// <summary>"1 pass", "5 passes": how many the job has had.</summary>
    public static string Count(Job job) => On(job) == 1 ? "1 pass" : $"{On(job)} passes";

    private static int From(Job job) => PsJsonReader.Int(job.Node["passFrom"]) is var n && n > 0 ? n : 1;
}
