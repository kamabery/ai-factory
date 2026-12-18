using System.Text.Json.Nodes;
using Factory.Server;
using Factory.Server.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>
/// Spec 30: a brief or product that says <c>- Prototype: yes</c> goes on to a prototype the human approves before any
/// spec is written (contract, "Idea sessions (dashboard)", step 3's prototype bullet, "The phase", "Advancing").
/// </summary>
public class ServerPrototypeFlowTests : ServerTestBase
{
    private const string Yes = "# Brief: Loans\n## Prototype\n- Prototype: yes - a new screen\n";
    private const string No = "# Brief: Loans\n## Prototype\n- Prototype: no - a standard list\n";

    private string SessionFile(string name) => Path.Combine(Home, "sessions", "S-001", name);

    private JsonObject Session() => JsonNode.Parse(Files.Text(SessionFile("session.json"))!)!.AsObject();

    private string Chat() => Files.Text(SessionFile("chat.json"))!;

    private void PutSession(string json)
    {
        Files.Put(SessionFile("session.json"), json);
        Files.Put(SessionFile("chat.json"), """{"messages":[{"role":"user","content":[{"type":"text","text":"hi"}]},{"role":"assistant","content":[]}]}""");
    }

    private void PutBoard(string ideas, string jobs = "[]") => Files.Put(Path.Combine(Home, "board.json"), $$"""{"jobs":{{jobs}},"ideas":{{ideas}}}""");

    private void PutIdeaFile(string idea, string name, string text) => Files.Put(Path.Combine([Home, "ideas", idea, .. name.Split('/')]), text);

    private int Turns() => Launcher.ReceivedCalls().Count(c => c.GetArguments()[0] is IReadOnlyList<string> a && a.SequenceEqual(new[] { "idea-turn", "S-001" }));

    /// <summary>A session whose <paramref name="tool"/> (submit_brief or submit_product) shows <paramref name="md"/>.</summary>
    private void PutShown(string session, string tool, string md)
    {
        var s = JsonNode.Parse(session)!.AsObject();
        s["pending"] = new JsonObject { ["id"] = "tu_2", ["name"] = tool, ["input"] = new JsonObject { ["markdown"] = md } };
        PutSession(s.ToJsonString());
    }

    // --- Confirm goes on to the prototype ------------------------------------------------------------

    [Fact]
    public void Confirming_a_brief_that_says_yes_starts_the_prototype_turn_not_the_specs()
    {
        PutShown("""{"id":"S-001","status":"idle","target":"a/b","text":"x"}""", "submit_brief", Yes);
        Factory.Run("new-idea", "Loans", "-Target", "a/b").Returns(CallResult.Done("I-003"));

        Assert.Equal(200, Ideas.Handle("POST", "S-001", "brief", null, "").Status);

        Assert.Contains("Now make the prototype", Chat());
        Assert.DoesNotContain("Now be the spec-writer", Chat());
        Assert.Equal(1, Turns());
    }

    [Fact]
    public void Confirming_a_brief_that_says_no_starts_the_specs_as_before()
    {
        PutShown("""{"id":"S-001","status":"idle","target":"a/b","text":"x"}""", "submit_brief", No);
        Factory.Run("new-idea", "Loans", "-Target", "a/b").Returns(CallResult.Done("I-003"));

        Ideas.Handle("POST", "S-001", "brief", null, "");

        Assert.Contains("Now be the spec-writer", Chat());
    }

    [Fact]
    public void A_new_target_that_says_yes_approves_its_bootstrap_and_makes_the_prototype_while_it_builds()
    {
        PutShown("""{"id":"S-001","status":"idle","text":"x","target":"me/fresh","newTarget":true,"scaffold":{"ui":"react"}}""", "submit_brief", Yes);
        Factory.Run("new-idea", "Loans", "-Target", "me/fresh", "-Scaffold", """{"ui":"react"}""").Returns(CallResult.Done("I-004 J-010"));

        Assert.Equal(200, Ideas.Handle("POST", "S-001", "brief", null, "").Status);

        Factory.Received(1).Run("approve", "J-010");
        Assert.Contains("Now make the prototype", Chat());
        Assert.Equal(1, Turns());
    }

    [Fact]
    public void A_repo_sessions_product_that_says_yes_makes_the_prototype_while_the_scaffold_builds()
    {
        var md = "# Product: Todo\n## Prototype\n- Prototype: yes - a new app\n## Features\n### A\n";
        PutShown("""{"id":"S-001","status":"idle","text":"x","target":"me/fresh","newTarget":true,"kind":"repo","scaffold":{"ui":"react"}}""", "submit_product", md);
        Factory.Run("new-idea", "Todo", "-Target", "me/fresh", "-Scaffold", """{"ui":"react"}""", "-Product", SessionFile("product.md")).Returns(CallResult.Done("I-004 J-010"));

        Ideas.Handle("POST", "S-001", "brief", null, "");

        Factory.Received(1).Run("approve", "J-010");
        Assert.Contains("Now make the prototype", Chat());
        Assert.Equal(1, Turns());
    }

