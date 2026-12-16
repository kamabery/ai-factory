using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.IntegrationTests;

/// <summary>
/// Gate lines run as a program and its arguments with no shell (contract, "Gate"), on every OS; a shell line left from
/// before that rule runs only through the shell FACTORY_GATE_SHELL names.
/// </summary>
public sealed class GateShellTests : IDisposable
{
    private static readonly string CliDll = GitHubStub.RepoFile("artifacts", "bin", "Factory.Cli", "debug", "factory.dll");
    private static readonly string TestHost = GitHubStub.RepoFile("artifacts", "bin", "Factory.TestHost", "debug",
        OperatingSystem.IsWindows() ? "Factory.TestHost.exe" : "Factory.TestHost");

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private GateShell Shell(string? shell = null) =>
        new(Options.Create(new FactoryOptions { GateShell = shell }), new FactoryPaths(
            Options.Create(new FactoryOptions { Home = _dir["state"], Scripts = _dir["scripts"], Templates = _dir["tp"], Cli = CliDll }),
            new GitClient(new ProcessRunner())));

    private ShellResult Run(string line, string? shell = null) => Shell(shell).Run(new GateCommand("g", line), _dir.Path);

    [Fact]
    public void Runs_a_program_from_PATH_in_the_work_dir_with_no_shell_keeping_UTF8_whole()
    {
        // npm and vite write UTF-8 bytes whatever the console's code page; git prints the value as the file has it.
        File.WriteAllText(Path.Combine(_dir.Path, "my gate.cfg"), "[a]\n\tb = built │ ok ✓\n");

        var r = Run("git config --file \"my gate.cfg\" --get a.b");

        Assert.Equal((0, "built │ ok ✓" + Environment.NewLine), (r.Code, r.Out));
    }

    [Fact]
    public void A_program_of_factory_runs_this_CLI_and_both_its_streams_are_kept()
    {
        var failed = Run("factory check file -var-file=envs/ephemeral.tfvars");
        var refused = Run("factory check");

        Assert.Equal((1, "check failed: -var-file=envs/ephemeral.tfvars does not exist" + Environment.NewLine), (failed.Code, failed.Out));
        Assert.Equal(2, refused.Code);
        Assert.StartsWith("check refused: usage: factory check file <path>", refused.Out);
    }

    [Fact]
    public void A_factory_check_flags_gate_line_reads_the_work_dirs_manifest_and_source_on_disk()
    {
        File.WriteAllText(_dir["flags.json"], """[{ "key": "tags-page", "default": false }, { "key": "old-nav", "default": true }]""");
        Directory.CreateDirectory(_dir[Path.Combine("src", "Api")]);
        Directory.CreateDirectory(_dir[Path.Combine("src", "Web", "node_modules", "pkg")]);
        File.WriteAllText(_dir[Path.Combine("src", "Api", "Tags.cs")], "if (await flags.GetBooleanValueAsync(\"tags-page\", false)) { }\n");
        File.WriteAllText(_dir[Path.Combine("src", "Web", "node_modules", "pkg", "x.ts")], "useBooleanFlagValue('old-nav', true)\n");

        var r = Run("factory check flags --flag tags-page --flag beta");

        Assert.Equal((1, "check failed: flags.json has 'old-nav', used nowhere" + Environment.NewLine
            + "check failed: flags.json has no 'beta', which --flag names" + Environment.NewLine), (r.Code, r.Out));
    }

