namespace Factory.Cli.Abstractions;

/// <summary>The telemetry proof's result: <c>pass</c>, <c>miss</c> (with why) or <c>skipped</c> (with the reason).</summary>
public sealed record TelemetryOutcome(string Status, string? Reason)
{
    public static TelemetryOutcome Pass { get; } = new("pass", null);
    public static TelemetryOutcome Miss(string why) => new("miss", why);
    public static TelemetryOutcome Skipped(string reason) => new("skipped", reason);

    /// <summary>The CLI's last line: <c>telemetry: pass</c>, <c>telemetry: miss: &lt;why&gt;</c> or <c>telemetry: skipped: &lt;reason&gt;</c>.</summary>
    public override string ToString() => Reason is null ? $"telemetry: {Status}" : $"telemetry: {Status}: {Reason}";
}
