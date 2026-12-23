using System.Globalization;
using System.Text.Json.Nodes;
using Factory.Core;

namespace Factory.Cli;

/// <summary>What an evaluation cost, over every attempt.</summary>
public static class EvalCost
{
    /// <summary><paramref name="before"/> plus a <c>-Cost</c> value; null when there is neither.</summary>
    public static double? Sum(JsonNode? before, string add)
    {
        if (add.Length == 0) return before is JsonValue only ? PsJsonReader.Number(only) : null;
        if (!double.TryParse(add, NumberStyles.Float, CultureInfo.InvariantCulture, out var usd)) throw new FactoryException($"'{add}' is not a cost in USD");
        return Math.Round((before is JsonValue b ? PsJsonReader.Number(b) : 0) + usd, 4);
    }
}
