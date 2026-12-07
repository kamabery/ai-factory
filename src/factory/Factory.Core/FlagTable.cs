namespace Factory.Core;

/// <summary>A preview's flag store (deploy step 6a, spec 28): the storage account's name and the app's table in it.</summary>
public sealed record FlagTable(string Account, string Name);
