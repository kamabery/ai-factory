namespace Factory.Core;

/// <summary>One bullet of an evaluation's <c>## Checklist</c>: <c>add</c>, <c>reword</c> or <c>remove</c>, and why.</summary>
public sealed record ChecklistAdvice(string Change, string Name, bool EveryApp, string? LookFor, string Why);
