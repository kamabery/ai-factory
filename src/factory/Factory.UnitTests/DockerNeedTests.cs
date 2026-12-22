using Factory.Core;

namespace Factory.UnitTests;

/// <summary>Which gate lines need Docker (contract, "Gate"; spec 38 D1).</summary>
public class DockerNeedTests
{
    private const string Plain = "<Project Sdk=\"Microsoft.NET.Sdk\" />";

    private static readonly Dictionary<string, string> Repo = new()
    {
        ["app.slnx"] = """<Solution><Project Path="tests/app.api.tests/app.api.tests.csproj" /><Project Path="tests/app.apphost.tests/app.apphost.tests.csproj" /></Solution>""",
        ["unit.slnf"] = """{"solution":{"projects":["tests\\app.api.tests\\app.api.tests.csproj"]}}""",
        ["src/app.api/app.api.csproj"] = Plain,
        ["tests/app.api.tests/app.api.tests.csproj"] = Plain,
        ["tests/app.apphost.tests/app.apphost.tests.csproj"] = Plain,
    };

    [Theory]
    [InlineData("dotnet test")]
    [InlineData("dotnet test app.slnx")]
    [InlineData("dotnet test ./app.slnx --no-build -c Release")]
    [InlineData("dotnet test tests")]
    [InlineData("dotnet test tests/app.apphost.tests")]
    [InlineData("dotnet test tests\\app.apphost.tests\\")]
    [InlineData("dotnet test -c Release tests/app.apphost.tests/app.apphost.tests.csproj")]
    [InlineData("dotnet test --project tests/app.apphost.tests")]
    [InlineData("dotnet test app.slnx --filter Category=AppHost")]
    public void A_dotnet_test_that_covers_the_AppHost_tests_needs_Docker(string line) =>
        Assert.Equal("tests/app.apphost.tests/app.apphost.tests.csproj", DockerNeed.Project(line, Repo));

    [Theory]
    [InlineData("dotnet build tests/app.apphost.tests")]
    [InlineData("dotnet test tests/app.api.tests")]
    [InlineData("dotnet test unit.slnf")]
    [InlineData("dotnet test app.slnx --filter Category!=AppHost")]
    [InlineData("dotnet test app.slnx --filter \"Category=Unit\"")]
    [InlineData("npm test")]
    [InlineData("dotnet")]
    [InlineData("")]
    public void Any_other_line_does_not(string line) => Assert.Null(DockerNeed.Project(line, Repo));

    [Fact]
    public void A_project_that_references_Testcontainers_needs_Docker()
    {
        var repo = new Dictionary<string, string>
        {
            ["tests/db.tests/db.tests.csproj"] = """<Project><ItemGroup><PackageReference Include="Testcontainers.PostgreSql" /></ItemGroup></Project>""",
        };
        Assert.Equal("tests/db.tests/db.tests.csproj", DockerNeed.Project("dotnet test", repo));
    }

    [Fact]
    public void A_bare_dotnet_test_runs_the_folders_own_solution()
    {
        var repo = new Dictionary<string, string>(Repo) { ["app.slnx"] = """<Solution><Project Path="tests/app.api.tests/app.api.tests.csproj" /></Solution>""" };
        repo.Remove("unit.slnf");
        Assert.Null(DockerNeed.Project("dotnet test", repo));
    }
}
