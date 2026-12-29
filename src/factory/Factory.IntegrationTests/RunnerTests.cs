using System.Text.Json.Nodes;
using Factory.Runner;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.IntegrationTests;

/// <summary>The runner's lock on a real disk, and a claude pass through Factory.TestHost's claude fake.</summary>
public sealed class RunnerTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private FactoryPaths Paths(string? scripts = null) =>
        new(Options.Create(new FactoryOptions { Home = _dir["state"], Scripts = scripts ?? _dir["scripts"], Templates = _dir["tp"] }), new GitClient(new ProcessRunner()));

    private sealed class LocalState : IStateSettings
    {
        public bool IsAzure => false;
        public bool SharesFiles => false;
        public string? ContainerUrl => null;
        public long Cap => 0;
        public string? Account => null;
        public string Group => "";
        public bool IsDatabase => false;
        public bool IsSql => false;
        public string? DbPath => null;
        public string? SqlConnection => null;
    }

    private RunnerLock Lock() => new(Paths(), new StateLeases(new LocalState(), null!, null!), Options.Create(new StateOptions()));

    private string LockFile => Path.Combine(_dir["state"], "runner.lock");

    [Fact]
    public void The_lock_holds_this_process_id_refuses_a_second_taker_and_is_gone_once_released()
    {
        var held = Lock().TryTake();

        Assert.NotNull(held);
        Assert.Equal(Environment.ProcessId.ToString(), File.ReadAllText(LockFile));
        Assert.Null(Lock().TryTake());
        held!.Dispose();
        Assert.False(File.Exists(LockFile));
        held.Dispose();
    }

    [Fact]
    public void A_lock_left_by_a_dead_process_is_taken_over_and_one_held_by_a_live_process_is_not()
    {
        Directory.CreateDirectory(_dir["state"]);
        File.WriteAllText(LockFile, "999999");
        using (var taken = Lock().TryTake()) Assert.NotNull(taken);

        File.WriteAllText(LockFile, Environment.ProcessId.ToString());
        Assert.Null(Lock().TryTake());
        Assert.True(File.Exists(LockFile));
    }

    [Fact]
    public void A_claude_pass_streams_every_line_to_the_log_as_utf8_with_its_environment_and_returns_the_result()
    {
        Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", "sk-from-the-runner");
        try
        {
            var options = Options.Create(new RunnerOptions { ClaudeCmd = Fakes.Command("claude", "--stream", "--exit", "1", "--"), DotnetRoot = "dotnet-root" });
            var log = Path.Combine(_dir["state"], "jobs", "J-001", "run-1.jsonl");
            var wt = Directory.CreateDirectory(_dir["wt"]).FullName;

            var paths = new FactoryPaths(Options.Create(new FactoryOptions { Home = _dir["state"], Scripts = _dir["scripts"], Templates = _dir["tp"], Cli = _dir["cli/factory.dll"],
                EnvFile = _dir["repo/.env"] }), new GitClient(new ProcessRunner()));
            var run = new ClaudeRunner(paths, new FileStore(), options)
                .Run("J-001", "/factory:factory run J-001", wt, log, new Dictionary<string, string?> { ["ANTHROPIC_API_KEY"] = null }, "sess-9");

            Assert.Equal((1, 0.25), (run.Code, (double)run.Result!["total_cost_usd"]!));
            // The last rejected event's; the allowed one after it says nothing (spec 38).
            Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1797873600), run.ResetsAt);
            var lines = File.ReadAllLines(log);
            // stdout and stderr are two pipes merged into one log: stdout keeps its order, and where the stderr line
            // falls among it is a race (under load it can come first), which the contract does not promise either way.
            Assert.Equal(["{\"type\":\"system\",\"subtype\":\"init\"}", "{\"type\":\"assistant\",\"text\":\"café ✓\"}"],
                lines.Where(l => l.StartsWith("{\"type\":\"system\"", StringComparison.Ordinal) || l.StartsWith("{\"type\":\"assistant\"", StringComparison.Ordinal)));
            Assert.Contains("warn: from stderr", lines);
            Assert.Contains($"key=[] resume=[sess-9] cwd={wt}", lines);
            // The CLI's folder first, so `factory` is this build's; DOTNET_ROOT only where it was unset.
            var root = Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } r ? r : "dotnet-root";
            Assert.Contains($"path=[{Path.GetFullPath(_dir["cli"])}] root=[{root}]", lines);
            // The agents run `factory` in the target's clone, where no .env is found by walking up: the runner hands
            // its own .env and checkout down, or read-reviews takes deploys for off (local J-037, 2026-11-21).
            Assert.Contains($"env-file=[{_dir["repo/.env"]}] repo=[{Path.GetFullPath(Path.Combine(_dir["scripts"], "..", ".."))}]", lines);
            var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir["state"], "headless-settings.json")))!;
            Assert.Equal("5400000", (string?)settings["env"]!["BASH_MAX_TIMEOUT_MS"]);
        }
        finally { Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", null); }
    }

    // Spec 36: no command to run, one file to write, and a limit on what it may cost.
    [Fact]
    public void The_evaluator_runs_in_the_job_folder_as_its_own_agent_with_four_tools_a_budget_and_one_file_it_may_write()
    {
        var jobDir = Path.Combine(_dir["state"], "jobs", "J-001");
        var ideaDir = Directory.CreateDirectory(Path.Combine(_dir["state"], "ideas", "I-001")).FullName;
        var options = Options.Create(new RunnerOptions { ClaudeCmd = Fakes.Command("claude", "--stream", "--") });

        var paths = new FactoryPaths(Options.Create(new FactoryOptions { Home = _dir["state"], Scripts = _dir["scripts"], Templates = _dir["tp"], Cli = _dir["cli/factory.dll"] }),
            new GitClient(new ProcessRunner()));
        var run = new ClaudeRunner(paths, new FileStore(), options)
            .Evaluate("J-001", "Evaluate J-001", jobDir, ideaDir, Path.Combine(jobDir, "eval-1.jsonl"), new Dictionary<string, string?>());

        Assert.Equal((0, 0.25), (run.Code, (double)run.Result!["total_cost_usd"]!));
        Assert.Contains(File.ReadAllLines(Path.Combine(jobDir, "eval-1.jsonl")), l => l.EndsWith($"cwd={jobDir}", StringComparison.Ordinal));
        var settings = Path.Combine(_dir["state"], "eval-settings.json");
        var root = Path.GetFullPath(Path.Combine(_dir["scripts"], "..", ".."));
        Assert.Equal(["-p", "Evaluate J-001", "--agent", "factory:evaluator", "--plugin-dir", Path.Combine(root, "factory", "plugin"),
            "--tools", "Read,Grep,Glob,Write", "--strict-mcp-config", "--max-budget-usd", "5", "--settings", settings, "--output-format", "stream-json", "--verbose",
            "--permission-mode", "default", "--add-dir", ideaDir], ClaudeRunner.EvaluatorArguments("Evaluate J-001", root, settings, ideaDir));
        var permissions = JsonNode.Parse(File.ReadAllText(settings))!["permissions"]!;
        Assert.Equal([$"Edit({HeadlessSettings.RulePath(jobDir)}/eval.md)"], permissions["allow"]!.AsArray().Select(a => (string?)a));
        Assert.Contains($"Read({HeadlessSettings.RulePath(Path.Combine(root, ".env"))})", permissions["deny"]!.AsArray().Select(a => (string?)a));
    }

    // Spec 46: the clone and its history to read, two files to write, and nothing of the clone's own settings.
    [Fact]
    public void The_issue_fixer_runs_in_the_clone_and_may_write_only_its_proposal_and_spec()
    {
        var clone = Directory.CreateDirectory(Path.Combine(_dir["state"], "clone")).FullName;
        var issueDir = Path.Combine(_dir["state"], "issues", "ISS-1");
        var paths = new FactoryPaths(Options.Create(new FactoryOptions { Home = _dir["state"], Scripts = _dir["scripts"], Templates = _dir["tp"], Cli = _dir["cli/factory.dll"] }),
            new GitClient(new ProcessRunner()));

        var run = new ClaudeRunner(paths, new FileStore(), Options.Create(new RunnerOptions { ClaudeCmd = Fakes.Command("claude", "--stream", "--") }))
            .Propose("ISS-1", "Propose", clone, issueDir, Path.Combine(issueDir, "propose-1.jsonl"), new Dictionary<string, string?>());

        Assert.Equal((0, 0.25), (run.Code, (double)run.Result!["total_cost_usd"]!));
        Assert.Contains(File.ReadAllLines(Path.Combine(issueDir, "propose-1.jsonl")), l => l.EndsWith($"cwd={clone}", StringComparison.Ordinal));
        var args = ClaudeRunner.IssueFixerArguments("Propose", "root", "s.json", issueDir);
        Assert.Equal("factory:issue-fixer|Read,Grep,Glob,Write,Bash||3", string.Join('|', new[] { "--agent", "--tools", "--setting-sources", "--max-budget-usd" }.Select(o => args[args.ToList().IndexOf(o) + 1])));
        var allow = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir["state"], "issue-settings.json")))!["permissions"]!["allow"]!.AsArray().Select(a => (string?)a);
        Assert.Equal(["Bash(git log*)", "Bash(git show*)", "Bash(git blame*)", $"Edit({HeadlessSettings.RulePath(issueDir)}/proposal.md)", $"Edit({HeadlessSettings.RulePath(issueDir)}/spec.md)"], allow);
    }
}
