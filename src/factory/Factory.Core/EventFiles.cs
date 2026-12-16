namespace Factory.Core;

/// <summary>The target's event files at one commit: the text of <c>events/asyncapi.yaml</c>, and a read of another file by its path from the clone's root, null when it is missing.</summary>
public sealed record EventFiles(string Spec, Func<string, string?> Read);
