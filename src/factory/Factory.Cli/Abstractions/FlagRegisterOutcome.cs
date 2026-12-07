namespace Factory.Cli.Abstractions;

/// <summary>
/// Deploy step 6a's result (spec 28): <c>pass</c>, <c>skipped</c> (with the reason) or <c>failed</c> (with why). <c>Note</c> is
/// the <c>note</c> event a pass of the attempt appends: only flags with no store to register them in have one.
/// </summary>
public sealed record FlagRegisterOutcome(string Status, string? Reason, string? Note = null)
{
    public static FlagRegisterOutcome Pass { get; } = new("pass", null);
    public static FlagRegisterOutcome Skipped(string reason, string? note = null) => new("skipped", reason, note);
    public static FlagRegisterOutcome Failed(string why) => new("failed", why);
}
