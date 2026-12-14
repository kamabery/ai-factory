using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Cli;

/// <summary>
/// Deploy step 6a (spec 28; contract, "Deploy"). The rows are template A's FlagRegistrar's, written with
/// <c>az storage entity insert --if-exists fail</c>: a row that exists answers "The specified entity already exists" (or <c>EntityAlreadyExists</c>) and is kept, so a
/// value a human set survives. A manifest description rides on the insert, and on a kept row it is merged in alone
/// (<c>az storage entity merge</c>), so it follows the manifest while <c>Enabled</c> is never touched. With no store it skips and never fails; a job's feature then shows its flag's default.
/// </summary>
public sealed class FlagRegister(IFileStore files, IToolRunner tools) : IFlagRegister
{
    private const string NoStore = "no flags_table in IaC/envs/ephemeral.tfvars";

    public FlagRegisterOutcome Register(string clone, List<string> lines)
    {
        if (files.ReadText(Path.Combine(clone, FlagCheck.Manifest)) is not { } manifest) return Skip(lines, "no flags.json");
        if (FlagRegistration.Store(files.ReadText(Path.Combine(clone, "IaC", "envs", "ephemeral.tfvars"))) is not { } store)
            return Skip(lines, NoStore, $"flags register skipped: no flag store ({NoStore})");

        IReadOnlyList<FlagRow> rows;
        try { rows = FlagRegistration.Rows(manifest); }
        catch (FormatException e) { return FlagRegisterOutcome.Failed(e.Message); }

        var (added, kept) = (0, 0);
        foreach (var row in rows)
        {
            var value = row.Enabled ? "true" : "false";
            string[] description = row.Description is { } d ? [$"Description={d}"] : [];
            var r = tools.Az(["storage", "entity", "insert", "--auth-mode", "login", "--account-name", store.Account, "--table-name", store.Name,
                "--entity", $"PartitionKey={row.Environment}", $"RowKey={row.Key}", $"Enabled={value}", "Enabled@odata.type=Edm.Boolean", .. description,
                "--if-exists", "fail", "--only-show-errors", "--output", "none"]);
            if (r.Code == 0)
            {
                added++;
                lines.Add($"flags: added {row.Environment}/{row.Key} = {value}");
            }
            else if (Exists(r))
            {
                kept++;
                if (description.Length == 0)
                {
                    lines.Add($"flags: kept {row.Environment}/{row.Key}");
                    continue;
                }
                // Merge writes only the columns it is given: the description follows the manifest, Enabled stays as a human set it.
                var m = tools.Az(["storage", "entity", "merge", "--auth-mode", "login", "--account-name", store.Account, "--table-name", store.Name,
                    "--entity", $"PartitionKey={row.Environment}", $"RowKey={row.Key}", .. description, "--only-show-errors", "--output", "none"]);
                if (m.Code != 0) return FlagRegisterOutcome.Failed($"az storage entity merge {row.Environment}/{row.Key} failed: {First(m)}");
                lines.Add($"flags: kept {row.Environment}/{row.Key}, description updated");
            }
            else
            {
                return FlagRegisterOutcome.Failed($"az storage entity insert {row.Environment}/{row.Key} failed: {First(r)}");
            }
        }
        lines.Add($"flags: {added} added, {kept} kept in {store.Name}");
        return FlagRegisterOutcome.Pass;
    }

    // The az CLI prints only "ERROR: The specified entity already exists." (J-051, read live); the REST code is kept too.
    private static bool Exists(ToolResult r) =>
        r.Out.Contains("EntityAlreadyExists", StringComparison.Ordinal)
        || r.Out.Contains("The specified entity already exists", StringComparison.OrdinalIgnoreCase);

    private static string First(ToolResult r) =>
        r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? $"exit {r.Code}";

    private static FlagRegisterOutcome Skip(List<string> lines, string reason, string? note = null)
    {
        lines.Add($"flags: skipped: {reason}");
        return FlagRegisterOutcome.Skipped(reason, note);
    }
}
