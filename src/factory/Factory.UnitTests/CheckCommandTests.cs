using Factory.Cli;
using Factory.Core.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary><c>factory check</c>: a standalone command reading one file from the current directory, no board.</summary>
public class CheckCommandTests
{
    private static readonly string Cwd = Path.Combine(Path.GetTempPath(), "job");
    private readonly MemoryFiles _files = new();
    private readonly IGitClient _git = Substitute.For<IGitClient>();

    public CheckCommandTests() => _git.Run(default!, default!).ReturnsForAnyArgs(new GitResult(128, "fatal"));

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var host = new CliEnvironment(new Dictionary<string, string?>(), Cwd, "\n", "/appdata", "/tmp", "/bin");
        var (o, e) = (new StringWriter { NewLine = "\n" }, new StringWriter { NewLine = "\n" });
        var code = new CheckCommand(host, _files, _git).Run(args, TextReader.Null, o, e);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void Is_named_check()
    {
        Assert.Equal("check", new CheckCommand(new CliEnvironment(new Dictionary<string, string?>(), "w", "\n", "a", "t", "b"), _files, _git).Name);
    }

    [Fact]
    public void A_file_that_passes_prints_nothing_and_exits_0()
    {
        _files.Put(Path.Combine(Cwd, "docs", "a.md"), "# Title\n");

        Assert.Equal((0, "", ""), Run("file", "docs/a.md", "--heading", "title"));
    }

    [Fact]
    public void A_failed_check_prints_its_line_on_stdout_and_exits_1()
    {
        Assert.Equal((1, "check failed: docs/a.md does not exist\n", ""), Run("file", "docs/a.md"));
    }

    [Fact]
    public void An_absolute_path_is_read_as_given()
    {
        var abs = Path.Combine(Path.GetTempPath(), "elsewhere.md");
        _files.Put(abs, "hello");

        Assert.Equal(0, Run("file", abs, "--contains", "HELLO").Code);
    }

    [Fact]
    public void Check_flags_reads_the_manifest_and_the_code_under_the_current_directory()
    {
        _files.Put(Path.Combine(Cwd, "flags.json"), "[{ \"key\": \"tags-page\", \"default\": false }]");
        _files.Put(Path.Combine(Cwd, "src", "Api", "Tags.cs"), "await c.GetBooleanValueAsync(\"tags-page\", false);");

        Assert.Equal((0, "", ""), Run("flags", "--flag", "tags-page"));
    }

    [Fact]
    public void Check_flags_reads_only_source_files_outside_build_output_and_packages()
    {
        _files.Put(Path.Combine(Cwd, "flags.json"), "[]");
        var read = "useBooleanFlagValue('x', false)";
        foreach (var skipped in new[] { ".git", "bin", "obj", "node_modules", "dist" })
            _files.Put(Path.Combine(Cwd, "src", skipped, "a.ts"), read);
        _files.Put(Path.Combine(Cwd, "src", "readme.md"), read);
        _files.Put(Path.Combine(Cwd, "src", "web", "Nav.tsx"), "\n" + read);

        Assert.Equal((1, "check failed: flags.json has no 'x', used in src/web/Nav.tsx:2\n", ""), Run("flags"));
    }

    [Fact]
    public void Check_flags_with_no_manifest_says_so_and_passes()
    {
        Assert.Equal((0, "flags: no flags.json, nothing to check\n", ""), Run("flags"));
    }

    private const string EventSpec = "asyncapi: 3.0.0\ncomponents:\n  messages:\n    a.b.v1:\n      headers:\n        properties:\n"
        + "          type: { const: a.b.v1 }\n          source: { const: /x }\n          dataschema: { const: 'urn:x' }\n      payload: { $ref: ./schemas/a.json }\n";

    private void PutEvent(string properties = "{ \"id\": { \"type\": \"string\" } }")
    {
        _files.Put(Path.Combine(Cwd, "events", "asyncapi.yaml"), EventSpec);
        _files.Put(Path.Combine(Cwd, "events", "schemas", "a.json"), $"{{ \"type\": \"object\", \"properties\": {properties} }}");
    }

    private void Git(string args, string answer) =>
        _git.Run(Cwd, Arg.Is<string[]>(a => a != null && string.Join(' ', a) == args)).Returns(new GitResult(0, answer));

    [Fact]
    public void Check_events_reads_the_document_its_schemas_and_the_code()
    {
        PutEvent();
        _files.Put(Path.Combine(Cwd, "src", "A.cs"), "new ABV1(id)");

        Assert.Equal((0, "", ""), Run("events", "--event", "a.b.v1"));
    }

    [Fact]
    public void Check_events_prints_warnings_without_failing()
    {
        PutEvent();

        Assert.Equal((0, "check warning: events/asyncapi.yaml has 'a.b.v1', published and consumed nowhere\n", ""), Run("events"));
    }

    [Fact]
    public void Check_events_with_no_document_says_so_and_passes_unless_an_event_is_named()
    {
        Assert.Equal((0, "events: no events/asyncapi.yaml, nothing to check\n", ""), Run("events"));
        Assert.Equal((1, "check failed: events/asyncapi.yaml does not exist\n", ""), Run("events", "--event", "a.b.v1"));
        Assert.Equal((2, "", "check refused: --event needs a value\n"), Run("events", "--event"));
    }

    [Theory]
    [InlineData("refs/remotes/factory/base")]
    [InlineData("refs/remotes/origin/main")]
    public void Check_events_compares_with_where_the_branch_left_its_base(string reference)
    {
        PutEvent();
        _files.Put(Path.Combine(Cwd, "src", "A.cs"), "new ABV1(id)");
        Git($"rev-parse --verify --quiet {reference}", "tip");
        Git($"merge-base HEAD {reference}", "c0ffee");
        Git("show c0ffee:events/asyncapi.yaml", EventSpec);
        Git("show c0ffee:events/schemas/a.json", "{ \"type\": \"object\", \"properties\": { \"id\": { \"type\": \"string\" }, \"gone\": { \"type\": \"string\" } } }");

        Assert.Equal((1, "check failed: events/asyncapi.yaml breaks 'a.b.v1': 'gone' was removed; a breaking change is a new .v2 message\n", ""), Run("events"));
    }

    [Fact]
    public void A_usage_error_prints_the_refusal_on_stderr_and_exits_2()
    {
        Assert.Equal((2, "", "check refused: no path to check\n"), Run("file"));
    }

    [Fact]
    public void A_check_flags_usage_error_is_refused_with_exit_2()
    {
        Assert.Equal((2, "", "check refused: --flag needs a value\n"), Run("flags", "--flag"));
    }
}
