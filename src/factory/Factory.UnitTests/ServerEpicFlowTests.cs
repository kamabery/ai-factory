using System.Text.Json.Nodes;
using Factory.Server;
using Factory.Server.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>
/// Spec 32: a brief confirmed as an epic becomes an epic idea with no specs, and its card starts each feature in a
/// session of its own (contract, "Ideas", "Epics"; "Idea sessions (dashboard)").
/// </summary>
public class ServerEpicFlowTests : ServerTestBase
{
    private const string EpicMd = "# Epic: Goodbye modes\nWays to say goodbye.\n## Features\n### Bye flag\nSay bye.\n### Wave flag\nWave.\n";
    private const string ProductJson =
        """{"features":[{"k":1,"heading":"Bye flag","text":"Say bye.","idea":null},{"k":2,"heading":"Wave flag","text":"Wave.","idea":null}],"next":1,"home":null}""";

    private readonly ProductReads _products;

    public ServerEpicFlowTests()
    {
        _products = new ProductReads(Factory, Clock);
        Factory.Run("product", "I-007").Returns(CallResult.Done(ProductJson));
    }

    private IdeaSessions Sut => new(Factory, Launcher, Paths, Files, Settings, Board, Sessions, Jobs, Sync, State, Opts, Clock, _products, Prototypes, Gate);

    private string SessionFile(string id, string name) => Path.Combine(Home, "sessions", id, name);

    private JsonObject Session(string id = "S-001") => JsonNode.Parse(Files.Text(SessionFile(id, "session.json"))!)!.AsObject();

    private int Turns(string id = "S-001") => Launcher.ReceivedCalls().Count(c => c.GetArguments()[0] is IReadOnlyList<string> a && a.SequenceEqual(new[] { "idea-turn", id }));

    [Fact]
    public void Confirming_a_brief_with_an_epic_records_an_epic_idea_writes_the_brief_and_closes_the_session()
    {
        var pending = new JsonObject { ["id"] = "tu_1", ["name"] = "submit_brief", ["input"] = new JsonObject { ["markdown"] = "# Brief: Goodbye", ["epic"] = EpicMd } };
        Files.Put(SessionFile("S-001", "session.json"), new JsonObject { ["id"] = "S-001", ["status"] = "idle", ["target"] = "me/hello", ["pending"] = pending }.ToJsonString());
        Files.Put(SessionFile("S-001", "chat.json"), """{"messages":[{"role":"user","content":[{"type":"text","text":"hi"}]},{"role":"assistant","content":[]}]}""");
        var epicFile = SessionFile("S-001", "epic.md");
        Factory.Run("new-idea", "Goodbye modes", "-Target", "me/hello", "-Epic", epicFile).Returns(CallResult.Done("I-007"));

        var r = Sut.Handle("POST", "S-001", "brief", null, "");

        Assert.Equal(200, r.Status);
        Assert.Equal(EpicMd + Environment.NewLine, Files.Text(epicFile));
        Assert.Equal("# Brief: Goodbye" + Environment.NewLine, Files.Text(Path.Combine(Home, "ideas", "I-007", "brief.md")));
        Assert.Equal(("I-007", "closed", null), ((string?)Session()["idea"], (string?)Session()["status"], (string?)Session()["pending"]));
        Assert.Equal(0, Turns());
    }

    [Fact]
    public void Implement_on_an_epic_opens_a_feature_session_with_the_epic_and_no_home()
    {
        Files.Put(Path.Combine(Home, "board.json"),
            """{"jobs":[],"ideas":[{"id":"I-007","status":"drafting","target":"me/hello","text":"Goodbye modes","kind":"epic","epic":"docs/epics/goodbye-modes.md","features":[]}]}""");

        var r = Sut.Implement("I-007");

        Assert.Equal("""{"ok":true,"message":"S-001"}""", r.Body);
        Assert.Equal(("I-007", "Bye flag", null), ((string?)Session()["from"], (string?)Session()["feature"], (string?)Session()["home"]));
        var chat = Files.Text(SessionFile("S-001", "chat.json"))!;
        Assert.Contains("docs/epics/goodbye-modes.md", chat);
        Assert.Contains("Say bye.", chat);
        Assert.DoesNotContain("docs/PRODUCT.md", chat);
    }

    private void OnBoard(string? openSessionOn = null)
    {
        Files.Put(Path.Combine(Home, "board.json"),
            """{"jobs":[],"ideas":[{"id":"I-007","status":"drafting","target":"me/hello","text":"Goodbye modes","kind":"epic","epic":"docs/epics/goodbye-modes.md","features":[]}]}""");
        if (openSessionOn is not null)
            Files.Put(SessionFile("S-001", "session.json"), new JsonObject { ["id"] = "S-001", ["status"] = "idle", ["from"] = "I-007", ["feature"] = openSessionOn }.ToJsonString());
    }

    [Fact]
    public void Changing_a_feature_hands_the_CLI_its_new_section_and_drops_the_cached_product()
    {
        OnBoard();
        _products.Read("I-007");
        string? file = null;
        Factory.Run(Arg.Is<string[]>(a => a[0] == "edit-feature")).Returns(c =>
        {
            file = File.ReadAllText(c.Arg<string[]>()[5]);
            return CallResult.Done("");
        });

        var r = Sut.EditFeature("I-007", """{"feature":"Wave flag","heading":"Wave twice","text":"Both hands."}""");

        Assert.Equal("""{"ok":true,"message":"feature saved"}""", r.Body);
        _products.Read("I-007");
        Assert.Equal("### Wave twice\nBoth hands.\n", file);
        Factory.Received(2).Run("product", "I-007");
        Factory.DidNotReceive().Run("idea-done", "I-007");
    }

    [Fact]
    public void Deleting_the_last_feature_to_start_finishes_the_epic()
    {
        OnBoard();
        Factory.Run("edit-feature", "I-007", "-Feature", "Wave flag", "-Delete").Returns(CallResult.Done(""));
        Factory.Run("product", "I-007").Returns(CallResult.Done("""{"features":[{"k":1,"heading":"Bye flag","text":"x","idea":"I-008"}],"next":null,"home":null}"""));
        Factory.Run("idea-done", "I-007").Returns(CallResult.Done(""));

        var r = Sut.EditFeature("I-007", """{"feature":"Wave flag","delete":true}""");

        Assert.Equal("""{"ok":true,"message":"feature deleted"}""", r.Body);
        Factory.Received(1).Run("idea-done", "I-007");
    }

    [Fact]
    public void A_feature_in_session_is_not_changed()
    {
        OnBoard("wave flag");

        var r = Sut.EditFeature("I-007", """{"feature":"Wave flag","delete":true}""");

        Assert.Equal("""{"ok":false,"message":"S-001 is working on 'Wave flag'; change it there"}""", r.Body);
        Factory.DidNotReceive().Run("edit-feature", "I-007", "-Feature", "Wave flag", "-Delete");
    }

    [Fact]
    public void A_refused_change_says_why()
    {
        OnBoard();
        Factory.Run("edit-feature", "I-007", "-Feature", "Nod", "-Delete").Returns(CallResult.Refuse("edit-feature refused: I-007 has no feature 'Nod'"));

        Assert.Contains("I-007 has no feature", Sut.EditFeature("I-007", """{"feature":"Nod","delete":true}""").Body);
    }
}
