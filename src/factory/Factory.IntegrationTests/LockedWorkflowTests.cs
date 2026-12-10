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

    private const string KnownProviders = "+ provider registry.terraform.io/azure/azapi v2.14.0\n+ provider registry.terraform.io/hashicorp/azurerm v4.81.0";

    // A provisioner, the external provider or any unknown provider runs a program on the runner, signed in as the apply identity.
    [Theory]
    [InlineData("main.tf", "resource \"x\" \"y\" {}", KnownProviders, true)]
    [InlineData("main.tf", "resource \"x\" \"y\" {\n  provisioner \"local-exec\" {\n  }\n}", KnownProviders, false)]
    [InlineData(".terraform/modules/m/main.tf", "  /* */ provisioner \"local-exec\" {}", KnownProviders, false)]
    [InlineData("main.tf.json", "{}", KnownProviders, false)]
    [InlineData("main.tf", "", KnownProviders + "\n+ provider registry.terraform.io/hashicorp/external v2.3.0", false)]
    [InlineData("main.tf", "", KnownProviders + "\n+ provider registry.terraform.io/evil/azurerm v1.0.0", false)]
    public async Task TheProgramGuard_RefusesTerraformThatRunsAProgram(string file, string text, string providers, bool allowed)
    {
        var dir = Directory.CreateTempSubdirectory("locked-").FullName;
        try
        {
            var path = Path.Combine(dir, "IaC", file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            var (code, output) = await Bash($"terraform() {{ echo 'Terraform v1.13.4'; echo \"$PROVIDERS\"; }}\n{Script("refuse Terraform that runs a program")}",
                new() { ["PROVIDERS"] = providers }, Path.Combine(dir, "IaC"));
            Assert.True(code == 0 == allowed, output);
        }
        finally { Directory.Delete(dir, true); }
    }

    // A provider binary committed to the repo, with a lock file that vouches for it, would be run in place of the registry's.
    [Fact]
    public void ACommittedProvider_IsRemovedBeforeInit() =>
        Assert.True(Workflow.IndexOf("rm -rf .terraform terraform.d", StringComparison.Ordinal) is var rm && rm > 0
            && rm < Workflow.IndexOf("terraform init \\", StringComparison.Ordinal));

    [Fact]
    public void TheProgramGuard_RunsBeforeAnyApplyOrDestroy()
    {
        var guard = Workflow.IndexOf("- name: refuse Terraform that runs a program", StringComparison.Ordinal);
        Assert.True(guard > 0 && guard < Workflow.IndexOf("terraform apply -auto-approve", StringComparison.Ordinal)
            && guard < Workflow.IndexOf("terraform destroy -auto-approve", StringComparison.Ordinal));
    }

    /// <summary>Every step's script, unindented.</summary>
    private static List<string> Scripts() =>
        [.. Workflow.Split("\n      - ").Skip(1).Where(s => s.Contains("run: |\n", StringComparison.Ordinal)).Select(Body)];

    private static string Script(string step) =>
        Body(Workflow.Split("\n      - ").Single(s => s.StartsWith($"name: {step}\n", StringComparison.Ordinal)));

    private static string Body(string step) => string.Join("\n", step[(step.IndexOf("run: |\n", StringComparison.Ordinal) + 7)..].Split('\n')
        .TakeWhile(l => l.Length == 0 || l.StartsWith("          ", StringComparison.Ordinal)).Select(l => l.Length == 0 ? l : l[10..]));

    private static async Task<(int Code, string Output)> Bash(string script, Dictionary<string, string> env, string? dir = null)
    {
        // On Windows a bare "bash" can resolve to WSL, which does not get this environment.
        var git = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");
        var info = new ProcessStartInfo(OperatingSystem.IsWindows() && File.Exists(git) ? git : "bash")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            WorkingDirectory = dir ?? "",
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
