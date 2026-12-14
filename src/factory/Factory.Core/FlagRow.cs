namespace Factory.Core;

/// <summary>One row deploy step 6a adds (spec 28): <c>PartitionKey</c> the environment, <c>RowKey</c> the flag key, <c>Enabled</c>, and the manifest's
/// <c>Description</c> when it has one (flagboard shows it, step 5g).</summary>
public sealed record FlagRow(string Environment, string Key, bool Enabled, string? Description = null);
