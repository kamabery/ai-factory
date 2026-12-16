using System.Text.RegularExpressions;
using Factory.Cli.Abstractions;
using Factory.Core.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>factory scaffold-events</c> (contract, "factory commands", spec 29): the scaffold command after <c>aspire-addon add events</c>.
/// Sets <c>include_events = true</c> in every <c>IaC/envs/*.tfvars</c>, without which the events app refuses to plan. It reads
/// no state, so it runs without the board.
/// </summary>
public sealed partial class ScaffoldEventsCommand(CliEnvironment host, IFileStore files) : IStandaloneCommand
{
    private const string On = "include_events = true";

    public string Name => "scaffold-events";

    public int Run(IReadOnlyList<string> args, TextReader stdin, TextWriter stdout, TextWriter stderr)
    {
        if (args.Count > 0)
        {
            stderr.WriteLine("scaffold-events refused: usage: factory scaffold-events");
            return 2;
        }
        if (Apply(files, host.WorkingDirectory) is not { Count: > 0 } set)
        {
            stderr.WriteLine($"scaffold-events refused: {ScaffoldHostingCommand.NoTfvars}");
            return 2;
        }
        foreach (var path in set) stdout.WriteLine($"scaffold-events: {path} set");
        return 0;
    }

    /// <summary>Turns events on in each <c>IaC/envs/*.tfvars</c> under <paramref name="root"/>; returns their paths, relative with <c>/</c>, in order.</summary>
    public static IReadOnlyList<string> Apply(IFileStore files, string root) => ScaffoldHostingCommand.Rewrite(files, root, text =>
    {
        var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split(nl).ToList();
        if (lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var at = lines.FindIndex(l => Line().IsMatch(l));
        if (at < 0) lines.Add(On);
        else lines[at] = On;
        return string.Join(nl, lines) + nl;
    });

    [GeneratedRegex(@"^\s*include_events\s*=")] private static partial Regex Line();
}
