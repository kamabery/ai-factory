using Factory.Store.Abstractions;

namespace Factory.Store;

/// <summary>Whether the factory evaluates its done jobs (contract, "The factory's evaluation").</summary>
public static class Evals
{
    public const string Setting = "FACTORY_EVALS";

    /// <summary>On unless the setting says <c>off</c>.</summary>
    public static bool On(IDotEnv dotEnv) => !string.Equals(dotEnv.Get(Setting)?.Trim(), "off", StringComparison.OrdinalIgnoreCase);
}
