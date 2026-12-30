using Factory.Server;
using Factory.Server.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

public class ServerWatchdogTests : ServerTestBase
{
    private string RunnerLock => Path.Combine(Home, "runner.lock");

    [Fact]
    public void Starts_the_runner_and_logs_it_when_approved_is_not_empty_and_no_runner_holds_the_lock()
    {
        SetBoard(("J-001", "approved", false));

        Dog.Tick();

        Launcher.Received(1).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "runner" })));
        Assert.Equal($"2026-11-10T12:00:00.0000000Z watchdog: started runner{Environment.NewLine}", Files.Text(Path.Combine(Home, "runner.log")));
    }

    [Fact]
    public void Starts_the_runner_when_only_canary_holds_jobs_so_a_pass_takes_them_on()
    {
        SetBoard(("J-001", "canary", false));

        Dog.Tick();

        Launcher.Received(1).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "runner" })));
    }

    [Fact]
    public async Task The_server_starts_a_sweep_as_it_starts()
    {
        var hosted = new Microsoft.Extensions.DependencyInjection.ServiceCollection()
            .AddFactoryServer(new Dictionary<string, string?>(), Home, Path.Combine(Home, "scripts"), Options.EnvFile, 0, 10, 30, 0, Home, Work, Home)
            .AddSingleton(Launcher)
            .AddSingleton(Substitute.For<Microsoft.Extensions.Hosting.IHostApplicationLifetime>())
            .BuildServiceProvider()
            .GetServices<Microsoft.Extensions.Hosting.IHostedService>();
        var sweep = Assert.Single(hosted.OfType<Factory.Server.StartupSweep>());

        await sweep.StartAsync(TestContext.Current.CancellationToken);
        Launcher.DidNotReceiveWithAnyArgs().StartDetached(default!);
        await sweep.StartedAsync(TestContext.Current.CancellationToken);

        Launcher.Received(1).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "sweep" })));
    }

    // Spec 36: an evaluation that is due needs a runner too; one waiting for a usage limit does not.
    [Theory]
    [InlineData("J-001", 1)]
    [InlineData("", 0)]
    public void Starts_the_runner_for_an_evaluation_that_next_says_is_due(string due, int times)
    {
        Files.Put(Path.Combine(Home, "board.json"), """{"jobs":[{"id":"J-001","stage":"done","eval":{"status":"pending"}}],"ideas":[]}""");
        Factory.Run("next", "-Eval").Returns(CallResult.Done(due));

        Dog.Tick();

        Launcher.Received(times).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "runner" })));
    }

    [Fact]
    public void An_evaluation_that_failed_starts_nothing()
    {
        Files.Put(Path.Combine(Home, "board.json"), """{"jobs":[{"id":"J-001","stage":"done","eval":{"status":"failed"}}],"ideas":[]}""");
        Factory.Run("next", "-Eval").Returns(CallResult.Done("J-001"));

        Dog.Tick();

        Launcher.DidNotReceiveWithAnyArgs().StartDetached(default!);
    }

    [Fact]
    public void Issues_that_cannot_be_read_do_not_keep_an_approved_job_from_its_runner()
    {
        SetBoard(("J-001", "approved", false));
        Files.Put(Path.Combine(Home, "issues.json"), "[");

        Dog.Tick();

        Launcher.Received(1).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "runner" })));
    }

    // Spec 46.
    [Theory]
    [InlineData("writing", "ISS-1", 1, 1)]
    [InlineData("writing", "", 0, 1)]
    [InlineData("open", "ISS-1", 0, 1)]
    [InlineData("fixed", "ISS-1", 0, 0)]
    public void A_proposal_that_is_due_starts_the_runner_and_an_issue_that_is_not_closed_is_synced(string status, string due, int runners, int syncs)
    {
        SetBoard();
        Files.Put(Path.Combine(Home, "issues.json"), $$"""{"issues":[{"id":"ISS-1","status":"{{status}}"}]}""");
        Factory.Run("next", "-Proposal").Returns(CallResult.Done(due));

        Dog.Tick();

        Launcher.Received(runners).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "runner" })));
        Launcher.Received(syncs).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "issue", "sync" })));
    }

    /// <summary>The person looks at the issue right after the merge: it does not wait for the next five minutes. A sync
    /// that could not take the board lock is tried again after 30 seconds, for as long as the issue has not followed its job.</summary>
    [Theory]
    [InlineData("done", 3)]
    [InlineData("discarded", 3)]
    [InlineData(null, 3)]
    [InlineData("review", 1)]
    [InlineData("blocked", 1)]
    public void An_issue_whose_job_has_ended_is_synced_at_once(string? stage, int syncs)
    {
        SetBoard(("J-001", "build", false));
        Files.Put(Path.Combine(Home, "issues.json"), """{"issues":[{"id":"ISS-1","status":"fixing","job":"J-001"}]}""");
        var dog = Dog;
        dog.Tick();
        if (stage is null) SetBoard(); else SetBoard(("J-001", stage, false));

        for (var n = 0; n < 6; n++)
        {
            Clock.Advance(TimeSpan.FromSeconds(10));
            dog.Tick();
        }

        // The five minutes' own, then after 10 and 40 seconds.
        Launcher.Received(syncs).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "issue", "sync" })));
    }

    [Fact]
    public void In_the_cloud_an_evaluation_that_is_due_starts_an_execution()
    {
        Cloud();
        Factory.Run("next", "-NeedsCanary").Returns(CallResult.Done(""));
        Factory.Run("next", "-Eval").Returns(CallResult.Done("J-001"));
        Files.Put(Path.Combine(Home, "board.json"), """{"jobs":[{"id":"J-001","stage":"done","eval":{"status":"pending"}}],"ideas":[]}""");

        Dog.Tick();

        Runner.Received(1).Start();
    }

    [Fact]
    public void Does_nothing_while_approved_is_empty()
    {
        SetBoard(("J-001", "ready", false), ("J-002", "backlog", false));

        Dog.Tick();

        Launcher.DidNotReceive().StartDetached(Arg.Is<IReadOnlyList<string>>(a => a[0] == "runner" || a[0] == "idea-turn"));
    }

    [Fact]
    public void Leaves_a_live_runner_alone_and_takes_over_from_a_dead_one()
    {
        SetBoard(("J-001", "approved", false));
        Files.Put(RunnerLock, "555");
        Procs.IsAlive(555).Returns(true);
        var dog = Dog;

        dog.Tick();
        Launcher.DidNotReceive().StartDetached(Arg.Is<IReadOnlyList<string>>(a => a[0] == "runner" || a[0] == "idea-turn"));

        Procs.IsAlive(555).Returns(false);
        Clock.Advance(TimeSpan.FromSeconds(10));
        dog.Tick();
        Launcher.Received(1).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "runner" })));
    }

    [Fact]
    public void A_lock_younger_than_5_s_may_not_hold_its_pid_yet_so_it_counts_as_held()
    {
        SetBoard(("J-001", "approved", false));
        Files.Put(RunnerLock, "");
        var written = new DateTimeOffset(Files.Stat(RunnerLock)!.LastWriteTicks, TimeSpan.Zero);
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(written.AddSeconds(2));

        new Factory.Server.Watchdog(Board, Paths, Files, Launcher, Runner, Leases, Factory, Procs, Ideas, Gate, Opts, clock, Microsoft.Extensions.Logging.Abstractions.NullLogger<Factory.Server.Watchdog>.Instance).Tick();

        Launcher.DidNotReceive().StartDetached(Arg.Is<IReadOnlyList<string>>(a => a[0] == "runner" || a[0] == "idea-turn"));
    }

    [Fact]
    public void Checks_again_only_after_its_interval()
    {
        SetBoard(("J-001", "approved", false));
        var dog = Dog;

        dog.Tick();
        Clock.Advance(TimeSpan.FromSeconds(9));
        dog.Tick();
        Clock.Advance(TimeSpan.FromSeconds(1));
        dog.Tick();

        Launcher.Received(2).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "runner" })));
    }

    [Fact]
    public void Pr_sync_runs_sync_prs_detached_only_while_a_ready_job_has_a_pr()
    {
        SetBoard(("J-001", "ready", false), ("J-002", "done", true));
        var dog = Dog;
        dog.Tick();
        Launcher.DidNotReceive().StartDetached(Arg.Any<IReadOnlyList<string>>());

        SetBoard(("J-001", "ready", true));
        Clock.Advance(TimeSpan.FromSeconds(30));
        dog.Tick();
        Launcher.Received(1).StartDetached(Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "sync-prs" })));
    }

    private void Limited(string? resetsAt) => Files.Put(Path.Combine(Home, "board.json"),
        "{\"jobs\":[{\"id\":\"J-001\",\"stage\":\"blocked\",\"flag\":{\"reason\":\"usage-limit\"" + (resetsAt is null ? "" : $",\"resetsAt\":\"{resetsAt}\"") + "}}],\"ideas\":[]}");

    [Theory]
    [InlineData("2026-11-10T11:58:00.000Z", 1)]
    [InlineData("2026-11-10T11:58:01.000Z", 0)]
    [InlineData(null, 0)]
    public void Resumes_a_usage_limited_job_two_minutes_after_its_limit_reset(string? resetsAt, int times)
    {
        Limited(resetsAt);

        Dog.Tick();

        Factory.Received(times).Run("resume", "J-001", "-By", "watchdog");
    }

    [Fact]
    public void Leaves_a_limited_job_that_is_merging_or_while_another_write_runs()
    {
        Limited("2026-11-10T11:00:00.000Z");
        var dog = Dog;

        using (Gate.Merge("J-001")) dog.Tick();
        Clock.Advance(TimeSpan.FromSeconds(10));
        using (Gate.Enter()) dog.Tick();
        Factory.DidNotReceive().Run("resume", "J-001", "-By", "watchdog");

        Clock.Advance(TimeSpan.FromSeconds(10));
        dog.Tick();
        Factory.Received(1).Run("resume", "J-001", "-By", "watchdog");
    }

    [Fact]
    public void A_broken_board_is_a_warning_not_a_crash()
    {
        Files.Put(Path.Combine(Home, "board.json"), "{not json");

        Dog.Tick();

        Launcher.DidNotReceive().StartDetached(Arg.Is<IReadOnlyList<string>>(a => a[0] == "runner" || a[0] == "idea-turn"));
    }
    private void Cloud()
    {
        Runner = Substitute.For<IRunnerStarter>();
        Runner.StartsExecutions.Returns(true);
        Runner.Start().Returns("started runner execution r-1");
        Factory.Run("next", "-NeedsCanary").Returns(CallResult.Done("J-001"));
    }

    [Fact]
    public void In_the_cloud_it_starts_nothing_while_next_has_nothing_to_run()
    {
        Cloud();
        SetBoard(("J-001", "approved", false));
        Factory.Run("next", "-NeedsCanary").Returns(CallResult.Done(""));

        Dog.Tick();

        Runner.DidNotReceive().Start();
    }

    [Fact]
    public void In_the_cloud_it_starts_an_execution_when_no_runner_holds_the_lease_and_logs_its_name()
    {
        Cloud();
        SetBoard(("J-001", "approved", false));
        Files.Put(RunnerLock, "555");   // another container's lock means nothing here

        Dog.Tick();

        Runner.Received(1).Start();
        Assert.Equal($"2026-11-10T12:00:00.0000000Z watchdog: started runner execution r-1{Environment.NewLine}", Files.Text(Path.Combine(Home, "runner.log")));
        Launcher.DidNotReceiveWithAnyArgs().StartDetached(default!);
    }

    [Fact]
    public void In_the_cloud_a_held_runner_lease_or_an_execution_started_under_3_minutes_ago_counts_as_alive()
    {
        Cloud();
        SetBoard(("J-001", "approved", false));
        Leases.Held("runner").Returns(true);
        var dog = Dog;

        dog.Tick();
        Runner.DidNotReceive().Start();

        Leases.Held("runner").Returns(false);
        Clock.Advance(TimeSpan.FromSeconds(10));
        dog.Tick();
        Runner.Received(1).Start();

        Clock.Advance(TimeSpan.FromSeconds(170));   // still starting
        dog.Tick();
        Runner.Received(1).Start();

        Clock.Advance(TimeSpan.FromSeconds(10));    // 3 minutes on, and no lease: it died
        dog.Tick();
        Runner.Received(2).Start();
    }
}
