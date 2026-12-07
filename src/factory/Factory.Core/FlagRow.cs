namespace Factory.Core;

/// <summary>One row deploy step 6a adds (spec 28): <c>PartitionKey</c> the environment, <c>RowKey</c> the flag key, and <c>Enabled</c>.</summary>
public sealed record FlagRow(string Environment, string Key, bool Enabled);