    // --- Approve ------------------------------------------------------------------------------------

    private const string Shown = "\"pending\":{\"id\":\"tu_9\",\"name\":\"submit_prototype\",\"input\":{\"summary\":\"two screens\"}}";

    [Fact]
    public void Approve_runs_prototype_approve_and_an_existing_target_goes_on_to_the_specs()
    {
        PutSession($$"""{"id":"S-001","status":"idle","target":"a/b","idea":"I-003",{{Shown}}}""");

        var r = Ideas.Handle("POST", "S-001", "prototype-approve", null, "");

        Assert.Equal(200, r.Status);
        Factory.Received(1).Run("prototype-approve", "I-003");
        Assert.Null(Session()["pending"]);
        Assert.Contains("The human approved the prototype", Chat());
        Assert.Contains("Now be the spec-writer", Chat());
        Assert.Equal(1, Turns());
    }

    [Fact]
    public void Approve_is_refused_with_no_prototype_shown_or_when_the_factory_refuses()
    {
        PutSession("""{"id":"S-001","status":"idle","target":"a/b","idea":"I-003","pending":null}""");
        Assert.Equal("""{"ok":false,"message":"there is no prototype to approve"}""", Ideas.Handle("POST", "S-001", "prototype-approve", null, "").Body);

        PutSession($$"""{"id":"S-001","status":"idle","target":"a/b","idea":"I-003",{{Shown}}}""");
        Factory.Run("prototype-approve", "I-003").Returns(CallResult.Refuse("prototype-approve refused: I-003 is done"));
        Assert.Equal(409, Ideas.Handle("POST", "S-001", "prototype-approve", null, "").Status);
        Assert.NotNull(Session()["pending"]);
        Assert.Equal(0, Turns());
    }

    // P1 (S-036): the turn wrote the prototype and said so, but never called submit_prototype. Its files stand for it
    // once the session is idle: Approve answers in plain text, as there is no tool call to answer.
    [Fact]
    public void Approve_takes_a_written_prototype_the_turn_did_not_submit()
    {
        PutSession("""{"id":"S-001","status":"idle","target":"a/b","idea":"I-003","pending":null}""");
        PutBoard("""[{"id":"I-003","status":"drafting"}]""");
        PutIdeaFile("I-003", "brief.md", Yes);
        PutIdeaFile("I-003", "prototype/index.html", "<p>hi</p>");

        var r = Ideas.Handle("POST", "S-001", "prototype-approve", null, "");

        Assert.Equal(200, r.Status);
        Factory.Received(1).Run("prototype-approve", "I-003");
        var last = JsonNode.Parse(Chat())!["messages"]!.AsArray()[^1]!;
        Assert.Equal("text", (string?)last["content"]![0]!["type"]);
        Assert.Contains("The human approved the prototype", (string?)last["content"]![0]!["text"]);
        Assert.Equal(1, Turns());
    }

    [Fact]
    public void Approve_with_nothing_submitted_still_needs_written_files_and_an_idle_session()
    {
        PutBoard("""[{"id":"I-003","status":"drafting"}]""");
        PutIdeaFile("I-003", "brief.md", Yes);
        PutSession("""{"id":"S-001","status":"idle","target":"a/b","idea":"I-003","pending":null}""");
        Assert.Equal(409, Ideas.Handle("POST", "S-001", "prototype-approve", null, "").Status);

        PutIdeaFile("I-003", "prototype/index.html", "<p>hi</p>");
        PutSession("""{"id":"S-001","status":"running","target":"a/b","idea":"I-003","pending":null}""");
        Assert.Equal(409, Ideas.Handle("POST", "S-001", "prototype-approve", null, "").Status);
        Factory.DidNotReceive().Run("prototype-approve", Arg.Any<string>());
    }

    [Fact]
    public void Approve_while_the_bootstrap_builds_waits_for_its_merge_and_the_sweep_then_starts_the_specs()
    {
        PutSession($$"""{"id":"S-001","status":"idle","target":"me/fresh","newTarget":true,"idea":"I-004","bootstrap":"J-010",{{Shown}}}""");
        PutBoard("""[{"id":"I-004","status":"waiting","prototype":"approved"}]""", """[{"id":"J-010","stage":"build"}]""");
        PutIdeaFile("I-004", "brief.md", Yes);

        Ideas.Handle("POST", "S-001", "prototype-approve", null, "");

        Assert.Contains("once bootstrap job J-010 merges", Chat());
        Assert.Equal(0, Turns());

        PutBoard("""[{"id":"I-004","status":"drafting","prototype":"approved"}]""", """[{"id":"J-010","stage":"done"}]""");
        Ideas.Sweep();
        Assert.Equal(1, Turns());
        Assert.NotNull(Session()["specsStarted"]);
    }

