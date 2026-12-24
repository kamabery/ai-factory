using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Factory.Core;
using Factory.Core.Abstractions;
using Factory.Store.Abstractions;

namespace Factory.Store;

/// <summary>
/// The canary's inputs (contract, "Canary", "Inputs"): what the deploy path depends on, hashed, so a deploy can tell
/// whether a canary would prove anything new.
/// </summary>
public sealed partial class CanaryCheck(IFactoryPaths paths, IFileStore files, IDotEnv dotEnv) : ICanary
{
    public bool RetryQueued() =>
        files.ReadText(Path.Combine(paths.Home, "canary.json")) is { } text && PsJsonReader.Is(PsJsonReader.Str(JsonNode.Parse(text)?["status"]), "retry");

    public string Fingerprint() => "sha256:" + Sha(string.Join("\n", Inputs().Select(i => $"{i.Key} {i.Value}")));

    public IReadOnlyDictionary<string, string> Inputs()
    {
        var pack = PackLines();
        return new Dictionary<string, string>
        {
            [Canary.Infra] = Sha(string.Join("\n", pack.Where(e => IsInfra(e.Name)).Select(e => e.Line))),
            [Canary.Templates] = Sha(string.Join("\n", pack.Select(e => e.Line))),
            [Canary.Deploy] = Sha(string.Join("\n", DeployLines())),
        };
    }

    public string Version => PackageVersion;

    private IEnumerable<string> DeployLines()
    {
        // A tool install has no sources: the package version stands for its deploy code (contract, "Canary").
        if (paths.IsToolInstall) return [$"factory {PackageVersion}"];
        // factory/scripts -> factory -> the factory's own checkout, where the deploy code's sources are.
        var root = Path.GetFullPath(Path.Combine(paths.ScriptsDir, "..", ".."));
        return DeployCode.Select(f => $"{f} {HashLf(Path.Combine(root, f))}");
    }

    /// <summary>The template packs' entries by content, sorted: a .nupkg holds its build times, so the file itself says nothing.</summary>
    private List<(string Name, string Line)> PackLines()
    {
        var nupkg = Path.GetFullPath(Path.Combine(paths.TemplatesRoot, "artifacts", "nupkg"));
        var lines = new List<(string Name, string Line)>();
        foreach (var pack in files.Files(nupkg).Where(f => Path.GetDirectoryName(f.Path) == nupkg && f.Path.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase)))
        {
            using var zip = new ZipArchive(new MemoryStream(files.ReadBytes(pack.Path)!), ZipArchiveMode.Read);
            foreach (var e in zip.Entries.Where(e => !NuGetsOwn().IsMatch(e.FullName)))
            {
                using var content = e.Open();
                lines.Add((e.FullName, $"{e.FullName} {Convert.ToHexString(SHA256.HashData(content))}"));
            }
        }
        return [.. lines.OrderBy(l => l.Line, StringComparer.Ordinal)];
    }

    /// <summary>What a deploy runs on (contract, "Canary", "Inputs"): not documentation, not tests.</summary>
    private static bool IsInfra(string entry) => InfraPath().IsMatch(entry) && !NotInfra().IsMatch(entry);

    private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>The package version this build carries, without the source revision after '+'.</summary>
    public static string PackageVersion { get; } =
        (typeof(CanaryCheck).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0").Split('+')[0];

    /// <summary>The deploy path's .NET code (contract, "Canary"): a change to any of it invalidates the last canary.</summary>
    public static readonly IReadOnlyList<string> DeployCode =
    [
        "src/factory/Factory.Cli/DeployService.cs", "src/factory/Factory.Cli/CanaryService.cs", "src/factory/Factory.Cli/TelemetryProof.cs", "src/factory/Factory.Cli/FlagRegister.cs",
        "src/factory/Factory.Store/PreviewState.cs", "src/factory/Factory.Store/GitHubClient.cs", "src/factory/Factory.Store/ToolRunner.cs",
    ];

    // Hashed with LF endings, so a Windows checkout (autocrlf) and a Linux one agree.
    private string HashLf(string path)
    {
        var text = Encoding.UTF8.GetString(files.ReadBytes(path) ?? throw new FactoryException($"Cannot find path '{path}' because it does not exist."));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n"))));
    }

    public string Repo() =>
        dotEnv.Get("FACTORY_CANARY_REPO")
        ?? (dotEnv.Get("GITHUB_OWNER") is { } owner ? $"{owner}/factory-canary" : throw new FactoryException("canary refused: set FACTORY_CANARY_REPO (or GITHUB_OWNER) in .env"));

    public JsonObject Options()
    {
        var sc = dotEnv.Get("FACTORY_CANARY_SCAFFOLD") is { } json
            ? JsonNode.Parse(json) as JsonObject
            : new JsonObject { ["name"] = "canary", ["resource"] = "Item", ["db"] = "postgres", ["ui"] = "react", ["events"] = false, ["auth"] = true };
        if (Scaffold.Error(sc) is { } err) throw new FactoryException($"canary refused: FACTORY_CANARY_SCAFFOLD: {err}");
        if (sc!.ContainsKey("auth") && PsJsonReader.Truthy(sc["auth"]))
        {
            var ids = new JsonObject
            {
                ["entra_external_tenant_id"] = dotEnv.Get("FACTORY_ENTRA_TENANT_ID"),
                ["entra_external_subdomain"] = dotEnv.Get("FACTORY_ENTRA_SUBDOMAIN"),
                ["entra_external_user_flow_id"] = dotEnv.Get("FACTORY_ENTRA_USER_FLOW_ID"),
            };
            if (ids.Any(kv => kv.Value is null))
                throw new FactoryException("canary refused: the canary scaffold has auth, and .env lacks FACTORY_ENTRA_TENANT_ID, FACTORY_ENTRA_SUBDOMAIN or FACTORY_ENTRA_USER_FLOW_ID (factory previews-env writes them)");
            sc["entra"] = ids;
        }
        return sc;
    }

    // Written new by each pack, or by each build.
    [GeneratedRegex(@"^(_rels/|package/|\[Content_Types\]\.xml$|[^/]+\.nuspec$)|\.pdb$", RegexOptions.IgnoreCase)] private static partial Regex NuGetsOwn();

    [GeneratedRegex(@"(^|/)(IaC/|\.github/(workflows|scripts)/|Dockerfile$)")] private static partial Regex InfraPath();

    [GeneratedRegex(@"\.(md|tftest\.hcl|test\.sh)$", RegexOptions.IgnoreCase)] private static partial Regex NotInfra();
}
