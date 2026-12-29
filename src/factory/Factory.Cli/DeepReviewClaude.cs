using System.Text.Json.Nodes;
using Factory.Core;

namespace Factory.Cli;

/// <summary>How the deep review's claude is started (contract, "The deep review"): the skill, its cap, and a fence it cannot write past.</summary>
public static class DeepReviewClaude
{
    /// <summary>What one review may cost (spec 44, S8).</summary>
    private const string BudgetUsd = "3";

    private static readonly string[] Reads =
        ["git status*", "git diff*", "git log*", "git show*", "git rev-parse*", "git ls-files*", "ls*", "cat *", "head *", "tail *", "wc *", "grep *", "pwd"];

    /// <summary>What the orchestrator's own session leaves in its shell. This claude must not take that session for its own.</summary>
    private static readonly string[] ParentSession =
    [
        "CLAUDECODE", "CLAUDE_CODE_SESSION_ID", "CLAUDE_CODE_CHILD_SESSION", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_CODE_MESSAGING_TOKEN", "CLAUDE_CODE_MESSAGING_SOCKET",
        "CLAUDE_CODE_CHILD_NOTES_DIR", "CLAUDE_PID", "CLAUDE_EFFORT",
    ];

    /// <summary>The provider's variables, with the parent session's taken away (null removes one).</summary>
    public static Dictionary<string, string?> Environment(IReadOnlyDictionary<string, string?> provider)
    {
        var env = ParentSession.ToDictionary(n => n, _ => (string?)null);
        foreach (var (name, value) in provider) env[name] = value;
        return env;
    }

    public static JsonObject Settings() => new()
    {
        ["permissions"] = new JsonObject
        {
            ["allow"] = new JsonArray([.. Reads.Select(c => (JsonNode)$"Bash({c})")]),
            ["deny"] = new JsonArray("Edit", "Write", "Bash(printenv*)", "Bash(env*)"),
        },
    };

    public static IReadOnlyList<string> Arguments(string specFile, string checklistFile, string settingsFile, string jobDir, IReadOnlyList<ChecklistItem> items) =>
    [
        "-p", $"/code-review medium refs/remotes/factory/base...HEAD  The spec for this change is {Slashes(specFile)}. Go through every item of the checklist in "
            + $"{Slashes(checklistFile)} as well: it is what this review must never skip, not the limit of what it looks for. "
            + "Report every finding, and every checklist item, in the structured output.",
        "--model", "sonnet", "--max-budget-usd", BudgetUsd, "--json-schema", DeepReview.Schema(items).ToJsonString(),
        "--settings", settingsFile, "--setting-sources", "", "--strict-mcp-config", "--tools", "Skill,Read,Grep,Glob,Bash", "--add-dir", jobDir,
        "--permission-mode", "default", "--output-format", "stream-json", "--verbose",
    ];

    private static string Slashes(string path) => path.Replace('\\', '/');
}
