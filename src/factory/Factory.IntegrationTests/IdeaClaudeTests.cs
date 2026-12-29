using System.Diagnostics;
using Factory.Cli;
using Factory.Core;

namespace Factory.IntegrationTests;

/// <summary>The claude an idea turn and the deep review start, as a real process.</summary>
public class IdeaClaudeTests
{
    private static readonly Dictionary<string, string?> NoEnv = [];

    /// <summary>A review that hangs would hold its job for ever.</summary>
    [Fact]
    public void One_that_runs_past_its_limit_is_stopped()
    {
        var pid = 0;
        var clock = Stopwatch.StartNew();

        var e = Assert.Throws<FactoryException>(() => new IdeaClaude().Run("dotnet", [Fakes.TestHostDll, "claude", "--hang", "--"],
            Path.GetTempPath(), NoEnv, "", line => pid = int.Parse(line, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromSeconds(4)));

        Assert.Contains("stopped after", e.Message);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30));
        Assert.NotEqual(0, pid);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    [Fact]
    public void One_that_ends_in_time_gives_its_output_and_exit_code()
    {
        var lines = new List<string>();

        var (code, _) = new IdeaClaude().Run("dotnet", ["--version"], Path.GetTempPath(), NoEnv, "", lines.Add, TimeSpan.FromMinutes(1));

        Assert.Equal((0, 1), (code, lines.Count));
    }
}
