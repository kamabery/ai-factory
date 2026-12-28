using System.Text.Json.Nodes;
using Factory.Server;
using Factory.Server.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>
/// Spec 40, U1: the conversation ends when every spec is approved or rejected. Not yet keeps it open, and until then the
/// spec can still be changed and decided from the session (contract, "Idea sessions (dashboard)", step 4).
/// </summary>
public class ServerNotYetTests : ServerTestBase
{
    private string SessionFile => Path.Combine(Home, "sessions", "S-001", "session.json");

    private JsonObject Session => JsonNode.Parse(Files.Text(SessionFile)!)!.AsObject();

    private string Decision(int i) => $"{Session["specs"]![i]!["decision"]} {Session["specs"]![i]!["job"]}".Trim();

    private void Put(string specs, string jobs)
    {
        Files.Put(SessionFile, $$"""{"id":"S-001","status":"idle","target":"me/app","idea":"I-003","specs":{{specs}}}""");
        Files.Put(Path.Combine(Home, "sessions", "S-001", "chat.json"), """{"messages":[]}""");
        PutJobs(jobs);
    }

    private void PutJobs(string jobs) =>
        Files.Put(Path.Combine(Home, "board.json"), $$"""{"jobs":{{jobs}},"ideas":[{"id":"I-003","status":"drafting"}]}""");

    private Reply Decide(string k, string decision) => Ideas.Handle("POST", "S-001", "specs", k, $$"""{"decision":"{{decision}}"}""");

    private const string One = """[{"k":1,"title":"a","decision":"backlog","job":"J-012"}]""";
    private const string Backlog = """[{"id":"J-012","stage":"backlog","idea":"I-003"}]""";

    [Fact]
    public void Not_yet_keeps_the_session_open()
    {
        Put("""[{"k":1,"title":"a"}]""", "[]");
        Factory.Run("add-spec", "I-003", Arg.Any<string>()).Returns(_ => { PutJobs(Backlog); return CallResult.Done("J-012"); });

        Assert.Equal(200, Decide("1", "backlog").Status);
        Ideas.Sweep();

        Assert.Equal(("backlog J-012", "idle"), (Decision(0), (string?)Session["status"]));
        Factory.DidNotReceive().Run("idea-done", Arg.Any<string>());
    }

    [Fact]
    public void A_spec_left_as_not_yet_is_approved_as_the_job_it_became_and_the_last_one_closes_the_session()
    {
        Put(One, Backlog);
        Factory.Run("approve", "J-012").Returns(_ => { PutJobs(Backlog.Replace("backlog", "approved")); return CallResult.Done("J-012 approved"); });

        Assert.Equal("""{"ok":true,"message":"J-012"}""", Decide("1", "approved").Body);

        Factory.DidNotReceive().Run("add-spec", Arg.Any<string>(), Arg.Any<string>());
        Factory.Received(1).Run("idea-done", "I-003");
        Assert.Equal(("approved J-012", "closed"), (Decision(0), (string?)Session["status"]));
    }

    [Fact]
    public void A_spec_left_as_not_yet_is_discarded_by_reject_and_every_one_rejected_closes_the_idea_as_failed()
    {
        Put(One, Backlog);

        Assert.Equal(200, Decide("1", "rejected").Status);

        Factory.Received(1).Run("discard", "J-012");
        Factory.Received(1).Run("idea-done", "I-003", "-Failed", "-Reason", "every spec rejected in session");
        Assert.Equal("closed", (string?)Session["status"]);
    }

    [Fact]
    public void Editing_a_spec_left_as_not_yet_edits_its_job_too_and_a_refusal_changes_nothing()
    {
        Put(One, Backlog);
        var file = Path.Combine(Home, "ideas", "I-003", "spec-1.md");
        Factory.Run("edit-spec", "J-012", "-File", Arg.Any<string>()).Returns(CallResult.Refuse("edit-spec refused"), CallResult.Done(""));

        Assert.Equal("""{"ok":false,"message":"edit-spec refused"}""", Ideas.Handle("PUT", "S-001", "specs", "1", "# Spec: New").Body);
        Assert.Equal((null, "a"), (Files.Text(file), (string?)Session["specs"]![0]!["title"]));
        Assert.Equal("""{"ok":true,"message":"spec saved"}""", Ideas.Handle("PUT", "S-001", "specs", "1", "# Spec: New").Body);
        Assert.Equal(("# Spec: New", "New"), (Files.Text(file), (string?)Session["specs"]![0]!["title"]));
    }

    /// <summary>The card's Approve and Discard move the job without the session, which follows the board.</summary>
    [Theory]
    [InlineData("""[{"id":"J-012","stage":"build","idea":"I-003"}]""", "approved J-012")]
    [InlineData("""[{"id":"J-012","stage":"discarded","idea":"I-003"}]""", "rejected J-012")]
    [InlineData("[]", "rejected J-012")]
    public void A_decision_made_on_the_card_reaches_the_session_which_then_closes(string jobs, string decision)
    {
        Put(One, jobs);

        Ideas.Sweep();

        Assert.Equal((decision, "closed"), (Decision(0), (string?)Session["status"]));
    }

    [Fact]
    public void One_spec_still_undecided_keeps_it_open()
    {
        Put("""[{"k":1,"title":"a"},{"k":2,"title":"b","decision":"rejected"}]""", "[]");
        Factory.Run("add-spec", "I-003", Arg.Any<string>()).Returns(CallResult.Done("J-012"));
        Ideas.Sweep();
        Assert.Equal("idle", (string?)Session["status"]);

        Decide("1", "approved");

        Assert.Equal("closed", (string?)Session["status"]);
        Factory.Received(1).Run("idea-done", "I-003");
    }
}
