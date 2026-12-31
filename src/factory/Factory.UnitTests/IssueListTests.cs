using System.Text.Json.Nodes;
using Factory.Core;

namespace Factory.UnitTests;

/// <summary>What may happen to an issue (contract, "Issues").</summary>
public class IssueListTests
{
    private const string At = "2026-12-29T10:00:00.000Z", Later = "2026-12-30T10:00:00.000Z";
    private static readonly DateTimeOffset Clock = DateTimeOffset.Parse(Later, System.Globalization.CultureInfo.InvariantCulture);
    private readonly IssueList _list = new();

    private static IssueAdvice New(string kind = "template", string title = "No image pull") => new("two failed deploys", null, kind, title, "It fails", "No order", "IaC/app.tf");
    private static IssueProposal Plan(string? templates = null, string? kind = null, string? person = null, string? ask = null) =>
        new("Order them", ["depends_on", "A test"], "Small", "No order", "IaC/app.tf", "J-068", templates, kind, person, ask);

    private string Status(string id) => IssueList.Status(_list.Find(id));
    private static string Refused(Action act) => Assert.Throws<FactoryException>(act).Message;

    private string Writing(string kind = "template")
    {
        var id = _list.Add("It breaks", kind, kind == "app" ? "o/shop" : null, null, At);
        _list.Propose(id, At);
        _list.Start(id, At);
        return id;
    }

    [Fact]
    public void A_repeat_adds_its_job_to_the_issue_and_makes_no_new_one()
    {
        Assert.Equal("added ISS-1: No image pull", _list.Record(New(), "J-070", At));
        Assert.Equal("ISS-1 met again", _list.Record(new("again", "iss-1"), "J-071", At));
        _list.Record(new("a re-run evaluation", "ISS-1"), "J-071", At);

        Assert.Equal(["J-070 two failed deploys", "J-071 again"], IssueList.Jobs(Assert.Single(_list.Items)).Select(j => $"{j["job"]} {j["note"]}"));
        Assert.Contains("no issue ISS-9", Refused(() => _list.Record(new("x", "ISS-9"), "J-071", At)));
    }

    [Fact]
    public void A_fixed_one_that_is_met_again_reopens_and_a_dismissed_one_stays_dismissed()
    {
        _list.Record(New(), "J-070", At);
        _list.Fix("ISS-1", "PR #35");
        Assert.Equal("ISS-1 came back", _list.Record(new("again", "ISS-1"), "J-080", Later));
        var i = _list.Find("ISS-1");
        Assert.Equal(("open", true, Later, null), (IssueList.Status(i), (bool)i["again"]!, (string?)i["openedAt"], i["fix"]));

        _list.Dismiss("ISS-1", "not ours");
        Assert.Equal("ISS-1 met again", _list.Record(new("again", "ISS-1"), "J-081", Later));
        Assert.Equal("dismissed", Status("ISS-1"));
    }

    [Fact]
    public void The_persons_issue_keeps_their_words_and_its_title_is_the_first_sentence()
    {
        var id = _list.Add(" The chart jumps when I zoom. I expected it\nto stay. ", "app", "o/shop", "J-070", At);

        var i = _list.Find(id);
        Assert.Equal(("The chart jumps when I zoom", "The chart jumps when I zoom. I expected it\nto stay.", "human", "o/shop"),
            ((string?)i["title"], (string?)i["what"], (string?)i["by"], IssueList.App(i)));
        Assert.Equal("J-070", (string?)Assert.Single(IssueList.Jobs(i))["job"]);
        Assert.Equal(100, ((string)_list.Find(_list.Add(new string('x', 300), "unsure", null, null, At))["title"]!).Length);
        Assert.Contains("say what is wrong", Refused(() => _list.Add(" ", "factory", null, null, At)));
        Assert.Contains("name the app", Refused(() => _list.Add("x", "app", null, null, At)));
        Assert.Contains("'outside' is not", Refused(() => _list.Add("x", "outside", null, null, At)));
    }

    [Fact]
    public void A_fix_is_proposed_changed_as_asked_and_approved_before_anything_builds_it()
    {
        var id = Writing();
        Assert.Contains("approve needs ISS-1 proposed, and it is writing", Refused(() => _list.Approve(id, "J-081")));
        Assert.Null(_list.Take(id, Plan(), null, 0.5, At));
        Assert.Equal(("proposed", "Order them"), (Status(id), (string?)_list.Find(id)["proposal"]!["fix"]));

        _list.Say(id, "Keep it public", At);
        Assert.Equal(("writing", "Keep it public"), (Status(id), (string?)_list.Find(id)["said"]![0]));
        _list.Start(id, At);
        _list.Take(id, Plan(), null, 0.25, At);
        Assert.Equal(0.75, (double)_list.Find(id)["try"]!["costUsd"]!);
        _list.Approve(id, "J-081");
        Assert.Equal(("fixing", "J-081"), (Status(id), (string?)_list.Find(id)["job"]));

        _list.Drop(id, Later);
        Assert.Equal(("open", null, null), (Status(id), _list.Find(id)["job"], _list.Find(id)["proposal"]));
    }

