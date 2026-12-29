namespace Factory.Core;

/// <summary>The checklist the factory ships with (spec 44, S6). The person's and the evaluations' changes are state, not this file.</summary>
public static class StandardChecklist
{
    public static readonly IReadOnlyList<ChecklistItem> Items =
    [
        Item("lost-input", "A save, refresh or error that drops what the user typed"),
        Item("dead-end", "A state the user can reach and not leave, or an item they can no longer open"),
        Item("late-answer", "A slow response that changes something the user has since moved on from"),
        Item("keyboard", "Esc, Enter or Tab that does nothing, or the wrong thing, where the user is typing"),
        Item("concurrency", "Two requests or instances changing the same row or file with no guard"),
        Item("retry-safety", "A handler or job that does its work twice when it is retried"),
        Item("data-migration", "A migration that loses data, or breaks the version still running"),
        Item("error-handling", "An exception swallowed, or a failure shown as success"),
        Item("async", "A blocking wait on async code, or a cancellation token not passed on"),
        Item("query-cost", "A query per row"),
        Item("contract-break", "An API or event changed in a way that breaks its callers"),
    ];

    private static ChecklistItem Item(string name, string lookFor) => new(name, lookFor, Standard: true);
}
