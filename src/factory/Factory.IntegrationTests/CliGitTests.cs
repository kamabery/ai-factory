using System.Text.Json.Nodes;
using Factory.Cli;

namespace Factory.IntegrationTests;

/// <summary>checkout, gate-check, gate, publish and merge end to end, in process, against github-stub.ps1 and real git.</summary>
[Collection(GitHubStubCollection.Name)]
public sealed class CliGitTests(GitHubStub gh) : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _repo = "test/git-" + Guid.NewGuid().ToString("N")[..8];

    public void Dispose() => _dir.Dispose();

    private string Home => _dir["state"];
    private string Wt => Path.Combine(_dir["work"], "jobs", "J-001");

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var env = new Dictionary<string, string?>
        {
            ["FACTORY_HOME"] = Home, ["FACTORY_ENV_FILE"] = gh.EnvFile(_dir), ["FACTORY_WORK"] = _dir["work"], ["FACTORY_SECRET_DIR"] = _dir["secrets"], ["FACTORY_LOCAL_DIR"] = _dir["local"],
            ["FACTORY_SCRIPTS"] = GitHubStub.RepoFile("factory", "scripts"),
        };
        var stdout = new StringWriter { NewLine = "\n" };
        var stderr = new StringWriter { NewLine = "\n" };
        var code = CliHost.Run(args, env, _dir.Path, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private JsonObject Job => JsonNode.Parse(File.ReadAllText(Path.Combine(Home, "board.json")))!["jobs"]![0]!.AsObject();

    private static string Git(string dir, params string[] args) => new Factory.Store.GitClient(new Factory.Store.ProcessRunner()).Run(dir, args).Out;

    /// <summary>A job in <paramref name="stage"/> on the stub's repo, its spec's gate one command, run with no shell.</summary>
    private void Board(string stage, string gate = "factory check file feature.txt --contains work")
    {
        Directory.CreateDirectory(Path.Combine(Home, "jobs", "J-001"));
        File.WriteAllText(Path.Combine(Home, "jobs", "J-001", "spec.md"), $"# Spec: Ship it\n\n## Target\n- Repo: {_repo}\n\n## Gate\n- build: `{gate}`\n");
        File.WriteAllText(Path.Combine(Home, "board.json"), new JsonObject
        {
            ["version"] = 2, ["ideas"] = new JsonArray(),
            ["jobs"] = new JsonArray(new JsonObject
            {
                ["id"] = "J-001", ["idea"] = null, ["kind"] = "feature", ["title"] = "Ship it", ["stage"] = stage, ["round"] = 1, ["target"] = _repo,
                ["pr"] = null, ["gate"] = null, ["flag"] = null, ["merged"] = null, ["history"] = new JsonArray(),
            }),
        }.ToJsonString());
    }

    private void SetStage(string stage)
    {
        var board = JsonNode.Parse(File.ReadAllText(Path.Combine(Home, "board.json")))!;
        board["jobs"]![0]!["stage"] = stage;
        File.WriteAllText(Path.Combine(Home, "board.json"), board.ToJsonString());
    }

    [Fact]
    public void Checkout_gate_publish_and_merge_land_the_work_on_main_and_leave_no_token_on_disk()
    {
        gh.NewRemote(_repo, _dir);
        Board("build");

        Assert.Equal((0, Wt + "\n", ""), Run("checkout", "J-001"));
        Assert.Equal("factory/J-001", Git(Wt, "branch", "--show-current"));
        Assert.Equal(Git(Wt, "rev-parse", "origin/main"), Git(Wt, "rev-parse", "refs/remotes/factory/base"));
        Assert.Equal(Git(Wt, "rev-parse", "HEAD"), (string?)Job["roundStart"]);

        File.WriteAllText(Path.Combine(Wt, "feature.txt"), "work\n");
        Git(Wt, "add", "-A");
        Git(Wt, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "work");
        var head = Git(Wt, "rev-parse", "HEAD");

        var check = Run("gate-check", "J-001");
        Assert.Equal(0, check.Code);
        Assert.Contains("exit 0\n", check.Out);
        Assert.Contains($"exit 0 (cached at {head[..7]})", Run("gate-check", "J-001").Out);

        SetStage("gate");
        Assert.Equal((0, "", ""), Run("gate", "J-001"));
        Assert.Equal(("ready", head), ((string?)Job["stage"], (string?)Job["gate"]!["sha"]));
        Assert.Contains("## build: factory check file feature.txt --contains work", File.ReadAllText(Path.Combine(Home, "jobs", "J-001", "gate.log")));

        var (code, url, _) = Run("publish", "J-001");
        Assert.Equal(0, code);
        Assert.EndsWith("/pull/1\n", url);

        Assert.Equal((0, "", ""), Run("merge", "J-001"));
        var bare = Path.Combine(gh.GitBase, _repo + ".git");
        Assert.Equal("work", Git(bare, "show", "main:feature.txt"));
        Assert.Equal(("done", Git(bare, "rev-parse", "main")), ((string?)Job["stage"], (string?)Job["merged"]!["sha"]));
        Assert.Equal(["feature.txt"], Job["merged"]!["added"]!.AsArray().Select(p => (string?)p));
        Assert.False(Directory.Exists(Wt));
        Assert.Empty(Git(bare, "branch", "--list", "factory/J-001"));
        Assert.All(gh.Requests(_repo), r => Assert.StartsWith(GitHubStub.InstallationAuth, (string?)r["auth"], StringComparison.Ordinal));
        foreach (var f in Directory.EnumerateFiles(Home, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain("ghs_", File.ReadAllText(f));
    }

    [Fact]
    public void A_red_gate_lands_in_ready_flagged_and_merge_refuses_it()
    {
        gh.NewRemote(_repo, _dir);
        Board("build", "factory check file missing.txt");
        Run("checkout", "J-001");
        File.WriteAllText(Path.Combine(Wt, "feature.txt"), "work\n");
        Git(Wt, "add", "-A");
        Git(Wt, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "work");
        SetStage("gate");

        Assert.Equal((1, "", ""), Run("gate", "J-001"));
        Assert.Equal(("ready", "gate-failed", 1), ((string?)Job["stage"], (string?)Job["flag"]!["reason"], (int?)Job["gate"]!["build"]));

        Assert.Equal((1, "", "factory: merge refused: gate red\n"), Run("merge", "J-001"));
        Assert.Null(Job["merged"]);
    }

    /// <summary>J-001 in ready with feature.txt committed and its gate green, then a commit that lands on main without it.</summary>
    private string ReadyThenMainMoves(string gate, Action<GitRepo> change)
    {
        gh.NewRemote(_repo, _dir);
        Board("build", gate);
        Run("checkout", "J-001");
        File.WriteAllText(Path.Combine(Wt, "feature.txt"), "work\n");
        Git(Wt, "add", "-A");
        Git(Wt, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "work");
        SetStage("gate");
        Assert.Equal((0, "", ""), Run("gate", "J-001"));

        var bare = Path.Combine(gh.GitBase, _repo + ".git");
        var other = new GitRepo(_dir["other"]);
        other.Git("pull", "-q", bare, "main");
        change(other);
        other.Git("push", "-q", bare, "HEAD:main");
        return bare;
    }

    [Fact]
    public void Merge_brings_a_moved_main_in_and_gates_the_two_together()
    {
        var bare = ReadyThenMainMoves("factory check file feature.txt --contains work", o => o.Commit("other job", ("other.txt", "other\n")));
        var gated = (string?)Job["gate"]!["sha"];

        Assert.Equal((0, "", ""), Run("merge", "J-001"));

        Assert.NotEqual(gated, (string?)Job["gate"]!["sha"]);
        Assert.Equal(("work", "other"), (Git(bare, "show", "main:feature.txt"), Git(bare, "show", "main:other.txt")));
        // What the gate passed is what landed.
        Assert.Equal(Git(bare, "rev-parse", (string?)Job["gate"]!["sha"] + "^{tree}"), Git(bare, "rev-parse", "main^{tree}"));
        Assert.Equal(["feature.txt"], Job["merged"]!["added"]!.AsArray().Select(p => (string?)p));
    }

    [Fact]
    public void Two_changes_that_merge_cleanly_but_fail_together_do_not_land()
    {
        // Green on the job's own branch; the other job removes the file the gate needs.
        var bare = ReadyThenMainMoves("factory check file README.md", o => { o.Git("rm", "-q", "README.md"); o.Commit("other job", ("other.txt", "other\n")); });
        var main = Git(bare, "rev-parse", "main");

        Assert.Equal((1, "", "factory: merge refused: gate red\n"), Run("merge", "J-001"));

        Assert.Equal(("ready", "gate-failed"), ((string?)Job["stage"], (string?)Job["flag"]!["reason"]));
        Assert.Equal(main, Git(bare, "rev-parse", "main"));
    }

    [Fact]
    public void A_moved_main_that_conflicts_leaves_the_job_in_ready_and_its_work_dir_clean()
    {
        ReadyThenMainMoves("factory check file feature.txt", o => o.Commit("other job", ("feature.txt", "theirs\n")));
        var head = Git(Wt, "rev-parse", "HEAD");

        Assert.Equal((1, "", "factory: merge blocked: conflicts with main\n"), Run("merge", "J-001"));

        Assert.Equal("conflicts with main in feature.txt; Rework it, and the builder merges main first", (string?)Job["flag"]!["detail"]);
        Assert.Equal((head, ""), (Git(Wt, "rev-parse", "HEAD"), Git(Wt, "status", "--porcelain")));
    }
}
