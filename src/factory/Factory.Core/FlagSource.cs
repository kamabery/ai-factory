namespace Factory.Core;

/// <summary>A source file <c>factory check flags</c> scans: its path from the clone's root, with <c>/</c>, and its text.</summary>
public sealed record FlagSource(string Path, string Text);
