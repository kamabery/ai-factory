namespace Factory.Core;

/// <summary>What a canary run for a job answered (contract, "Canary", "When one runs"): its first error and its log's name.</summary>
public sealed record CanaryVerdict(bool Ok, string? Error = null, string? Log = null);
