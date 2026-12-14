using System.Text;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <c>factory scaffold-entra</c> (contract, "factory commands", spec 28 step 5i): the scaffold command after
/// <c>aspire-addon add auth</c>. Sets the previews' External tenant in <c>IaC/envs/ephemeral.tfvars</c> under the current
/// directory, from <c>.env</c>. It reads no state, so it runs without the board.
/// </summary>
public sealed class ScaffoldEntraCommand(CliEnvironment host, IFileStore files, IDotEnv dotEnv) : IStandaloneCommand
{
    public string Name => "scaffold-entra";

    public int Run(IReadOnlyList<string> args, TextReader stdin, TextWriter stdout, TextWriter stderr)
    {
        if (args.Count != 0) return Refuse(stderr, "usage: factory scaffold-entra");
        var tfvars = Path.Combine(host.WorkingDirectory, "IaC", "envs", "ephemeral.tfvars");
        if (files.ReadText(tfvars) is not { } text)
            return Refuse(stderr, "no IaC/envs/ephemeral.tfvars here; run it in the scaffold's root after dotnet new");
        var values = ScaffoldEntra.Ids.Select(i => dotEnv.Get(i.Env)).ToList();
        if (values.Any(v => v is null))
            return Refuse(stderr, ".env lacks FACTORY_ENTRA_TENANT_ID, FACTORY_ENTRA_SUBDOMAIN or FACTORY_ENTRA_USER_FLOW_ID (factory previews-env writes them)");
        files.WriteAtomic(tfvars, new UTF8Encoding(false).GetBytes(ScaffoldEntra.Rewrite(text, values!)));
        stdout.WriteLine("scaffold-entra: IaC/envs/ephemeral.tfvars set");
        return 0;
    }

    private static int Refuse(TextWriter stderr, string why)
    {
        stderr.WriteLine($"scaffold-entra refused: {why}");
        return 2;
    }
}
