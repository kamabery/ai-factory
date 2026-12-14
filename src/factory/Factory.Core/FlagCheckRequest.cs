namespace Factory.Core;

/// <summary><c>factory check flags [--flag &lt;key&gt;]...</c>, parsed: the keys the gate names (a spec's <c>- Flag:</c> line).</summary>
public sealed record FlagCheckRequest(IReadOnlyList<string> Flags)
{
    /// <summary>The arguments after <c>check</c>, starting with <c>flags</c>; a usage error is a <see cref="FactoryException"/> with exit 2.</summary>
    public static FlagCheckRequest Parse(IReadOnlyList<string> args)
    {
        var flags = new List<string>();
        for (var i = 1; i < args.Count; i++)
        {
            if (!args[i].Equals("--flag", StringComparison.OrdinalIgnoreCase))
                throw Refused(args[i].StartsWith('-') ? $"unknown option '{args[i]}'" : $"unexpected argument '{args[i]}'");
            if (i + 1 >= args.Count) throw Refused("--flag needs a value");
            flags.Add(args[++i]);
        }
        return new FlagCheckRequest(flags);
    }

    private static FactoryException Refused(string reason) => new($"check refused: {reason}", 2);
}
