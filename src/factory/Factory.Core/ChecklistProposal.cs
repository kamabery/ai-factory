namespace Factory.Core;

/// <summary>An evaluation's reword or removal, waiting for a human (contract, "The checklist"). <c>LookFor</c> is a reword's new line.</summary>
public sealed record ChecklistProposal(string Id, string Change, string Name, string? LookFor, string Reason, string By, string At);
