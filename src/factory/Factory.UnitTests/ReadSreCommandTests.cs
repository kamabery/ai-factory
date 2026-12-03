using Factory.Cli;
using Factory.Core;

namespace Factory.UnitTests;

/// <summary><c>read-sre &lt;id&gt;</c> (spec 27): the SRE agent's round-&lt;n&gt;/sre.md moves the job on.</summary>
public class ReadSreCommandTests : CommandTestBase
{
    private ReadSreCommand Sut => new(Paths, Files, Clock);

    [Fact]
    public void Reads_this_rounds_sre_md_moves_the_job_and_prints_its_stage()
    {
        var s = FakeSession.With(Jobs.New("J-001", "sre").With("round", 2));
        Files.Put(JobFile("J-001", "round-2/sre.md"), "Verdict: PASS\n## Telemetry\nGET /notes: request and log");

        var r = Sut.Run(Args("read-sre", "J-001"), s);

        Assert.Equal(["approve"], r.Out);
        Assert.Equal(("approve", "PASS"), ((string?)s.Job("J-001")["stage"], (string?)s.Job("J-001")["sre"]));
        Assert.Equal(["stage"], s.Kinds);
    }

    [Fact]
    public void A_missing_sre_md_exits_2_and_moves_nothing()
    {
        var s = FakeSession.With(Jobs.New("J-001", "sre").With("round", 1));

        var x = Assert.Throws<FactoryException>(() => Sut.Run(Args("read-sre", "J-001"), s));

        Assert.Equal((2, "sre"), (x.ExitCode, (string?)s.Job("J-001")["stage"]));
    }
}
