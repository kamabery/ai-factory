using System.Text.Json.Nodes;
using Factory.Cli;

namespace Factory.IntegrationTests;

/// <summary>read-reviews, deep-review and what they leave, end to end: the real CLI, git and state files, a stand-in for claude (spec 44).</summary>
public sealed class CliDeepReviewTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Home => _dir["state"];
    private string JobDir => Path.Combine(Home, "jobs", "J-001");
    private JsonObject Job => JsonNode.Parse(File.ReadAllText(Path.Combine(Home, "board.json")))!["jobs"]![0]!.AsObject();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var env = new Dictionary<string, string?>
        {
            ["FACTORY_HOME"] = Home, ["FACTORY_ENV_FILE"] = _dir["none.env"], ["FACTORY_WORK"] = _dir["work"], ["FACTORY_LOCAL_DIR"] = _dir["local"],
            ["FACTORY_SCRIPTS"] = GitHubStub.RepoFile("factory", "scripts"), ["FACTORY_CLAUDE_CMD"] = Fakes.Command("claude", "--findings", _dir["findings.json"], "--"),
        };
        var stdout = new StringWriter { NewLine = "\n" };
        var stderr = new StringWriter { NewLine = "\n" };
        var code = CliHost.Run(args, env, _dir.Path, stdout, stderr);
        return (code, stdout.ToString().Trim(), stderr.ToString().Trim());
    }

    private void Reviews(int round)
    {
        Directory.CreateDirectory(Path.Combine(JobDir, $"round-{round}"));
        foreach (var role in new[] { "security", "code", "ux", "ui" }) File.WriteAllText(Path.Combine(JobDir, $"round-{round}", $"review-{role}.md"), "Verdict: PASS\n");
    }

    [Fact]
    public void A_bug_a_user_would_hit_goes_back_once_with_the_file_the_builder_reads_and_a_template_gap()
    {
        var clone = new GitRepo(Path.Combine(_dir["work"], "jobs", "J-001"));
        var start = clone.Commit("scaffold: aspire-base", ("ui/quick-add.tsx", "1"));
        clone.Git("update-ref", "refs/remotes/factory/base", start);
        clone.Commit("feat", ("ui/quick-add.tsx", "2"), ("own.ts", "1"));
        Directory.CreateDirectory(JobDir);
        File.WriteAllText(Path.Combine(JobDir, "spec.md"), "# Spec: Ship it\n\n## Target\n- Repo: o/r\n");
        File.WriteAllText(Path.Combine(Home, "board.json"), """
            { "version": 2, "ideas": [], "jobs": [ { "id": "J-001", "idea": null, "kind": "feature", "title": "Ship it", "stage": "review", "round": 1, "target": "o/r",
              "pr": null, "gate": null, "flag": null, "merged": null, "costUsd": 1, "reviews": {}, "history": [] } ] }
            """);
        File.WriteAllText(_dir["findings.json"], """
            [ { "file": "ui/quick-add.tsx", "line": 36, "summary": "The next task is cleared", "scenario": "Type on while the first is saved.", "fix": "Clear on submit",
                "causedByDiff": true, "normalUse": true, "effect": "loses-data", "item": "lost-input" } ]
            """);
        Reviews(1);
        Run("checklist", "add", "money", "-Text", "A price held as a double", "-App", "o/r");

        Assert.Equal((0, "deep-review", ""), Run("read-reviews", "J-001"));
        Assert.Equal("review", (string?)Job["stage"]);
        Assert.Equal((0, "Verdict: CHANGES", ""), Run("deep-review", "J-001"));
        Assert.Equal((0, "build", ""), Run("read-reviews", "J-001"));

        var md = File.ReadAllText(Path.Combine(JobDir, "round-1", "review-deep.md"));
        Assert.Contains("- `ui/quick-add.tsx:36` (`lost-input`, loses data): The next task is cleared.", md);
        Assert.Contains("| `money` | looked at |", md);
        Assert.Equal((2, "done", 1.25), ((int)Job["round"]!, (string?)Job["deepReview"]!["status"], (double)Job["costUsd"]!));
        Assert.Equal((0, "lessons/J-001.md", ""), Run("lesson", "J-001"));
        Assert.Contains("## Template gaps (round-1, deep review)", File.ReadAllText(Path.Combine(Home, "lessons", "J-001.md")));

        var board = File.ReadAllText(Path.Combine(Home, "board.json"));
        File.WriteAllText(Path.Combine(Home, "board.json"), board.Replace("\"stage\": \"build\"", "\"stage\": \"review\""));
        Reviews(2);
        Assert.Equal((0, "approve", ""), Run("read-reviews", "J-001"));
    }
}
