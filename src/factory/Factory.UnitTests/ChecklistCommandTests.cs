using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Store;
using Factory.Store.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary><c>checklist</c>: the list as the person and the evaluations change it (contract, "The checklist").</summary>
public class ChecklistCommandTests : CommandTestBase
{
    private readonly FakeSession _board = FakeSession.With(Jobs.New("J-071", "done", target: "o/shop"));

    private readonly IBoardMutex _mutex = Substitute.For<IBoardMutex>();

    public ChecklistCommandTests() => _mutex.Enter(Arg.Any<int>()).Returns(true);

    private CommandResult Run(params string[] args) =>
        new ChecklistCommand(Paths, Files, _mutex, Options.Create(new FactoryOptions { WorkingDirectory = Home }), Clock).Run(Args(["checklist", .. args]), _board);

    private Checklist Saved() => Checklist.Parse(Files.ReadText(Path.Combine(Home, "checklist.json")));
    private string? LastEvent => (string?)_board.Events[^1]["detail"];

    [Fact]
    public void It_prints_the_items_an_apps_review_gets_as_bullets()
    {
        Run("add", "money", "-Text", "A price held as a double", "-App", "o/shop", "-Reason", "it rounds");

        Assert.Equal("- `money`: A price held as a double", Run("-App", "o/shop").Out[^1]);
        Assert.Equal((12, 11), (Run("-App", "o/shop").Out.Count, Run().Out.Count));
    }

    [Fact]
    public void Json_has_every_item_on_or_off_and_the_proposals()
    {
        Run("off", "async");

        var o = JsonNode.Parse(string.Join("\n", Run("-Json").Out))!;

        var item = o["items"]!.AsArray().Single(i => (string?)i!["name"] == "async")!;
        Assert.Equal((false, true, 11, 0), ((bool)item["on"]!, (bool)item["standard"]!, o["items"]!.AsArray().Count, o["proposals"]!.AsArray().Count));
    }

    [Fact]
    public void Each_change_is_saved_and_leaves_an_event_that_says_who_and_why()
    {
        Run("add", "money", "-Text", "A price held as a double", "-App", "o/shop", "-Reason", "it rounds");
        Assert.Equal(("checklist", "added money by human (o/shop): it rounds"), ((string?)_board.Events[^1]["kind"], LastEvent));

        Run("reword", "money", "-Text", "Any price that is not decimal");
        Assert.Equal("reworded money by human", LastEvent);
        Assert.Equal("Any price that is not decimal", Saved().Items[^1].LookFor);

        Run("off", "money");
        Assert.Equal(("turned off money by human", false), (LastEvent, Saved().Items[^1].On));
        Run("on", "money");
        Assert.Equal("turned on money by human", LastEvent);
        Run("remove", "money");
        Assert.Equal(("removed money by human", 11), (LastEvent, Saved().Items.Count));
    }

    /// <summary>A database board takes no lock, and in azure only a changed board makes another machine pull the files.</summary>
    [Fact]
    public void A_change_holds_the_machines_lock_and_saves_the_board()
    {
        _mutex.When(m => m.Exit()).Do(_ => Assert.NotNull(Files.ReadText(Path.Combine(Home, "checklist.json"))));

        Run("off", "async");

        Assert.Equal(1, _board.Saves);
        _mutex.Received(1).Enter(30);
        _mutex.Received(1).Exit();

        Assert.Throws<FactoryException>(() => Run("off", "nope"));
        _mutex.Received(2).Exit();
        _mutex.Enter(Arg.Any<int>()).Returns(false);
        Assert.Contains("board lock refused", Assert.Throws<FactoryException>(() => Run("on", "async")).Message);
        _mutex.Received(2).Exit();
    }

    [Fact]
    public void A_refused_change_saves_nothing()
    {
        Assert.Contains("already on the checklist", Assert.Throws<FactoryException>(() => Run("add", "async", "-Text", "x")).Message);
        Assert.Contains("unknown", Assert.Throws<FactoryException>(() => Run("drop", "async")).Message);

        Assert.Null(Files.ReadText(Path.Combine(Home, "checklist.json")));
        Assert.Empty(_board.Events);
    }

    private const string Eval = """
        Rating: good

        ## Checklist
        - add `money` (this app): A price held as a double. Why: J-071 rounded twice.
        - add `time-zone` (every app): A date moved by the reader's zone. Why: J-071, round 2.
        - reword `async`: Only a blocking wait. Why: two false alarms.
        - remove `query-cost`. Why: noise.
        - add `keyboard` (every app): Taken. Why: it is there already.
        - add `vague` (every app): Something.
        """;

    [Fact]
    public void An_evaluations_additions_go_in_and_its_rewords_and_removals_wait_for_a_human()
    {
        Files.Put(Path.Combine(Home, "eval.md"), Eval);

        var r = Run("record", "J-071", "-File", "eval.md");

        var c = Saved();
        Assert.Equal([("money", "o/shop", "J-071", "J-071 rounded twice."), ("time-zone", null, "J-071", "J-071, round 2.")],
            c.Items.Where(i => !i.Standard).Select(i => (i.Name, i.App, i.By!, i.Reason!)));
        Assert.Equal([("C-1", "reword", "async"), ("C-2", "remove", "query-cost")], c.Proposals.Select(p => (p.Id, p.Change, p.Name)));
        Assert.True(c.Items.Single(i => i.Name == "query-cost").On);
        Assert.Equal(["added money", "added time-zone", "proposed C-1: reword async", "proposed C-2: remove query-cost"], r.Out.Take(4));
        Assert.Collection(r.Out.Skip(4), l => Assert.StartsWith("skipped: no reason given: add `vague`", l), l => Assert.StartsWith("skipped: checklist refused: keyboard is already", l));
        Assert.Equal(4, _board.Events.Count);
        Assert.Equal("proposed C-2: remove query-cost by J-071: noise.", LastEvent);
        Assert.Equal("J-071", (string?)_board.Events[0]["job"]);
    }

    [Fact]
    public void A_human_accepts_or_rejects_a_proposal()
    {
        Files.Put(Path.Combine(Home, "eval.md"), Eval);
        Run("record", "J-071", "-File", "eval.md");

        Run("accept", "C-1");
        Assert.Equal(("accepted C-1: reword async", "Only a blocking wait."), (LastEvent, Saved().Items.Single(i => i.Name == "async").LookFor));
        Run("reject", "C-2");
        Assert.Equal(("rejected C-2: remove query-cost", 0), (LastEvent, Saved().Proposals.Count));
    }

    [Fact]
    public void An_evaluation_with_nothing_to_say_writes_nothing()
    {
        Files.Put(Path.Combine(Home, "eval.md"), "Rating: good\n\n## Checklist\nNone.\n");

        Assert.Empty(Run("record", "J-071", "-File", "eval.md").Out);
        Assert.Null(Files.ReadText(Path.Combine(Home, "checklist.json")));
        Assert.Contains("not found", Assert.Throws<FactoryException>(() => Run("record", "J-071", "-File", "gone.md")).Message);
    }
}
