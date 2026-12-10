using System.Text.Json;
using System.Text.Json.Nodes;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Store;

/// <summary><see cref="IPreviewState"/> through <c>az storage blob download</c> from TF_STATE_ACCOUNT's <c>previews</c> container.</summary>
public sealed class PreviewState(IToolRunner tools, IFileStore files, IDotEnv dotEnv, IOptions<FactoryOptions> factory) : IPreviewState
{
    public IReadOnlyDictionary<string, string?>? Outputs(string target, string environment, IReadOnlyCollection<string> sensitive)
    {
        var account = dotEnv.Get("TF_STATE_ACCOUNT") ?? throw new FactoryException("TF_STATE_ACCOUNT is not set in .env; run factory previews-env");
        var name = $"{Preview.RepoName(target)}/{environment}.tfstate";
        files.EnsureDirectory(factory.Value.TempPath);
        // It holds the preview's secrets, so it is gone again before this returns.
        var temp = Path.Combine(factory.Value.TempPath, $"tmp{Guid.NewGuid():N}.tmp");
        string text;
        try
        {
            var r = tools.Az(["storage", "blob", "download", "--auth-mode", "login", "--account-name", account, "--container-name", "previews",
                "--name", name, "--file", temp, "--no-progress", "--only-show-errors", "--output", "none"]);
            if (r.Code != 0)
            {
                if (r.Out.Contains("BlobNotFound", StringComparison.Ordinal) || r.Out.Contains("The specified blob does not exist", StringComparison.Ordinal)) return null;
                throw new FactoryException($"cannot read Terraform state {name}: {r.Lines.FirstOrDefault(l => l.Length > 0) ?? $"az exited {r.Code}"}");
            }
            text = files.ReadText(temp) ?? throw new FactoryException($"cannot read Terraform state {name}: az downloaded nothing");
        }
        finally { files.DeleteFile(temp); }

        JsonObject? outputs;
        try { outputs = JsonNode.Parse(text)?["outputs"] as JsonObject; }
        catch (JsonException) { throw new FactoryException($"cannot read Terraform state {name}: it is not JSON"); }
        var outs = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, o) in outputs ?? [])
            outs[key] = PsJsonReader.Truthy(o?["sensitive"]) && !sensitive.Contains(key, StringComparer.OrdinalIgnoreCase) ? null : PsJsonReader.Str(o?["value"]);
        return outs;
    }
}
