using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>
/// <c>factory scaffold-entra</c>'s rewrite (spec 28 step 5i): the previews' External tenant, from <c>.env</c>, in a scaffold's
/// <c>IaC/envs/ephemeral.tfvars</c>, so a target with auth plans its first preview (J-050 failed without it).
/// </summary>
public static partial class ScaffoldEntra
{
    public const string Comment = "# The previews' External tenant (factory scaffold-entra; factory/infra/previews: terraform output target_tfvars).";

    /// <summary>The <c>.env</c> names, in the order of the tfvars variables they fill.</summary>
    public static readonly IReadOnlyList<(string Env, string Variable)> Ids =
    [
        ("FACTORY_ENTRA_TENANT_ID", "entra_external_tenant_id"),
        ("FACTORY_ENTRA_SUBDOMAIN", "entra_external_subdomain"),
        ("FACTORY_ENTRA_USER_FLOW_ID", "entra_external_user_flow_id"),
    ];

    /// <summary>Removes every line that sets one of the ids, and the comment, then adds the comment and the three at the end; keeps CRLF or LF.</summary>
    public static string Rewrite(string text, IReadOnlyList<string> values)
    {
        var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        if (lines is [.., ""]) lines.RemoveAt(lines.Count - 1);
        lines.RemoveAll(l => EntraLine().IsMatch(l) || l.Trim() == Comment);
        var w = Ids.Max(i => i.Variable.Length);
        lines.Add(Comment);
        lines.AddRange(Ids.Select((id, k) => $"{id.Variable.PadRight(w)} = \"{values[k]}\""));
        return string.Join(nl, lines) + nl;
    }

    [GeneratedRegex(@"^\s*entra_external_(tenant_id|subdomain|user_flow_id)\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex EntraLine();
}