    [Fact]
    public void Not_now_leaves_it_open_with_nothing_kept_of_the_proposal()
    {
        var id = Writing();
        _list.Take(id, Plan(), null, null, At);
        _list.Reject(id);

        Assert.Equal(("open", null, 0), (Status(id), _list.Find(id)["proposal"], _list.Find(id)["said"]!.AsArray().Count));
    }

    [Fact]
    public void With_no_cause_found_it_asks_and_the_answer_starts_it_again()
    {
        var id = Writing("app");
        _list.Take(id, Plan(ask: "Which page?"), null, null, At);
        Assert.Equal(("asking", "Which page?", null), (Status(id), (string?)_list.Find(id)["ask"], _list.Find(id)["cause"]));

        Assert.Contains("say what should be different", Refused(() => _list.Say(id, " ", At)));
        _list.Say(id, "The list", At);
        Assert.Equal(("writing", null, id), (Status(id), _list.Find(id)["ask"], _list.Due(Clock)));
    }

    [Fact]
    public void An_apps_issue_that_came_from_the_templates_adds_one_template_issue()
    {
        var id = Writing("app");
        var also = _list.Take(id, Plan(templates: "The list loses its filter"), null, null, At);

        Assert.Equal(("ISS-2", "template", "ISS-1"), (also, IssueList.Kind(_list.Find("ISS-2")), (string?)_list.Find("ISS-2")["by"]));
        Assert.Equal("J-068", (string?)Assert.Single(IssueList.Jobs(_list.Find("ISS-2")))["job"]);
        _list.Say(id, "Again", At);
        Assert.Null(_list.Take(id, Plan(templates: "The list loses its filter"), null, null, At));
        Assert.Equal(2, _list.Items.Count);
    }

    /// <summary>It closes nothing by itself, and there is nothing to approve.</summary>
    [Theory]
    [InlineData("fixed")]
    [InlineData("dismissed")]
    public void A_suggestion_to_close_it_waits_for_the_person(string close)
    {
        var id = Writing("unsure");
        _list.Take(id, new("PR #35 orders it", [], "", Close: close, Shows: "line 40"), null, null, At);

        var p = _list.Find(id)["proposal"]!;
        Assert.Equal(("proposed", "unsure", close, "PR #35 orders it", "line 40"), (Status(id), IssueList.Kind(_list.Find(id)), (string?)p["close"], (string?)p["fix"], (string?)p["shows"]));
        Assert.Contains("nothing to build", Refused(() => _list.Approve(id, "J-081")));
        if (close == "fixed") _list.Fix(id, "PR #35 orders it"); else _list.Dismiss(id, "PR #35 orders it");
        Assert.Equal((close, "PR #35 orders it"), (Status(id), (string?)_list.Find(id)["fix"]));
    }

    [Fact]
    public void What_a_fix_adds_to_a_hosted_apps_bill_is_kept_for_the_person()
    {
        var id = Writing();
        _list.Take(id, Plan() with { Cost = "Nothing a month" }, null, null, At);

        Assert.Equal("Nothing a month", (string?)_list.Find(id)["proposal"]!["cost"]);
    }

    [Fact]
    public void What_a_proposal_could_not_check_is_kept_for_the_person()
    {
        var id = Writing();
        _list.Take(id, Plan() with { Unchecked = ["That it compiles"] }, null, null, At);

        Assert.Equal("That it compiles", (string?)_list.Find(id)["proposal"]!["unchecked"]![0]);
    }

    [Fact]
    public void An_unsure_one_is_placed_by_its_proposal_and_the_factorys_waits_for_a_human_session()
    {
        var id = Writing("unsure");
        Assert.Contains("no '- Kind: template'", Refused(() => _list.Take(id, Plan(), null, null, At)));
        _list.Take(id, Plan(kind: "factory"), null, null, At);
        // It was read in the templates' clone, which cannot show the factory's cause: it is read again in the factory's own.
        Assert.Equal(("writing", "factory", null, id), (Status(id), IssueList.Kind(_list.Find(id)), _list.Find(id)["proposal"], _list.Due(Clock)));
        _list.Start(id, At);
        _list.Take(id, Plan(), null, null, At);
        Assert.Equal("proposed", Status(id));
        Assert.Contains("a human session", Refused(() => _list.Approve(id, "J-081")));

        var other = Writing("unsure");
        _list.Take(other, Plan(kind: "template"), null, null, At);
        Assert.Equal(("proposed", "template"), (Status(other), IssueList.Kind(_list.Find(other))));
    }

