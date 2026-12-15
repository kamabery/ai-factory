using System.Text.Json.Nodes;
using Factory.Cli;
using Factory.Core;
using Factory.Store.Abstractions;
using NSubstitute;

namespace Factory.UnitTests;

/// <summary>Contract, "Ideas", "Changing a feature" (spec 32).</summary>
public class EditFeatureCommandTests : CommandTestBase
{
    private const string EpicMd = "# Epic: Modes\n## Features\n### Bye\nSay bye.\n### Wave\nWave.\n";
    private readonly IGitHub _gh = Substitute.For<IGitHub>();
    private readonly string _file;

    public EditFeatureCommandTests()
    {
        _file = Path.Combine(Home, "feature.md");
        Files.Put(Path.Combine(Home, "ideas", "I-001", "epic.md"), EpicMd);
        _gh.Send(HttpMethod.Get, "/repos/o/r/contents/docs/epics/modes.md?ref=main")
            .Returns(new GitHubResponse(404, new JsonObject { ["message"] = "Not Found" }, null));
    }

    private static FakeSession Epic(string status = "drafting", string kind = "epic")
    {
        var s = FakeSession.With();
        s.Board["ideas"]!.AsArray().Add(new JsonObject
        {
            ["id"] = "I-001", ["text"] = "Modes", ["target"] = "o/r", ["status"] = status, ["kind"] = kind, ["epic"] = "docs/epics/modes.md",
            ["features"] = new JsonArray(new JsonObject { ["heading"] = "Bye", ["idea"] = "I-002" }),
        });
        return s;
    }

    private string Edit(FakeSession s, string heading, string? file)
    {
        if (file is not null) Files.Put(_file, file);
        return string.Join("\n", new EditFeatureCommand(_gh, Paths, Files, Clock)
            .Run(file is null ? Args("edit-feature", "I-001", "-Feature", heading, "-Delete") : Args("edit-feature", "I-001", "-Feature", heading, "-File", _file), s).Out);
    }

    private JsonArray Features(FakeSession s) =>
        JsonNode.Parse(new ProductCommand(_gh, Paths, Files).Run(Args("product", "I-001"), s).Out.Single())!["features"]!.AsArray();

    [Fact]
    public void A_change_is_recorded_on_the_epic_and_product_shows_it()
    {
        var s = Epic();

        Edit(s, "wave", "### Wave twice\nBoth hands.\n");

        Assert.Equal("""[{"heading":"Wave","was":"Wave.","newHeading":"Wave twice","text":"Both hands."}]""", s.Board.Idea("I-001").Node["edits"]!.ToJsonString());
        Assert.Equal(["Bye", "Wave twice"], Features(s).Select(f => (string?)f!["heading"]));
        Assert.Equal(1, s.Saves);
        Assert.Equal("feature 'Wave' changed", (string?)s.Events.Single()["detail"]);
        Assert.Equal(EpicMd, Files.Text(Path.Combine(Home, "ideas", "I-001", "epic.md")));
    }

    [Fact]
    public void A_deleted_feature_is_gone_from_product()
    {
        var s = Epic();

        Edit(s, "Wave", null);

        Assert.Equal(["Bye"], Features(s).Select(f => (string?)f!["heading"]));
        Assert.Equal("feature 'Wave' deleted", (string?)s.Events.Single()["detail"]);
    }

    [Theory]
    [InlineData("Bye", "### Bye\nx\n", "'Bye' of I-001 already has I-002; change its session or specs instead")]
    [InlineData("Nod", "### Nod\nx\n", "I-001 has no feature 'Nod'")]
    [InlineData("Wave", "### bye\nx\n", "I-001 already has a feature 'bye'")]
    [InlineData("Wave", "Just text\n", "a feature is one ### heading and its text, with no other ## or ### heading")]
    [InlineData("Wave", "### A\nx\n### B\ny\n", "a feature is one ### heading and its text, with no other ## or ### heading")]
    [InlineData("Wave", "### A\nx\n## Notes\ny\n", "a feature is one ### heading and its text, with no other ## or ### heading")]
    [InlineData("Wave", "### A\n", "a feature is one ### heading and its text, with no other ## or ### heading")]
    public void A_change_that_breaks_the_list_is_refused(string heading, string file, string why)
    {
        var s = Epic();

        Assert.Equal($"edit-feature refused: {why}", Assert.Throws<FactoryException>(() => Edit(s, heading, file)).Message);
        Assert.Equal(0, s.Saves);
    }

    [Fact]
    public void The_only_feature_left_is_not_deleted()
    {
        Files.Put(Path.Combine(Home, "ideas", "I-001", "epic.md"), "# Epic: Modes\n## Features\n### Wave\nWave.\n");

        Assert.Equal("edit-feature refused: 'Wave' is the only feature of I-001; dismiss the epic instead",
            Assert.Throws<FactoryException>(() => Edit(Epic(), "Wave", null)).Message);
    }

    [Theory]
    [InlineData("done", "epic", "I-001 is done, not drafting")]
    [InlineData("drafting", "", "I-001 is not a repo or epic idea")]
    public void Only_a_drafting_list_epic_has_features_to_change(string status, string kind, string why) =>
        Assert.Equal($"edit-feature refused: {why}", Assert.Throws<FactoryException>(() => Edit(Epic(status, kind), "Wave", null)).Message);

    [Fact]
    public void It_needs_a_feature_and_a_file_or_Delete() =>
        Assert.StartsWith("usage: edit-feature", Assert.Throws<FactoryException>(
            () => new EditFeatureCommand(_gh, Paths, Files, Clock).Run(Args("edit-feature", "I-001", "-Feature", "Wave"), Epic())).Message);
}
