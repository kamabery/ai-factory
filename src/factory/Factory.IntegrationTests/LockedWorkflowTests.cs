using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Factory.IntegrationTests;

/// <summary>
/// The locked workflow (contract, "Deploy"; roadmap spec 34): the only thing Azure lets sign in as the apply identity.
/// An agent's branch can call it with any inputs, so these pin what it refuses and what it never takes from the caller.
/// </summary>
public sealed partial class LockedWorkflowTests
{
    private static readonly string Workflow =
        File.ReadAllText(GitHubStub.RepoFile(".github", "workflows", "preview-terraform.yml")).ReplaceLineEndings("\n");

    [Fact]
    public void It_RunsOnlyWhenAnotherWorkflowCallsIt()
    {
        var on = Workflow[Workflow.IndexOf("\non:\n", StringComparison.Ordinal)..Workflow.IndexOf("\npermissions:\n", StringComparison.Ordinal)];
        Assert.Equal(["workflow_call"], Trigger().Matches(on).Select(m => m.Groups[1].Value));
    }

    // ${{ inputs.x }} inside a script is the caller's text run as a command, with the apply identity's token.
    [Fact]
    public void ACallersInput_NeverReachesAScript_AsText()
    {
        Assert.All(Scripts(), s => Assert.True(!s.Contains("${{", StringComparison.Ordinal), s));
    }

    // A script from the caller's checkout would be a build step: agent-written code with the apply identity's token.
    [Fact]
    public void It_RunsNoScriptFromTheCallersRepo()
    {
        Assert.All(Scripts(), s => Assert.True(!s.Contains(".sh", StringComparison.Ordinal) && !s.Contains("dotnet", StringComparison.Ordinal) && !s.Contains("npm", StringComparison.Ordinal), s));
    }

    // Otherwise one target's branch could ask for another's state by name.
    [Fact]
    public void TheStateKey_IsTheCallersOwnRepository()
    {
        Assert.Contains("-backend-config=\"key=${GITHUB_REPOSITORY#*/}/$TF_ENV.tfstate\"", Workflow);
        Assert.Contains("-backend-config=\"container_name=previews\"", Workflow);
    }

    [Fact]
    public void TheCheckout_LeavesNoGitHubCredentialBehind() => Assert.Contains("persist-credentials: false", Workflow);

    // A public target's log, and the next job, see every output this publishes.
    [Fact]
    public void TheOutputs_LeaveOutTheSensitiveOnes() => Assert.Contains("jq -c 'with_entries(select(.value.sensitive | not))'", Workflow);

    [Theory]
    [InlineData("j012", "apply", "", true)]
    [InlineData("j000", "registry", "", true)]
    [InlineData("j012", "destroy", "0123456789abcdef0123456789abcdef01234567", true)]
    [InlineData("j012", "outputs", "", true)]
    [InlineData("dev", "apply", "", false)]
    [InlineData("staging", "apply", "", false)]
    [InlineData("prod", "apply", "", false)]
    [InlineData("j012/../../other/j001", "apply", "", false)]
    [InlineData("j012", "import", "", false)]
    [InlineData("j012", "apply", "0123456789abcdef0123456789abcdef01234567", false)]
    [InlineData("j012", "destroy", "main", false)]
    public async Task TheGuard_TakesOnlyAPreview_AndAnActionItKnows(string environment, string action, string commit, bool allowed)
    {
        var (code, output) = await Bash(Script("refuse anything but a job preview"), new()
        {
            ["TF_ENV"] = environment, ["ACTION"] = action, ["COMMIT"] = commit, ["IMAGE_TAG"] = "",
            ["ARM_CLIENT_ID"] = "a", ["ARM_TENANT_ID"] = "b", ["ARM_SUBSCRIPTION_ID"] = "c", ["STATE_ACCOUNT"] = "d", ["TF_VAR_platform"] = "{}",
        });
        Assert.True(code == 0 == allowed, output);
    }

    [Theory]
    [InlineData("STATE_ACCOUNT")]
    [InlineData("ARM_CLIENT_ID")]
    [InlineData("TF_VAR_platform")]
    public async Task TheGuard_NamesAVariableTheRepoLacks(string missing)
    {
        var env = new Dictionary<string, string>
        {
            ["TF_ENV"] = "j012", ["ACTION"] = "apply", ["COMMIT"] = "", ["IMAGE_TAG"] = "",
            ["ARM_CLIENT_ID"] = "a", ["ARM_TENANT_ID"] = "b", ["ARM_SUBSCRIPTION_ID"] = "c", ["STATE_ACCOUNT"] = "d", ["TF_VAR_platform"] = "{}",
            [missing] = "",
        };
        var (code, output) = await Bash(Script("refuse anything but a job preview"), env);
        Assert.NotEqual(0, code);
        Assert.Contains(missing, output);
    }

    /// <summary>Every step's script, unindented.</summary>
    private static List<string> Scripts() =>
        [.. Workflow.Split("\n      - ").Skip(1).Where(s => s.Contains("run: |\n", StringComparison.Ordinal)).Select(Body)];

    private static string Script(string step) =>
        Body(Workflow.Split("\n      - ").Single(s => s.StartsWith($"name: {step}\n", StringComparison.Ordinal)));

    private static string Body(string step) => string.Join("\n", step[(step.IndexOf("run: |\n", StringComparison.Ordinal) + 7)..].Split('\n')
        .TakeWhile(l => l.Length == 0 || l.StartsWith("          ", StringComparison.Ordinal)).Select(l => l.Length == 0 ? l : l[10..]));

    private static async Task<(int Code, string Output)> Bash(string script, Dictionary<string, string> env)
    {
        // On Windows a bare "bash" can resolve to WSL, which does not get this environment.
        var git = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");
        var info = new ProcessStartInfo(OperatingSystem.IsWindows() && File.Exists(git) ? git : "bash")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var (k, v) in env) info.Environment[k] = v;
        using var p = Process.Start(info)!;
        await p.StandardInput.WriteAsync(script);
        p.StandardInput.Close();
        var err = p.StandardError.ReadToEndAsync();
        var output = await p.StandardOutput.ReadToEndAsync() + await err;
        await p.WaitForExitAsync();
        return (p.ExitCode, output);
    }

    [GeneratedRegex(@"^  (\w+):", RegexOptions.Multiline)] private static partial Regex Trigger();
}