    // Spec 29: one repo, one commit on its base, then each family of failure and the .v2 that fixes the last.
    [Fact]
    public void A_factory_check_events_gate_line_compares_the_work_dir_with_its_base_in_git()
    {
        const string v1 = """{ "type": "object", "required": ["id"], "properties": { "id": { "type": "string" }, "note": { "type": "string" } } }""";
        static string Message(string type) => $"    {type}:\n      headers:\n        properties:\n          type: {{ const: {type} }}\n          source: {{ const: /x }}\n"
            + $"          dataschema: {{ const: 'urn:x:{type}' }}\n      payload: {{ $ref: ./schemas/{type}.json }}\n";
        void Write(string path, string text)
        {
            var file = _dir[Path.Combine(path.Split('/'))];
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }
        void Git(params string[] args) => Assert.Equal(0, new GitClient(new ProcessRunner()).Run(_dir.Path, args).Code);
        const string head = "asyncapi: 3.0.0\ncomponents:\n  messages:\n";
        Write("events/asyncapi.yaml", head + Message("todo.done.v1"));
        Write("events/schemas/todo.done.v1.json", v1);
        Write("src/Done.cs", "new TodoDoneV1(id)");
        Git("init", "-q");
        Git("add", "-A");
        Git("-c", "user.name=t", "-c", "user.email=t@example.com", "commit", "-qm", "base");
        Git("update-ref", "refs/remotes/factory/base", "HEAD");

        var green = Run("factory check events --event todo.done.v1");
        Write("events/schemas/todo.done.v1.json", v1.Replace(", \"note\": { \"type\": \"string\" }", ""));
        Write("src/Done.cs", "new TodoDoneV1(id); Send(\"todo.done.v1\");");
        var broken = Run("factory check events --event todo.done.v2");
        Write("events/schemas/todo.done.v1.json", v1);
        Write("events/schemas/todo.done.v2.json", v1.Replace(", \"note\": { \"type\": \"string\" }", ""));
        Write("events/asyncapi.yaml", head + Message("todo.done.v1") + Message("todo.done.v2"));
        Write("src/Done.cs", "new TodoDoneV1(id); new TodoDoneV2(id);");
        var versioned = Run("factory check events --event todo.done.v2");

        Assert.Equal((0, ""), (green.Code, green.Out));
        Assert.Equal((1, string.Concat(
            "check failed: events/asyncapi.yaml breaks 'todo.done.v1': 'note' was removed; a breaking change is a new .v2 message" + Environment.NewLine,
            "check failed: events/asyncapi.yaml 'todo.done.v1' is written as a string in src/Done.cs:1; use CloudEventTypes" + Environment.NewLine,
            "check failed: events/asyncapi.yaml has no 'todo.done.v2', which --event names" + Environment.NewLine)), (broken.Code, broken.Out));
        Assert.Equal((0, ""), (versioned.Code, versioned.Out));
    }

    [Fact]
    public void A_program_that_cannot_start_fails_the_command_with_127()
    {
        var r = Run("no-such-gate-program --x");

        Assert.Equal(127, r.Code);
        Assert.StartsWith("cannot start 'no-such-gate-program': ", r.Out);
    }

    [Fact]
    public void On_Windows_a_cmd_file_runs_without_its_extension()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "PATHEXT is Windows'");
        File.WriteAllText(Path.Combine(_dir.Path, "gate.cmd"), "@echo from cmd %1\r\n@exit /b 4\r\n");

        var r = Run(Path.Combine(_dir.Path, "gate") + " arg");

        Assert.Equal((4, "from cmd arg"), (r.Code, r.Out.Trim()));
    }

    [Fact]
    public void A_shell_line_without_FACTORY_GATE_SHELL_fails_with_127_saying_how_to_finish_the_job()
    {
        var r = Shell().Run(new GateCommand("ui", "Set-Location src/ui; npm run build"), _dir.Path);

        Assert.Equal((127, "gate line 'ui' needs a shell: set FACTORY_GATE_SHELL to the PowerShell 7 it was written for to finish this job, or discard it and approve a rewritten spec" + Environment.NewLine), (r.Code, r.Out));
    }

    [Fact]
    public void A_shell_line_runs_through_FACTORY_GATE_SHELL_with_a_dotted_name_value_argument_quoted()
    {
        // J-022: PowerShell handed terraform `-var-file=envs/ephemeral` and `.tfvars` as two arguments. The stand-in shell echoes.
        var r = Run("Set-Location IaC; terraform plan -var-file=envs/ephemeral.tfvars", TestHost);

        Assert.Equal((0, "shell: -NoProfile|-Command|Set-Location IaC; terraform plan \"-var-file=envs/ephemeral.tfvars\""), (r.Code, r.Out.Trim()));
    }

    [Fact]
    public void A_gate_shell_that_cannot_start_fails_the_shell_line_with_127()
    {
        var r = Run("Write-Host never", "no-such-gate-shell");

        Assert.Equal(127, r.Code);
        Assert.StartsWith("cannot start the gate shell 'no-such-gate-shell': ", r.Out);
    }

    [Fact]
    public void A_line_that_needs_no_shell_ignores_FACTORY_GATE_SHELL()
    {
        Assert.Equal(0, Run("git --version", "no-such-gate-shell").Code);
    }
}
