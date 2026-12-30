namespace Factory.Core;

/// <summary>One bullet of an evaluation's <c>## Issues</c> (contract, "Issues"): a match when <c>Id</c> is given, else a new issue. <c>Serious</c> is why it cannot wait for its third job.</summary>
public sealed record IssueAdvice(string Here, string? Id = null, string? Kind = null, string? Title = null, string? What = null, string? Cause = null, string? Belongs = null,
    string? Serious = null);
