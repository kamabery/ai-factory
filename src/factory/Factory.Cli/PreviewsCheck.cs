using Factory.Cli.Abstractions;
using Factory.Store;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>Only while deploys are on: .env has the previews-env settings.</summary>
public sealed class PreviewsCheck(IDotEnv dotEnv) : IDoctorCheck
{
    private const string Fix = $"terraform apply in {PreviewsEnv.InfraDir}, then factory previews-env (docs/DEPLOY.md)";

    public string Name => "previews";

    public DoctorResult? Check()
    {
        if (!Deploys.On(dotEnv)) return null;
        var missing = PreviewsEnv.Settings.Where(s => dotEnv.Get(s) is null).ToList();
        return missing.Count > 0
            ? DoctorResult.Fail($"missing from .env: {string.Join(", ", missing)}", Fix)
            : DoctorResult.Ok($".env has the {PreviewsEnv.Settings.Count} settings");
    }
}
