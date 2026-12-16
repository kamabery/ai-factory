namespace Factory.Core;

/// <summary><c>factory check events [--event &lt;type&gt;]...</c>, parsed: the types the gate names (a spec's <c>- Events:</c> line).</summary>
public sealed record EventCheckRequest(IReadOnlyList<string> Events)
{
    /// <summary>The arguments after <c>check</c>, starting with <c>events</c>; a usage error is a <see cref="FactoryException"/> with exit 2.</summary>
    public static EventCheckRequest Parse(IReadOnlyList<string> args)
    {
        var events = new List<string>();
        for (var i = 1; i < args.Count; i++)
        {
            if (!args[i].Equals("--event", StringComparison.OrdinalIgnoreCase))
                throw Refused(args[i].StartsWith('-') ? $"unknown option '{args[i]}'" : $"unexpected argument '{args[i]}'");
            if (i + 1 >= args.Count) throw Refused("--event needs a value");
            events.Add(args[++i]);
        }
        return new EventCheckRequest(events);
    }

    private static FactoryException Refused(string reason) => new($"check refused: {reason}", 2);
}
