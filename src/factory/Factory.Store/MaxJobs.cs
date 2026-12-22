using System.Globalization;
using Factory.Store.Abstractions;

namespace Factory.Store;

/// <summary>How many jobs may be in Building at once (contract, "Runner", "How many at once").</summary>
public static class MaxJobs
{
    public const string Setting = "FACTORY_MAX_JOBS";

    /// <summary>1 when unset or not a whole number above 0.</summary>
    public static int Of(string? setting) =>
        int.TryParse(setting, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 1;

    public static int Of(IDotEnv dotEnv) => Of(dotEnv.Get(Setting));
}
