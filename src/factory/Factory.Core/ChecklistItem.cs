namespace Factory.Core;

/// <summary>One thing the deep review must never skip (contract, "The checklist"). <c>App</c> null is every app.</summary>
public sealed record ChecklistItem(string Name, string LookFor, string? App = null, bool On = true, bool Standard = false, string? By = null, string? Reason = null, string? At = null);
