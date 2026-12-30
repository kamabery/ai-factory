namespace Factory.Core;

/// <summary>What the issue-fixer wrote (contract, "Issues", "A proposal"): a fix; with <c>Ask</c> set, what it needs to know; or with
/// <c>Close</c> set (<c>fixed</c> or <c>dismissed</c>), that there is nothing to change, <c>Fix</c> saying why and <c>Shows</c> what proves it.</summary>
public sealed record IssueProposal(string Fix, IReadOnlyList<string> Changes, string Size, string? Cause = null, string? Belongs = null, string? From = null,
    string? Templates = null, string? Kind = null, string? Person = null, string? Ask = null,
    string? Close = null, string? Shows = null, IReadOnlyList<string>? Unchecked = null,
    string? Cost = null);
