using Factory.Cli;

namespace Factory.UnitTests;

/// <summary><c>factory scaffold-events</c> (contract, "factory commands", spec 29): <c>include_events</c> in a scaffold's env tfvars.</summary>
public class ScaffoldEventsCommandTests
{
    private static readonly string Cwd = Path.Combine(Path.GetTempPath(), "scaffold");
    private static readonly string Envs = Path.Combine(Cwd, "IaC", "envs");
    private readonly MemoryFiles _files = new();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var host = new CliEnvironment(new Dictionary<string, string?>(), Cwd, "\n", "/appdata", "/tmp", "/bin");
        var (o, e) = (new StringWriter { NewLine = "\n" }, new StringWriter { NewLine = "\n" });
        var command = new ScaffoldEventsCommand(host, _files);
        Assert.Equal("scaffold-events", command.Name);
        return (command.Run(args, TextReader.Null, o, e), o.ToString(), e.ToString());
    }

    [Fact]
    public void Turns_events_on_in_every_env_keeping_line_endings_and_run_again_changes_nothing()
    {
        _files.Put(Path.Combine(Envs, "dev.tfvars"), "location = \"centralus\"\n\n# include_events = false\n  include_events   = false # off\napi_min_replicas = 0\n");
        _files.Put(Path.Combine(Envs, "ephemeral.tfvars"), "location = \"centralus\"\r\n");

        var first = Run();
        var again = Run();

        Assert.Equal((0, "scaffold-events: IaC/envs/dev.tfvars set\nscaffold-events: IaC/envs/ephemeral.tfvars set\n", ""), first);
        Assert.Equal(first, again);
        Assert.Equal("location = \"centralus\"\n\n# include_events = false\ninclude_events = true\napi_min_replicas = 0\n", _files.Text(Path.Combine(Envs, "dev.tfvars")));
        Assert.Equal("location = \"centralus\"\r\ninclude_events = true\r\n", _files.Text(Path.Combine(Envs, "ephemeral.tfvars")));
    }

    [Fact]
    public void An_argument_or_no_env_tfvars_is_refused()
    {
        Assert.Equal((2, "", "scaffold-events refused: no IaC/envs/*.tfvars here; run it in the scaffold's root after dotnet new\n"), Run());
        Assert.Equal((2, "", "scaffold-events refused: usage: factory scaffold-events\n"), Run("on"));
    }
}
