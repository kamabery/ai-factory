namespace Factory.Core;

/// <summary>What <c>factory check events</c> found: the lines that fail it, and the warnings that do not.</summary>
public sealed record EventCheckResult(IReadOnlyList<string> Failures, IReadOnlyList<string> Warnings);
