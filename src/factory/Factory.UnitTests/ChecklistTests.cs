using Factory.Core;

namespace Factory.UnitTests;

/// <summary>What the deep review must never skip, and who may change it (contract, "The checklist").</summary>
public class ChecklistTests
{
    private const string At = "2026-12-29T12:00:00.000Z";
    private static readonly string[] Standard =
        ["lost-input", "dead-end", "late-answer", "keyboard", "concurrency", "retry-safety", "data-migration", "error-handling", "async", "query-cost", "contract-break"];

    private static ChecklistItem Item(string name, string? app = null) => new(name, $"look for {name}", app, By: "human", Reason: "because", At: At);
    private static string[] Names(IEnumerable<ChecklistItem> items) => [.. items.Select(i => i.Name)];
    private static string Refusal(Action a) => Assert.Throws<FactoryException>(a).Message;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void With_nothing_added_it_is_the_eleven_standard_items(string? json)
    {
        var c = Checklist.Parse(json);

        Assert.Equal(Standard, Names(c.For("o/shop")));
        Assert.All(c.Items, i => Assert.True(i is { Standard: true, On: true } && i.LookFor.Length > 0));
    }

    [Fact]
    public void An_item_for_one_app_never_reaches_another_apps_review()
    {
        var c = Checklist.Parse(null);
        c.Add(Item("money", "o/shop"));
        c.Add(Item("everywhere"));

        Assert.Equal([.. Standard, "money", "everywhere"], Names(c.For("O/Shop")));
        Assert.Equal([.. Standard, "everywhere"], Names(c.For("o/other")));
        Assert.Equal([.. Standard, "everywhere"], Names(c.For(null)));
    }

    [Fact]
    public void What_was_changed_survives_being_written_and_read_again()
    {
        var c = Checklist.Parse(null);
        c.Add(Item("money", "o/shop"));
        c.Reword("async", "new words", "human", "clearer", At);
        c.Turn("query-cost", false, "human", At);
        c.Propose(new("remove", "money", false, null, "noise"), "J-071", At);

        var again = Checklist.Parse(c.ToJson());

        Assert.Equal(c.Items, again.Items);
        Assert.Equal(c.Proposals, again.Proposals);
        Assert.Equal("new words", again.Items.Single(i => i.Name == "async").LookFor);
        Assert.DoesNotContain("query-cost", Names(again.For("o/shop")));
        Assert.Equal(new ChecklistItem("money", "look for money", "o/shop", true, false, "human", "because", At), again.Items[^1]);
    }

    [Fact]
    public void Turning_an_item_on_again_brings_it_back_with_its_words()
    {
        var c = Checklist.Parse(null);
        c.Reword("async", "new words", "human", null, At);
        c.Turn("async", false, "human", At);
        c.Turn("async", true, "human", At);

        Assert.Equal("new words", c.For(null).Single(i => i.Name == "async").LookFor);
    }

    /// <summary>The reason on an item is the one of whoever wrote it, so switching it off must not put it in a person's mouth.</summary>
    [Fact]
    public void Switching_an_item_keeps_who_added_it()
    {
        var c = Checklist.Parse(null);
        c.Add(Item("money") with { By = "J-070", Reason = "it rounds" });

        c.Turn("money", false, "human", At);
        c.Turn("async", false, "human", At);

        Assert.Equal(("J-070", "it rounds"), (c.Items[^1].By!, c.Items[^1].Reason!));
        Assert.Equal("human", c.Items.Single(i => i.Name == "async").By);
    }

    [Theory]
    [InlineData("Money", "x", null, "'Money' is not a checklist name")]
    [InlineData("money_x", "x", null, "'money_x' is not a checklist name")]
    [InlineData("", "x", null, "'' is not a checklist name")]
    [InlineData("money", " ", null, "say what to look for")]
    [InlineData("money", "a\nb", null, "one line")]
    [InlineData("money", "x", "shop", "'shop' is not an app")]
    [InlineData("async", "x", null, "async is already on the checklist")]
    public void An_item_that_is_not_well_formed_or_whose_name_is_taken_is_refused(string name, string lookFor, string? app, string why)
    {
        Assert.Contains(why, Refusal(() => Checklist.Parse(null).Add(new(name, lookFor, app))));
    }

    [Fact]
    public void An_items_line_holds_300_characters_and_no_more()
    {
        var c = Checklist.Parse(null);
        c.Add(new("money", new string('x', 300)));

        Assert.Contains("300", Refusal(() => c.Reword("money", new string('x', 301), "human", null, At)));
    }

