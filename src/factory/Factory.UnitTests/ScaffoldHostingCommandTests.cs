using Factory.Cli;

namespace Factory.UnitTests;

/// <summary><c>factory scaffold-hosting appservice-free</c> (contract, "factory commands"): the hosting lines in a scaffold's env tfvars.</summary>
public class ScaffoldHostingCommandTests
{
    private static readonly string Cwd = Path.Combine(Path.GetTempPath(), "scaffold");
    private static readonly string Envs = Path.Combine(Cwd, "IaC", "envs");
    private const string Comment = "# App Service F1 (factory scaffold-hosting): F1 quota is zero in centralus, eastus and eastus2.";
    private readonly MemoryFiles _files = new();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var host = new CliEnvironment(new Dictionary<string, string?>(), Cwd, "\n", "/appdata", "/tmp", "/bin");
        var (o, e) = (new StringWriter { NewLine = "\n" }, new StringWriter { NewLine = "\n" });
        var code = new ScaffoldHostingCommand(host, _files).Run(args, TextReader.Null, o, e);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void Is_named_scaffold_hosting() =>
        Assert.Equal("scaffold-hosting", new ScaffoldHostingCommand(new CliEnvironment(new Dictionary<string, string?>(), "w", "\n", "a", "t", "b"), _files).Name);

    [Fact]
    public void Replaces_location_and_adds_hosting_after_a_comment_in_every_env()
    {
        _files.Put(Path.Combine(Envs, "dev.tfvars"), "project_name = \"x\"\nenvironment  = \"dev\"\nlocation = \"centralus\"\n\napi_min_replicas = 0\n");
        _files.Put(Path.Combine(Envs, "ephemeral.tfvars"), "project_name = \"x\"\r\n  location   = \"centralus\"\r\ninclude_events = false\r\n");
        _files.Put(Path.Combine(Cwd, "IaC", "main.tf"), "location = \"centralus\"\n");

        var (code, stdout, stderr) = Run("appservice-free");

        Assert.Equal((0, ""), (code, stderr));
        Assert.Equal("scaffold-hosting: IaC/envs/dev.tfvars set\nscaffold-hosting: IaC/envs/ephemeral.tfvars set\n", stdout);
        Assert.Equal($"project_name = \"x\"\nenvironment  = \"dev\"\nlocation = \"westus2\"\n\napi_min_replicas = 0\n{Comment}\nhosting = \"appservice-free\"\n",
            _files.Text(Path.Combine(Envs, "dev.tfvars")));
        Assert.Equal($"project_name = \"x\"\r\nlocation = \"westus2\"\r\ninclude_events = false\r\n{Comment}\r\nhosting = \"appservice-free\"\r\n",
            _files.Text(Path.Combine(Envs, "ephemeral.tfvars")));
        Assert.Equal("location = \"centralus\"\n", _files.Text(Path.Combine(Cwd, "IaC", "main.tf")));
    }

    [Fact]
    public void Run_again_it_changes_nothing_and_a_missing_location_is_added()
    {
        _files.Put(Path.Combine(Envs, "staging.tfvars"), "hosting = \"containerapps\"\n");

        Run("appservice-free");
        var once = _files.Text(Path.Combine(Envs, "staging.tfvars"));
        Run("appservice-free");

        Assert.Equal("hosting = \"appservice-free\"\nlocation = \"westus2\"\n", once);
        Assert.Equal(once, _files.Text(Path.Combine(Envs, "staging.tfvars")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("containerapps")]
    [InlineData("appservice-free extra")]
    public void Anything_but_appservice_free_is_a_usage_error(string line)
    {
        var args = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _files.Put(Path.Combine(Envs, "dev.tfvars"), "location = \"centralus\"\n");

        Assert.Equal((2, "", "scaffold-hosting refused: usage: factory scaffold-hosting appservice-free\n"), Run(args));
        Assert.Equal("location = \"centralus\"\n", _files.Text(Path.Combine(Envs, "dev.tfvars")));
    }

    [Fact]
    public void With_no_env_tfvars_it_is_refused() =>
        Assert.Equal((2, "", "scaffold-hosting refused: no IaC/envs/*.tfvars here; run it in the scaffold's root after dotnet new\n"), Run("appservice-free"));
}
