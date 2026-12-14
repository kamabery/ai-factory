namespace Factory.Core;

/// <summary>An epic idea's document (contract, "Ideas", "Epics", spec 32): its name and its features in build order.</summary>
public sealed record Epic(string? Name, IReadOnlyList<ProductFeature> Features);
