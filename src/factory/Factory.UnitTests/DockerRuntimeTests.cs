using System.ComponentModel;
using Factory.Cli;
using Factory.Core.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Factory.UnitTests;

public class DockerRuntimeTests
{
    private readonly IProcessRunner _processes = Substitute.For<IProcessRunner>();

    private DockerRuntime Sut(int seconds = 30) => new(_processes) { Patience = TimeSpan.FromSeconds(seconds) };

    private NSubstitute.Core.ConfiguredCall Answers(ProcessResult r) =>
        _processes.Run("docker", Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "version", "--format", "{{.Server.Version}}" })), Arg.Any<string>()).Returns(r);

    [Fact]
    public void A_running_Docker_is_no_problem()
    {
        Answers(new ProcessResult(0, "28.0.1\n", ""));
        Assert.Null(Sut().Problem());
    }

    [Fact]
    public void A_stopped_Docker_a_missing_one_and_one_that_hangs_are_each_named()
    {
        Answers(new ProcessResult(1, "\n", "error during connect: the pipe is missing"));
        Assert.Equal("Docker is not running", Sut().Problem());

        _processes.Run("docker", Arg.Any<IReadOnlyList<string>>(), Arg.Any<string>()).Throws(new Win32Exception(2));
        Assert.Equal("Docker is not installed (no docker on PATH)", Sut().Problem());
    }

    [Fact]
    public void A_Docker_that_never_answers_is_not_waited_for()
    {
        using var never = new ManualResetEventSlim();
        _processes.Run("docker", Arg.Any<IReadOnlyList<string>>(), Arg.Any<string>()).Returns(_ => { never.Wait(); return new ProcessResult(0, "", ""); });
        Assert.Equal("Docker does not answer", Sut(0).Problem());
        never.Set();
    }
}
