namespace Factory.Core;

/// <summary>What the issue-fixer wrote (contract, "Issues", "A proposal"): a fix, or with <c>Ask</c> set, what it needs to know.</summary>
public sealed record IssueProposal(string Fix, IReadOnlyList<string> Changes, string Size, string? Cause = null, string? Belongs = null, string? From = null,
    string? Templates = null, string? Kind = null, string? Person = null, string? Ask = null);
