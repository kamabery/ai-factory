namespace Factory.Core;

/// <summary>One sound message of <c>events/asyncapi.yaml</c>: its CloudEvents type, and its payload's properties with the canonical text of each one's schema.</summary>
internal sealed record EventDeclaration(string Type, IReadOnlyDictionary<string, string> Properties, IReadOnlyList<string> Required)
{
    /// <summary>The record the template's generator makes: <c>todo.completed.v1</c> is <c>TodoCompletedV1</c>.</summary>
    public string ClrName => string.Concat(Type.Split('.', '-').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
}
