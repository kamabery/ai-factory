using Factory.Cli;
using Factory.Core;
using Factory.Store;
using Microsoft.Extensions.Options;

namespace Factory.UnitTests;

public class EditSpecCommandTests : CommandTestBase
{
    private static readonly string Cwd = Path.Combine(Path.GetTempPath(), "cmd-cwd");

    private EditSpecCommand Sut => new(Paths, Files, Options.Create(new FactoryOptions { WorkingDirectory = Cwd }), Clock);

    [Fact]
    public void Replaces_the_spec_and_the_target_relative_to_the_working_directory_and_notes_it()
    {
        var s = FakeSession.With(Jobs.New("J-001", "backlog"));
        Files.Put(Path.Combine(Cwd, "new.md"), "# Spec: Thing\n## Target\n- Repo: o/other\n");

        Sut.Run(Args("edit-spec", "J-001", "-File", "new.md"), s);

        Assert.Equal("# Spec: Thing\n## Target\n- Repo: o/other\n", Files.Text(JobFile("J-001", "spec.md")));
        Assert.Equal(("o/other", Now), ((string?)s.Job("J-001")["target"], (string?)s.Job("J-001")["updatedAt"]));
        Assert.Equal("spec edited", (string?)s.Events.Single()["detail"]);
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("build")]
    [InlineData("ready")]
    public void Refuses_a_job_outside_backlog(string stage)
    {
        var s = FakeSession.With(Jobs.New("J-001", stage));
        Files.Put(JobFile("J-001", "spec.md"), "old");
        Files.Put(Path.Combine(Cwd, "new.md"), "# Spec: Thing\n");

        var e = Assert.Throws<FactoryException>(() => Sut.Run(Args("edit-spec", "J-001", "-File", "new.md"), s));

        Assert.Equal($"edit-spec refused: J-001 is in '{stage}', needs backlog|blocked", e.Message);
        Assert.Equal("old", Files.Text(JobFile("J-001", "spec.md")));
        Assert.Empty(s.Events);
    }

    [Fact]
    public void A_spec_with_no_target_clears_the_jobs()
    {
        var s = FakeSession.With(Jobs.New("J-001", "backlog"));
        Files.Put(Path.Combine(Cwd, "new.md"), "# Spec: Thing\n");

        Sut.Run(Args("edit-spec", "J-001", "-File", Path.Combine(Cwd, "new.md")), s);

        Assert.Null(s.Job("J-001")["target"]);
    }

    [Theory]
    [InlineData("missing.md")]
    [InlineData(null)]
    public void Refuses_a_file_that_is_not_there(string? file)
    {
        var s = FakeSession.With(Jobs.New("J-001", "backlog"));
        string[] args = file is null ? ["edit-spec", "J-001"] : ["edit-spec", "J-001", "-File", file];

        Assert.Equal($"spec file not found: {file}", Assert.Throws<FactoryException>(() => Sut.Run(Args(args), s)).Message);
        Assert.Equal(0, s.Saves);
    }

    // J-053 blocked on a gate line its spec got wrong (terraform test without the var-file); the human corrects the spec.
    [Fact]
    public void Corrects_a_blocked_jobs_spec_keeping_its_target()
    {
        var s = FakeSession.With(Jobs.New("J-001", "blocked"));
        s.Job("J-001")["target"] = "o/app";
        Files.Put(Path.Combine(Cwd, "new.md"), "# Spec: Thing\n## Target\n- Repo: o/app\n## Gate\n- iac: `terraform -chdir=IaC test -var-file=envs/ephemeral.tfvars`\n");

        Sut.Run(Args("edit-spec", "J-001", "-File", "new.md"), s);

        Assert.Contains("-var-file=envs/ephemeral.tfvars", Files.Text(JobFile("J-001", "spec.md")));
        Assert.Equal(("o/app", "blocked"), ((string?)s.Job("J-001")["target"], (string?)s.Job("J-001")["stage"]));
        Assert.Equal("spec edited", (string?)s.Events.Single()["detail"]);
    }

    [Fact]
    public void Refuses_a_blocked_jobs_spec_that_changes_its_target()
    {
        var s = FakeSession.With(Jobs.New("J-001", "blocked"));
        s.Job("J-001")["target"] = "o/app";
        Files.Put(JobFile("J-001", "spec.md"), "old");
        Files.Put(Path.Combine(Cwd, "new.md"), "# Spec: Thing\n## Target\n- Repo: o/other\n");

        var e = Assert.Throws<FactoryException>(() => Sut.Run(Args("edit-spec", "J-001", "-File", "new.md"), s));

        Assert.Equal("edit-spec refused: J-001 is blocked; its spec must keep the target o/app", e.Message);
        Assert.Equal("old", Files.Text(JobFile("J-001", "spec.md")));
    }

    [Fact]
    public void Refuses_a_blocked_jobs_spec_whose_gate_needs_a_shell()
    {
        var s = FakeSession.With(Jobs.New("J-001", "blocked"));
        s.Job("J-001")["target"] = "o/app";
        Files.Put(JobFile("J-001", "spec.md"), "old");
        Files.Put(Path.Combine(Cwd, "new.md"), "# Spec: Thing\n## Target\n- Repo: o/app\n## Gate\n- iac: `cd IaC && terraform test`\n");

        var e = Assert.Throws<FactoryException>(() => Sut.Run(Args("edit-spec", "J-001", "-File", "new.md"), s));

        Assert.StartsWith("edit-spec refused: J-001's gate runs with no shell (contract, \"Gate\"): iac: ", e.Message);
        Assert.Equal("old", Files.Text(JobFile("J-001", "spec.md")));
    }
}
