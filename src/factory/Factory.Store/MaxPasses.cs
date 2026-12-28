using System.Globalization;
using Factory.Core;
using Factory.Store.Abstractions;

namespace Factory.Store;

/// <summary>How many passes a job gets at its intent before it comes to the human (contract, "Passes"; spec 43).</summary>
public static class MaxPasses
{
    public const string Setting = "FACTORY_MAX_PASSES";

    /// <summary>5 when unset or not a whole number above 0.</summary>
    public static int Of(string? setting) =>
        int.TryParse(setting, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : Passes.Default;

    public static int Of(IDotEnv dotEnv) => Of(dotEnv.Get(Setting));
}
