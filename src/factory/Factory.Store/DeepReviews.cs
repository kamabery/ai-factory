using Factory.Store.Abstractions;

namespace Factory.Store;

/// <summary>Whether the board's jobs get a deep review (contract, "The deep review").</summary>
public static class DeepReviews
{
    public const string Setting = "FACTORY_DEEP_REVIEW";

    /// <summary>On unless the setting says <c>off</c>.</summary>
    public static bool On(IDotEnv dotEnv) => !string.Equals(dotEnv.Get(Setting)?.Trim(), "off", StringComparison.OrdinalIgnoreCase);
}