    [Fact]
    public void A_fix_no_job_may_make_cannot_be_approved()
    {
        var id = Writing();
        _list.Take(id, Plan(person: "it is in .claude/"), null, null, At);

        Assert.Equal("issue refused: no job may make ISS-1's fix: it is in .claude/", Refused(() => _list.Approve(id, "J-1")));
    }

    [Fact]
    public void A_failed_proposal_is_tried_once_more_and_a_usage_limit_is_no_attempt()
    {
        var id = Writing();
        _list.Limit(id, "limit", "2026-12-30T10:00:00.000Z", 0.1);
        Assert.Null(_list.Due(Clock));
        Assert.Equal(id, _list.Due(Clock.AddMinutes(2)));

        _list.Start(id, At);
        Assert.False(_list.Fail(id, "no file", 0.1, At));
        Assert.Equal(id, _list.Due(Clock));
        _list.Start(id, At);
        Assert.True(_list.Fail(id, "no file", 0.1, At));
        Assert.Equal(("open", "no file", 0.3, null), (Status(id), (string?)_list.Find(id)["try"]!["detail"], (double)_list.Find(id)["try"]!["costUsd"]!, _list.Due(Clock)));
    }

    [Fact]
    public void The_oldest_request_is_due_first()
    {
        _list.Add("a", "template", null, null, At);
        _list.Add("b", "template", null, null, At);
        _list.Propose("ISS-2", At);
        _list.Propose("ISS-1", Later);

        Assert.Equal("ISS-2", _list.Due(Clock));
    }

    [Fact]
    public void Two_that_are_the_same_become_one_with_both_their_jobs()
    {
        _list.Record(New(), "J-070", At);
        _list.Record(New(title: "Cannot pull"), "J-071", At);
        _list.Record(New("factory"), "J-071", At);

        Assert.Contains("not of the same kind", Refused(() => _list.Join("ISS-3", "ISS-1")));
        Assert.Contains("is that issue", Refused(() => _list.Join("ISS-1", "ISS-1")));
        _list.Join("ISS-2", "ISS-1");
        Assert.Equal(["J-070", "J-071"], IssueList.Jobs(_list.Find("ISS-1")).Select(j => (string?)j["job"]));
        Assert.Equal(("ISS-1", 2), (IssueList.Id(_list.Find("ISS-2")), _list.Items.Count));
        Assert.Equal("ISS-4", _list.Add("x", "factory", null, null, At));
    }

    [Fact]
    public void Closing_one_says_what_or_why_and_it_can_be_opened_again()
    {
        _list.Record(New(), "J-070", At);
        Assert.Contains("say what fixed it", Refused(() => _list.Fix("ISS-1", " ")));
        Assert.Contains("say why", Refused(() => _list.Dismiss("ISS-1", "")));
        _list.Dismiss("ISS-1", "not ours");
        Assert.Contains("it is dismissed", Refused(() => _list.Fix("ISS-1", "x")));
        _list.Reopen("ISS-1", Later);
        Assert.Equal("open", Status("ISS-1"));
    }

    [Fact]
    public void What_an_evaluation_found_is_held_until_its_third_job()
    {
        _list.Record(New(), "J-070", At);
        _list.Record(new("again", "ISS-1"), "J-071", At);
        _list.Record(new("a re-run evaluation", "ISS-1"), "J-071", At);
        Assert.True(IssueList.Held(_list.Find("ISS-1")));

        _list.Record(new("again", "ISS-1"), "J-072", At);
        Assert.False(IssueList.Held(_list.Find("ISS-1")));
    }

    [Fact]
    public void A_serious_one_is_not_held_and_a_known_one_can_become_serious()
    {
        _list.Record(New() with { Serious = "security: a code leaks" }, "J-070", At);
        Assert.Equal((false, "security: a code leaks"), (IssueList.Held(_list.Find("ISS-1")), (string?)_list.Find("ISS-1")["serious"]));

        _list.Record(New(title: "b"), "J-070", At);
        _list.Record(new("again", "ISS-2", Serious: "data was lost"), "J-071", At);
        Assert.False(IssueList.Held(_list.Find("ISS-2")));
        _list.Record(new("again", "ISS-2"), "J-072", At);
        Assert.Equal("data was lost", (string?)_list.Find("ISS-2")["serious"]);

        _list.Record(New(title: "c"), "J-070", At);
        Assert.Contains("say why", Refused(() => _list.Serious("ISS-3", " ")));
        _list.Serious("ISS-3", "security");
        Assert.False(IssueList.Held(_list.Find("ISS-3")));
    }