    [Fact]
    public void A_repo_sessions_approve_ends_its_prototype_phase_and_starts_no_turn()
    {
        PutSession($$"""{"id":"S-001","status":"idle","target":"me/fresh","newTarget":true,"kind":"repo","idea":"I-004","bootstrap":"J-010",{{Shown}}}""");

        Ideas.Handle("POST", "S-001", "prototype-approve", null, "");

        Factory.Received(1).Run("prototype-approve", "I-004");
        Assert.Contains("Say nothing more", Chat());
        Assert.Equal(0, Turns());
    }

    [Fact]
    public void Change_answers_the_shown_prototype_with_the_humans_words()
    {
        PutSession($$"""{"id":"S-001","status":"idle","target":"a/b","idea":"I-003",{{Shown}}}""");

        Ideas.Handle("POST", "S-001", "reply", null, """{"text":"bigger table"}""");

        Assert.Contains("bigger table", Chat());
        Assert.Equal(1, Turns());
    }

    // --- the sweep and the phase ---------------------------------------------------------------------

    [Fact]
    public void The_sweep_starts_no_spec_turn_while_the_prototype_waits()
    {
        PutSession("""{"id":"S-001","status":"idle","target":"me/fresh","newTarget":true,"idea":"I-004","bootstrap":"J-010"}""");
        PutBoard("""[{"id":"I-004","status":"drafting"}]""", """[{"id":"J-010","stage":"done"}]""");
        PutIdeaFile("I-004", "brief.md", Yes);

        Ideas.Sweep();

        Assert.Equal(0, Turns());
        Assert.Null(Session()["specsStarted"]);
    }

    [Theory]
    [InlineData(Yes, null, true, """{"name":"prototype","files":2}""")]
    [InlineData(Yes, "approved", true, """{"name":"scaffold","job":"J-010","stage":"build","pr":null}""")]
    [InlineData(No, null, false, """{"name":"scaffold","job":"J-010","stage":"build","pr":null}""")]
    public void The_summary_shows_the_prototype_phase_before_the_scaffold(string brief, string? approved, bool files, string phase)
    {
        PutSession("""{"id":"S-001","status":"idle","target":"me/fresh","newTarget":true,"idea":"I-004","bootstrap":"J-010"}""");
        PutBoard($$"""[{"id":"I-004","status":"waiting","prototype":{{(approved is null ? "null" : $"\"{approved}\"")}}}]""", """[{"id":"J-010","stage":"build"}]""");
        PutIdeaFile("I-004", "brief.md", brief);
        if (files)
        {
            PutIdeaFile("I-004", "prototype/index.html", "<h1>x</h1>");
            PutIdeaFile("I-004", "prototype/css/app.css", "h1{}");
        }

        Assert.Equal(phase, JsonNode.Parse(Reads.Session("S-001").Body)!["phase"]!.ToJsonString());
    }

    [Fact]
    public void A_repo_sessions_product_puts_it_in_the_prototype_phase()
    {
        PutSession("""{"id":"S-001","status":"idle","target":"me/fresh","newTarget":true,"kind":"repo","idea":"I-004","bootstrap":"J-010"}""");
        PutBoard("""[{"id":"I-004","status":"waiting","kind":"repo"}]""", """[{"id":"J-010","stage":"build"}]""");
        PutIdeaFile("I-004", "product.md", "# Product: Todo\n## Prototype\n- Prototype: yes - a new app\n");

        Assert.Equal("""{"name":"prototype","files":0}""", JsonNode.Parse(Reads.Session("S-001").Body)!["phase"]!.ToJsonString());
    }

    // --- serving the prototype -----------------------------------------------------------------------

    [Fact]
    public void A_prototype_file_is_served_sandboxed_and_anything_else_is_refused()
    {
        PutIdeaFile("I-004", "prototype/css/app.css", "h1{}");

        var r = Prototypes.Serve("I-004", "css/app.css");

        Assert.Equal(Path.Combine(Home, "ideas", "I-004", "prototype", "css", "app.css"), r.FilePath);
        Assert.Equal("sandbox allow-scripts; default-src 'self' 'unsafe-inline' data:", r.Headers!["Content-Security-Policy"]);
        Assert.Equal(400, Prototypes.Serve("I-004", "../brief.md").Status);
        Assert.Equal(400, Prototypes.Serve("I-004", "notes.md").Status);
    }
}
