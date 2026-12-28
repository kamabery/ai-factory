using System.Text.Json.Nodes;
using Factory.Server;
using Factory.Server.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>Spec 40, U2 and U3: a job leads back to its idea's conversation, and an idea without one can start it.</summary>
public class ServerIdeaSessionTests : ServerTestBase
{
    private string SessionFile(string id, string name = "session.json") => Path.Combine(Home, "sessions", id, name);

    private JsonObject Session(string id) => JsonNode.Parse(Files.Text(SessionFile(id))!)!.AsObject();

    private void PutSession(string id, string status, string idea = "I-003") =>
        Files.Put(SessionFile(id), $$"""{"id":"{{id}}","status":"{{status}}","idea":"{{idea}}"}""");

    private void PutIdea(string status, string more = "", string jobs = "[]") => Files.Put(Path.Combine(Home, "board.json"),
        $$"""{"jobs":{{jobs}},"ideas":[{"id":"I-003","text":"Overdue count","status":"{{status}}","target":"me/app"{{more}}}]}""");

    private int Turns() => Launcher.ReceivedCalls().Count(c => c.GetArguments()[0] is IReadOnlyList<string> a && a[0] == "idea-turn");

    [Fact]
    public void An_ideas_session_is_the_open_one_else_the_last_one()
    {
        PutIdea("done");
        Assert.Equal("""{"id":null}""", Reads.IdeaSession("I-003").Body);
        PutSession("S-001", "closed", "I-009");
        PutSession("S-002", "closed");
        PutSession("S-010", "closed");
        Assert.Equal("""{"id":"S-010"}""", Reads.IdeaSession("I-003").Body);
        PutSession("S-002", "idle");
        Assert.Equal("""{"id":"S-002"}""", Reads.IdeaSession("I-003").Body);
    }

    /// <summary>A closed one cannot be talked to, so an idea still being specced has none: its window offers a new one.</summary>
    [Fact]
    public void A_closed_session_is_none_while_the_idea_is_still_drafting()
    {
        PutIdea("drafting");
        PutSession("S-002", "closed");

        Assert.Equal("""{"id":null}""", Reads.IdeaSession("I-003").Body);
    }

    [Fact]
    public void An_idea_with_specs_waiting_starts_a_session_that_knows_the_brief_and_can_change_them()
    {
        PutIdea("drafting", jobs: """[{"id":"J-005","stage":"backlog","idea":"I-003","title":"Count"},{"id":"J-006","stage":"done","idea":"I-003","title":"Old"},{"id":"J-007","stage":"backlog","idea":"I-003","title":"Clear"}]""");
        Files.Put(Path.Combine(Home, "ideas", "I-003", "brief.md"), "# Brief: Overdue count");
        Files.Put(Path.Combine(Home, "jobs", "J-005", "spec.md"), "# Spec: Count");
        Files.Put(Path.Combine(Home, "jobs", "J-007", "spec.md"), "# Spec: Clear");

        Assert.Equal("""{"ok":true,"message":"S-001"}""", Ideas.Resume("I-003").Body);

        var s = Session("S-001");
        Assert.Equal(("I-003", "me/app", "Overdue count"), ((string?)s["idea"], (string?)s["target"], (string?)s["text"]));
        Assert.Equal(["1 Count backlog J-005", "2 Clear backlog J-007"], s["specs"]!.AsArray().Select(x => $"{x!["k"]} {x["title"]} {x["decision"]} {x["job"]}"));
        Assert.Equal("# Spec: Clear", Files.Text(Path.Combine(Home, "ideas", "I-003", "spec-2.md")));
        var chat = Files.Text(SessionFile("S-001", "chat.json"))!;
        Assert.Contains("# Brief: Overdue count", chat);
        Assert.Contains("# Spec: Clear", chat);
        Assert.Contains("revise_spec", chat);
        Assert.Equal(1, Turns());
        Factory.Received(1).Run("clone-target", "me/app", Arg.Any<string>());
        Factory.DidNotReceive().Run("new-idea", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public void An_idea_with_no_specs_yet_goes_on_to_write_them_on_its_base()
    {
        PutIdea("drafting", ",\"base\":\"J-002\"");
        Files.Put(Path.Combine(Home, "ideas", "I-003", "brief.md"), "# Brief: Overdue count");

        Assert.Equal(200, Ideas.Resume("I-003").Status);

        Assert.Contains("submit_specs", Files.Text(SessionFile("S-001", "chat.json")));
        Assert.Equal("J-002", (string?)Session("S-001")["base"]);
        Factory.Received(1).Run("clone-target", "me/app", Arg.Any<string>(), "-Base", "J-002");
    }

    [Fact]
    public void It_is_refused_for_an_idea_that_is_decided_has_no_brief_is_an_epic_or_has_an_open_session()
    {
        string Refusal() { var r = Ideas.Resume("I-003"); Assert.NotEqual(200, r.Status); return (string)JsonNode.Parse(r.Body)!["message"]!; }

        PutIdea("done");
        Assert.Equal("I-003 is done", Refusal());
        PutIdea("drafting", ",\"kind\":\"epic\"");
        Assert.Equal("I-003 is an epic: start its features from its page", Refusal());
        PutIdea("drafting");
        Assert.Equal("I-003 has no brief: start a new idea", Refusal());
        Files.Put(Path.Combine(Home, "ideas", "I-003", "brief.md"), "# Brief: x");
        PutSession("S-004", "idle");
        Assert.Equal("S-004 is already open for I-003", Refusal());
        Assert.Equal(0, Turns());
    }
}