    [Fact]
    public void Joining_a_serious_one_makes_the_other_serious()
    {
        _list.Record(New(), "J-070", At);
        _list.Record(New(title: "b") with { Serious = "security" }, "J-070", At);
        _list.Join("ISS-2", "ISS-1");
        Assert.Equal("security", (string?)_list.Find("ISS-1")["serious"]);
    }

    /// <summary>The person has seen it, so going back to open does not take it off the board.</summary>
    [Theory]
    [InlineData("reject")]
    [InlineData("fail")]
    [InlineData("drop")]
    public void One_the_person_took_up_stays_on_the_board_when_it_is_open_again(string how)
    {
        _list.Record(New(), "J-070", At);
        _list.Propose("ISS-1", At);
        _list.Start("ISS-1", At);
        if (how == "fail")
        {
            _list.Fail("ISS-1", "stopped", null, At);
            _list.Start("ISS-1", At);
            _list.Fail("ISS-1", "stopped", null, At);
        }
        else _list.Take("ISS-1", Plan(), null, null, At);
        if (how == "reject") _list.Reject("ISS-1");
        if (how == "drop")
        {
            _list.Approve("ISS-1", "J-081");
            _list.Drop("ISS-1", Later);
        }

        Assert.Equal(("open", false), (Status("ISS-1"), IssueList.Held(_list.Find("ISS-1"))));
    }

    [Fact]
    public void Joining_one_that_is_on_the_board_puts_the_other_there()
    {
        _list.Record(New(kind: "factory"), "J-070", At);
        _list.Record(New(kind: "factory", title: "b"), "J-071", At);
        _list.Join("ISS-2", "ISS-1");
        Assert.True(IssueList.Held(_list.Find("ISS-1")));

        _list.Add("It stops", "factory", null, null, At);
        _list.Join("ISS-3", "ISS-1");
        Assert.False(IssueList.Held(_list.Find("ISS-1")));
    }

    /// <summary>Theirs, one found through theirs, one a fix did not hold for, one they opened again, and any that is not open.</summary>
    [Fact]
    public void What_the_person_has_a_hand_in_is_never_held()
    {
        var app = Writing("app");
        _list.Take(app, Plan(templates: "The list loses its filter"), null, null, At);
        Assert.Equal([false, false], _list.Items.Select(IssueList.Held));

        _list.Record(New(), "J-070", At);
        _list.Fix("ISS-3", "PR #35");
        Assert.False(IssueList.Held(_list.Find("ISS-3")));
        _list.Record(new("again", "ISS-3"), "J-071", At);
        Assert.False(IssueList.Held(_list.Find("ISS-3")));

        _list.Record(New(title: "b"), "J-070", At);
        _list.Dismiss("ISS-4", "not ours");
        _list.Reopen("ISS-4", Later);
        Assert.False(IssueList.Held(_list.Find("ISS-4")));
    }

    [Fact]
    public void It_is_read_back_as_it_was_and_ids_are_not_used_twice()
    {
        _list.Record(New(), "J-070", At);
        _list.Record(New(title: "b"), "J-070", At);
        _list.Join("ISS-2", "ISS-1");

        var back = IssueList.Parse(_list.ToJson());
        Assert.Equal(_list.ToJson(), back.ToJson());
        Assert.Equal("ISS-3", back.Add("c", "factory", null, null, At));
        Assert.Contains("cannot be read", Refused(() => IssueList.Parse("[")));
        Assert.Contains("cannot be read", Refused(() => IssueList.Parse("[]")));
        Assert.Empty(IssueList.Parse(" ").Items);
    }

    [Fact]
    public void The_sort_of_the_old_lessons_imports_open_and_closed_entries()
    {
        static JsonObject E(string json) => JsonNode.Parse(json)!.AsObject();
        _list.Import(E("""{"kind":"template","title":"t","what":"w","jobs":[{"job":"J-1","note":"n"},{"job":"J-2","note":"m"}]}"""), At);
        _list.Import(E("""{"kind":"factory","title":"t","what":"w","status":"fixed","fix":"PR #1"}"""), At);

        Assert.Equal(("open", 2, "J-1"), (Status("ISS-1"), IssueList.Jobs(_list.Find("ISS-1")).Count(), (string?)_list.Find("ISS-1")["by"]));
        Assert.Equal(("fixed", "PR #1"), (Status("ISS-2"), (string?)_list.Find("ISS-2")["fix"]));
        Assert.Contains("has no what", Refused(() => _list.Import(E("""{"kind":"factory","title":"t"}"""), At)));
        Assert.Contains("not a kind", Refused(() => _list.Import(E("""{"kind":"x"}"""), At)));
        Assert.Contains("not 'fixing'", Refused(() => _list.Import(E("""{"kind":"factory","status":"fixing"}"""), At)));
    }
}
