using System.Security.Cryptography;
using System.Text;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

public class CanaryCheckTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "canary-fx");
    private static readonly string Scripts = Path.Combine(Root, "repo", "factory", "scripts");
    private static readonly string Templates = Path.Combine(Root, "templates");
    private static readonly string Home = Path.Combine(Root, "home");
    private readonly MemoryFiles _files = new();
    private readonly IDotEnv _env = Substitute.For<IDotEnv>();
    private readonly CanaryCheck _sut;
    private readonly IFactoryPaths _paths = Substitute.For<IFactoryPaths>();

    public CanaryCheckTests()
    {
        var paths = _paths;
        paths.Home.Returns(Home);
        paths.ScriptsDir.Returns(Scripts);
        paths.TemplatesRoot.Returns(Templates);
        foreach (var f in DeployCode) _files.Put(Path.Combine(Root, "repo", f), f + "\r\nline 2\r\n");
        PutPack(Pack, 2026);
        _files.Put(Path.Combine(Templates, "artifacts", "nupkg", "sub", "skipped.nupkg"), "x");
        _env.Get(Arg.Any<string>()).Returns((string?)null);
        _env.Get("GITHUB_OWNER").Returns("me");
        _env.Get("FACTORY_ENTRA_TENANT_ID").Returns("t");
        _env.Get("FACTORY_ENTRA_SUBDOMAIN").Returns("s");
        _env.Get("FACTORY_ENTRA_USER_FLOW_ID").Returns("f");
        _sut = new CanaryCheck(paths, _files, _env);
    }

    // The .NET deploy code, as the fingerprint names it: relative to the factory's own checkout.
    private static readonly string[] DeployCode =
    [
        "src/factory/Factory.Cli/DeployService.cs", "src/factory/Factory.Cli/CanaryService.cs", "src/factory/Factory.Cli/TelemetryProof.cs", "src/factory/Factory.Cli/FlagRegister.cs",
        "src/factory/Factory.Store/PreviewState.cs", "src/factory/Factory.Store/GitHubClient.cs", "src/factory/Factory.Store/ToolRunner.cs",
    ];

    // A template pack as dotnet pack makes one: the templates' files, and NuGet's own metadata, new with each build.
    private static readonly Dictionary<string, string> Pack = new()
    {
        ["content/app/IaC/main.tf"] = "m", ["content/app/IaC/envs/ephemeral.tfvars"] = "e", ["content/app/.github/workflows/deploy.yml"] = "w",
        ["content/app/.github/scripts/x.sh"] = "x", ["content/app/src/Api/Dockerfile"] = "f",
        ["content/app/src/Api/Program.cs"] = "p", ["content/app/IaC/README.md"] = "r", ["content/app/IaC/tests/a.tftest.hcl"] = "t",
        ["content/app/.github/scripts/x.test.sh"] = "s", ["content/app/.github/dependabot.yml"] = "b",
    };

    private void PutPack(Dictionary<string, string> entries, int year)
    {
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in entries.Concat(new Dictionary<string, string>
                     { ["_rels/.rels"] = $"{year}", ["T.nuspec"] = $"{year}", ["[Content_Types].xml"] = $"{year}", [$"package/{year}.psmdcp"] = "x", ["tools/a.pdb"] = $"{year}" }))
            {
                var e = zip.CreateEntry(name);
                e.LastWriteTime = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var w = new StreamWriter(e.Open());
                w.Write(text);
            }
        _files.WriteAtomic(Path.Combine(Templates, "artifacts", "nupkg", "T.1.0.0.nupkg"), ms.ToArray());
    }

    private static string H(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    [Fact]
    public void A_rebuilt_pack_with_nothing_changed_has_the_same_inputs()
    {
        var before = _sut.Inputs();
        var fingerprint = _sut.Fingerprint();

        PutPack(Pack, 2027);

        Assert.Equal(["infra", "templates", "deploy"], before.Keys);
        Assert.Equal(before, _sut.Inputs());
        Assert.Equal(fingerprint, _sut.Fingerprint());
        Assert.StartsWith("sha256:", fingerprint);
    }

    [Theory]
    [InlineData("content/app/IaC/main.tf", true)]
    [InlineData("content/app/IaC/envs/ephemeral.tfvars", true)]
    [InlineData("content/app/.github/workflows/deploy.yml", true)]
    [InlineData("content/app/.github/scripts/x.sh", true)]
    [InlineData("content/app/src/Api/Dockerfile", true)]
    [InlineData("content/app/src/Api/Program.cs", false)]
    [InlineData("content/app/IaC/README.md", false)]
    [InlineData("content/app/IaC/tests/a.tftest.hcl", false)]
    [InlineData("content/app/.github/scripts/x.test.sh", false)]
    [InlineData("content/app/.github/dependabot.yml", false)]
    public void A_changed_template_file_changes_templates_and_only_infrastructure_changes_infra(string entry, bool infra)
    {
        var before = _sut.Inputs();

        PutPack(new(Pack) { [entry] = "changed" }, 2026);

        var after = _sut.Inputs();
        Assert.Equal(infra, before["infra"] != after["infra"]);
        Assert.NotEqual(before["templates"], after["templates"]);
        Assert.Equal(before["deploy"], after["deploy"]);
    }

    [Fact]
    public void Deploy_is_the_deploy_codes_files_with_LF_endings()
    {
        Assert.Equal(H(string.Join("\n", DeployCode.Select(f => $"{f} {H(f + "\nline 2\n")}"))), _sut.Inputs()["deploy"].ToUpperInvariant());
    }

    [Fact]
    public void A_tool_installs_deploy_group_is_its_version_line()
    {
        _paths.IsToolInstall.Returns(true);
        Assert.Equal(H($"factory {CanaryCheck.PackageVersion}"), _sut.Inputs()["deploy"].ToUpperInvariant());
        Assert.Equal(CanaryCheck.PackageVersion, _sut.Version);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("""{"status":"failed"}""", false)]
    [InlineData("""{"status":"retry"}""", true)]
    public void A_retry_is_queued_while_canary_json_says_so(string? json, bool queued)
    {
        if (json is not null) _files.Put(Path.Combine(Home, "canary.json"), json);

        Assert.Equal(queued, _sut.RetryQueued());
    }

    [Fact]
    public void Refuses_without_a_canary_repo_a_bad_scaffold_or_sign_in_ids()
    {
        _env.Get("GITHUB_OWNER").Returns((string?)null);
        Assert.Equal("canary refused: set FACTORY_CANARY_REPO (or GITHUB_OWNER) in .env", Assert.Throws<FactoryException>(_sut.Repo).Message);

        _env.Get("FACTORY_CANARY_REPO").Returns("o/c");
        _env.Get("FACTORY_ENTRA_SUBDOMAIN").Returns((string?)null);
        Assert.StartsWith("canary refused: the canary scaffold has auth, and .env lacks", Assert.Throws<FactoryException>(_sut.Options).Message);

        _env.Get("FACTORY_CANARY_SCAFFOLD").Returns("""{"name":"X"}""");
        Assert.StartsWith("canary refused: FACTORY_CANARY_SCAFFOLD: scaffold name 'X'", Assert.Throws<FactoryException>(_sut.Options).Message);

        _env.Get("FACTORY_CANARY_SCAFFOLD").Returns("""{"name":"x","resource":"X","db":"sqlite","ui":"none"}""");
        Assert.Equal("x", (string?)_sut.Options()["name"]);
    }

    [Fact]
    public void A_tool_install_needs_none_of_the_deploy_codes_sources()
    {
        _paths.IsToolInstall.Returns(true);
        foreach (var f in DeployCode) _files.Remove(Path.Combine(Root, "repo", f));

        Assert.StartsWith("sha256:", _sut.Fingerprint());
    }
}
