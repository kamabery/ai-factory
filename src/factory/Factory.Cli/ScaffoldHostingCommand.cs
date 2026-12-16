using System.Text;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>factory scaffold-hosting appservice-free</c> (contract, "factory commands"): a scaffold's last command when its options
/// say <c>hosting: appservice-free</c>. Sets hosting and location in every <c>IaC/envs/*.tfvars</c> under the current
/// directory. It reads no state, so it runs without the board.
/// </summary>
public sealed class ScaffoldHostingCommand(CliEnvironment host, IFileStore files) : IStandaloneCommand
{
    public const string NoTfvars = "no IaC/envs/*.tfvars here; run it in the scaffold's root after dotnet new";

    public string Name => "scaffold-hosting";

    public int Run(IReadOnlyList<string> args, TextReader stdin, TextWriter stdout, TextWriter stderr)
    {
        if (args is not [ScaffoldHosting.AppServiceFree])
        {
            stderr.WriteLine("scaffold-hosting refused: usage: factory scaffold-hosting appservice-free");
            return 2;
        }
        if (Apply(files, host.WorkingDirectory) is not { Count: > 0 } set)
        {
            stderr.WriteLine($"scaffold-hosting refused: {NoTfvars}");
            return 2;
        }
        foreach (var path in set) stdout.WriteLine($"scaffold-hosting: {path} set");
        return 0;
    }

    /// <summary>Rewrites each <c>IaC/envs/*.tfvars</c> under <paramref name="root"/>; returns their paths, relative with <c>/</c>, in order.</summary>
    public static IReadOnlyList<string> Apply(IFileStore files, string root) => Rewrite(files, root, ScaffoldHosting.Rewrite);

    /// <summary>Puts <paramref name="rewrite"/> through each <c>IaC/envs/*.tfvars</c> under <paramref name="root"/>; returns their paths as <see cref="Apply"/> does.</summary>
    internal static IReadOnlyList<string> Rewrite(IFileStore files, string root, Func<string, string> rewrite)
    {
        var envs = Path.Combine(root, "IaC", "envs");
        var tfvars = files.Files(envs)
            .Select(f => f.Path)
            .Where(p => string.Equals(Path.GetDirectoryName(p), envs, StringComparison.OrdinalIgnoreCase)
                        && p.EndsWith(".tfvars", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToList();
        foreach (var p in tfvars)
            files.WriteAtomic(p, new UTF8Encoding(false).GetBytes(rewrite(files.ReadText(p) ?? "")));
        return [.. tfvars.Select(p => Path.GetRelativePath(root, p).Replace('\\', '/'))];
    }
}