    [Fact]
    public void An_added_item_can_be_removed_and_a_standard_one_only_turned_off()
    {
        var c = Checklist.Parse(null);
        c.Add(Item("money"));
        c.Propose(new("reword", "money", false, "y", "why"), "J-071", At);
        c.Remove("money");

        Assert.Equal(Standard, Names(c.Items));
        Assert.Empty(c.Proposals);
        Assert.Contains("turn it off", Refusal(() => c.Remove("async")));
        Assert.Contains("no checklist item money", Refusal(() => c.Remove("money")));
        Assert.Contains("no checklist item money", Refusal(() => c.Turn("money", true, "human", At)));
        Assert.Contains("no checklist item money", Refusal(() => c.Reword("money", "x", "human", null, At)));
    }

    [Fact]
    public void A_proposal_changes_nothing_until_it_is_accepted()
    {
        var c = Checklist.Parse(null);
        c.Add(Item("money"));
        var before = c.Items.ToList();

        Assert.Equal(["C-1", "C-2", "C-3"],
        [
            c.Propose(new("reword", "money", false, "better", "clearer"), "J-071", At),
            c.Propose(new("remove", "async", false, null, "noise"), "J-071", At),
            c.Propose(new("remove", "money", false, null, "noise"), "J-072", At),
        ]);
        Assert.Equal(before, c.Items);

        Assert.Equal("money", c.Accept("C-1", At).Name);
        Assert.Equal(("better", "J-071", "clearer"), c.Items.Where(i => i.Name == "money").Select(i => (i.LookFor, i.By, i.Reason)).Single());
        c.Accept("c-2", At);
        Assert.False(c.Items.Single(i => i.Name == "async").On);
        c.Reject("C-3");
        Assert.Contains("money", Names(c.Items));
        Assert.Empty(c.Proposals);
        Assert.Contains("no proposal C-3", Refusal(() => c.Reject("C-3")));
    }

    [Fact]
    public void A_proposal_number_is_not_used_again_while_a_later_one_waits()
    {
        var c = Checklist.Parse(null);
        c.Propose(new("remove", "async", false, null, "noise"), "J-071", At);
        c.Propose(new("remove", "keyboard", false, null, "noise"), "J-071", At);
        c.Reject("C-1");

        Assert.Equal("C-3", c.Propose(new("remove", "dead-end", false, null, "noise"), "J-071", At));
    }

    /// <summary>A page that has not polled yet still shows the decided one: its Accept must not reach another.</summary>
    [Fact]
    public void A_decided_proposals_number_is_never_used_again()
    {
        var c = Checklist.Parse(null);
        c.Propose(new("remove", "async", false, null, "noise"), "J-071", At);
        c.Reject("C-1");

        Assert.Equal("C-2", Checklist.Parse(c.ToJson()).Propose(new("remove", "keyboard", false, null, "noise"), "J-071", At));
    }

    /// <summary>Taken for empty, the next change would write over everything that was added.</summary>
    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    public void A_file_that_cannot_be_read_is_refused(string json) =>
        Assert.Contains("checklist.json cannot be read", Refusal(() => Checklist.Parse(json)));

    /// <summary>Each item is part of claude's command line, which Windows caps, and of what one review must read.</summary>
    [Fact]
    public void It_holds_no_more_than_a_review_can_be_given()
    {
        var c = Checklist.Parse(null);
        for (var i = Standard.Length; i < Checklist.MaxItems; i++) c.Add(Item($"a-name-that-is-as-long-as-one-can-be-{i}"));

        Assert.Contains($"the checklist has {Checklist.MaxItems} items", Refusal(() => c.Add(Item("one-more"))));
        var line = DeepReviewLine(c.Items);
        Assert.True(line < 8191, $"{line} characters is too long for claude.cmd");
    }

    private static int DeepReviewLine(IReadOnlyList<ChecklistItem> items)
    {
        var dir = Path.Combine("C:", "Users", "someone", "code", "ai-factory", ".factory-runs", "jobs", "J-1000");
        return Factory.Cli.DeepReviewClaude.Arguments(Path.Combine(dir, "spec.md"), Path.Combine(dir, "deep-review-checklist.md"), Path.Combine(dir, "deep-review-settings.json"), dir, items)
            .Sum(a => a.Length + a.Count(ch => ch == '"') + 3);
    }

    [Fact]
    public void A_proposal_for_an_item_that_is_not_there_is_refused() =>
        Assert.Contains("no checklist item money", Refusal(() => Checklist.Parse(null).Propose(new("remove", "money", false, null, "noise"), "J-071", At)));
}
