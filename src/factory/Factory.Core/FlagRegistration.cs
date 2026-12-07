using System.Text.Json;
using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// Deploy step 6a's pure part (contract, "Deploy", spec 28). The store is the <c>flags_table</c> object in the preview's
/// <c>IaC/envs/ephemeral.tfvars</c>, the file its apply reads; the rows are template A's <c>FlagRegistrar</c>'s: each flag on
/// in <c>preview</c> (a job's preview shows its feature) and at its default in every other environment.
/// </summary>
public static partial class FlagRegistration
{
    public const string Preview = "preview";

    /// <summary>The environments a row is added for, as the template's FlagRegistrar has them.</summary>
    public static readonly IReadOnlyList<string> Environments = [Preview, "dev", "staging", "prod"];

    /// <summary>The preview's flag store, or null when the tfvars set no complete <c>flags_table</c> object.</summary>
    public static FlagTable? Store(string? tfvars)
    {
        if (tfvars is null || FlagsTable().Match(tfvars) is not { Success: true } m) return null;
        var body = m.Groups[1].Value;
        var id = AccountId().Match(body);
        var name = TableName().Match(body);
        return id.Success && name.Success ? new FlagTable(id.Groups[1].Value, name.Groups[1].Value) : null;
    }

    /// <summary>The rows for every flag in <paramref name="manifest"/>; a <see cref="FormatException"/> says why it does not parse.</summary>
    public static IReadOnlyList<FlagRow> Rows(string manifest)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(manifest).RootElement; }
        catch (JsonException e) { throw new FormatException($"{FlagCheck.Manifest} is not valid JSON: {e.Message}", e); }
        if (root.ValueKind != JsonValueKind.Array || root.EnumerateArray().Any(f => f.ValueKind != JsonValueKind.Object))
            throw new FormatException($"{FlagCheck.Manifest} is not an array of flags");

        var rows = new List<FlagRow>();
        var n = 0;
        foreach (var flag in root.EnumerateArray())
        {
            n++;
            var key = flag.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            if (string.IsNullOrEmpty(key)) throw new FormatException($"{FlagCheck.Manifest} flag {n} has no key");
            if (!flag.TryGetProperty("default", out var d) || d.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new FormatException($"{FlagCheck.Manifest} flag '{key}' has no boolean default");
            var description = flag.TryGetProperty("description", out var t) && t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString())
                ? t.GetString()
                : null;
            rows.AddRange(Environments.Select(env => new FlagRow(env, key, env == Preview || d.GetBoolean(), description)));
        }
        return rows;
    }

    // A line that starts (after spaces) with flags_table = { ... }: a commented-out line starts with #.
    [GeneratedRegex(@"^[ \t]*flags_table[ \t]*=[ \t]*\{([^}]*)\}", RegexOptions.Multiline)]
    private static partial Regex FlagsTable();

    // The account name is the id's last segment (public cloud, as the template's flags.tf has it).
    [GeneratedRegex(@"storage_account_id\s*=\s*""/subscriptions/[^""/]+/resourceGroups/[^""/]+/providers/Microsoft\.Storage/storageAccounts/([a-z0-9]{3,24})""")]
    private static partial Regex AccountId();

    [GeneratedRegex(@"(?<!\w)name\s*=\s*""([^""]+)""")]
    private static partial Regex TableName();
}
