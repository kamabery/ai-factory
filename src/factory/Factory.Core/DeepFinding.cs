namespace Factory.Core;

/// <summary>One finding of the deep review, as its JSON schema has it (contract, "The deep review").</summary>
public sealed record DeepFinding(string File, int Line, string Summary, string Scenario, string Fix, bool CausedByDiff, bool NormalUse, string Effect, string Item)
{
    public const string NoHarm = "other";

    /// <summary>Whether it sends the job back (spec 44, S4): this diff does it, to one person using the app normally, and it costs them something.</summary>
    public bool Blocks => CausedByDiff && NormalUse && Effect != NoHarm;
}
