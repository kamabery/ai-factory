using Factory.Store.Abstractions;

namespace Factory.Store;

/// <summary>Whether the factory deploys previews at all (contract, "Deploy", "On or off").</summary>
public static class Deploys
{
    public const string Setting = "FACTORY_DEPLOYS";

    public static bool On(string? setting) => string.Equals(setting?.Trim(), "on", StringComparison.OrdinalIgnoreCase);

    public static bool On(IDotEnv dotEnv) => On(dotEnv.Get(Setting));
}
