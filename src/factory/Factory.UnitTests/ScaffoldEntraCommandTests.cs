using Factory.Cli;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary><c>factory scaffold-entra</c> (contract, "factory commands", spec 28 step 5i): the previews' External tenant in a scaffold's ephemeral tfvars.</summary>
public class ScaffoldEntraCommandTests
{
    private static readonly string Cwd = Path.Combine(Path.GetTempPath(), "scaffold");
    private static readonly string Tfvars = Path.Combine(Cwd, "IaC", "envs", "ephemeral.tfvars");
    private const string Comment = "# The previews' External tenant (factory scaffold-entra; factory/infra/previews: terraform output target_tfvars).";
    private readonly MemoryFiles _files = new();
    private readonly IDotEnv _env = Substitute.For<IDotEnv>();

    public ScaffoldEntraCommandTests()
    {
        _env.Get("FACTORY_ENTRA_TENANT_ID").Returns("t-1");
        _env.Get("FACTORY_ENTRA_SUBDOMAIN").Returns("kamfactorypv");
        _env.Get("FACTORY_ENTRA_USER_FLOW_ID").Returns("f-1");
    }

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var host = new CliEnvironment(new Dictionary<string, string?>(), Cwd, "\n", "/appdata", "/tmp", "/bin");
        var (o, e) = (new StringWriter { NewLine = "\n" }, new StringWriter { NewLine = "\n" });
        var code = new ScaffoldEntraCommand(host, _files, _env).Run(args, TextReader.Null, o, e);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void Is_named_scaffold_entra() =>
        Assert.Equal("scaffold-entra", new ScaffoldEntraCommand(new CliEnvironment(new Dictionary<string, string?>(), "w", "\n", "a", "t", "b"), _files, _env).Name);

    [Fact]
    public void Adds_the_three_ids_after_a_comment_and_keeps_crlf()
    {
        _files.Put(Tfvars, "project_name = \"x\"\r\n\r\ntags = {\r\n  ephemeral = \"true\"\r\n}\r\n");

        var (code, stdout, stderr) = Run();

        Assert.Equal((0, "scaffold-entra: IaC/envs/ephemeral.tfvars set\n", ""), (code, stdout, stderr));
        Assert.Equal("project_name = \"x\"\r\n\r\ntags = {\r\n  ephemeral = \"true\"\r\n}\r\n" + Comment + "\r\n"
            + "entra_external_tenant_id    = \"t-1\"\r\nentra_external_subdomain    = \"kamfactorypv\"\r\nentra_external_user_flow_id = \"f-1\"\r\n",
            _files.Text(Tfvars));
    }

    [Fact]
    public void Replaces_old_ids_and_run_again_changes_nothing()
    {
        _files.Put(Tfvars, "project_name = \"x\"\n  entra_external_subdomain = \"old\"\n");

        Run();
        var once = _files.Text(Tfvars);
        Run();

        Assert.Equal("project_name = \"x\"\n" + Comment + "\n"
            + "entra_external_tenant_id    = \"t-1\"\nentra_external_subdomain    = \"kamfactorypv\"\nentra_external_user_flow_id = \"f-1\"\n", once);
        Assert.Equal(once, _files.Text(Tfvars));
    }

    [Fact]
    public void Without_the_tfvars_it_refuses()
    {
        var (code, stdout, stderr) = Run();

        Assert.Equal((2, ""), (code, stdout));
        Assert.Equal("scaffold-entra refused: no IaC/envs/ephemeral.tfvars here; run it in the scaffold's root after dotnet new\n", stderr);
    }

    [Theory]
    [InlineData("FACTORY_ENTRA_TENANT_ID")]
    [InlineData("FACTORY_ENTRA_SUBDOMAIN")]
    [InlineData("FACTORY_ENTRA_USER_FLOW_ID")]
    public void Without_an_id_in_env_it_refuses_and_writes_nothing(string missing)
    {
        _files.Put(Tfvars, "project_name = \"x\"\n");
        _env.Get(missing).Returns((string?)null);

        var (code, _, stderr) = Run();

        Assert.Equal(2, code);
        Assert.Equal("scaffold-entra refused: .env lacks FACTORY_ENTRA_TENANT_ID, FACTORY_ENTRA_SUBDOMAIN or FACTORY_ENTRA_USER_FLOW_ID (factory previews-env writes them)\n", stderr);
        Assert.Equal("project_name = \"x\"\n", _files.Text(Tfvars));
    }

    [Fact]
    public void Any_argument_is_a_usage_error()
    {
        var (code, _, stderr) = Run("x");

        Assert.Equal((2, "scaffold-entra refused: usage: factory scaffold-entra\n"), (code, stderr));
    }
}
