using System.Text.Json.Nodes;
using Factory.Core;

namespace Factory.UnitTests;

/// <summary>Spec 30: which approved prototype a spec set must build to (contract, "Ideas", "The - Design: line").</summary>
public class DesignRuleTests
{
    private static JsonObject Board(string ideas, string jobs = "[]") => JsonNode.Parse($$"""{"jobs":{{jobs}},"ideas":{{ideas}}}""")!.AsObject();

    private static string? Spec(string job) => job == "J-007" ? "# Spec: x\n## Design\n- Design: prototype I-001\n" : "# Spec: y\n";

    [Theory]
    // The idea's own approved prototype.
    [InlineData("""[{"id":"I-002","prototype":"approved"}]""", "[]", "I-002")]
    [InlineData("""[{"id":"I-002"}]""", "[]", null)]
    // A feature of a list epic whose prototype is approved, until a feature of it merges a spec built to it.
    [InlineData("""[{"id":"I-001","kind":"repo","prototype":"approved"},{"id":"I-002","from":"I-001"}]""", "[]", "I-001")]
    [InlineData("""[{"id":"I-001","kind":"repo","prototype":"approved"},{"id":"I-003","from":"I-001","jobs":["J-007"]},{"id":"I-002","from":"I-001"}]""",
        """[{"id":"J-007","stage":"done"}]""", null)]
    [InlineData("""[{"id":"I-001","kind":"repo","prototype":"approved"},{"id":"I-003","from":"I-001","jobs":["J-007"]},{"id":"I-002","from":"I-001"}]""",
        """[{"id":"J-007","stage":"ready"}]""", "I-001")]
    [InlineData("""[{"id":"I-001","kind":"repo","prototype":"approved"},{"id":"I-003","from":"I-001","jobs":["J-008"]},{"id":"I-002","from":"I-001"}]""",
        """[{"id":"J-008","stage":"done"}]""", "I-001")]
    [InlineData("""[{"id":"I-001","kind":"repo"},{"id":"I-002","from":"I-001"}]""", "[]", null)]
    public void The_prototype_a_spec_set_must_cite(string ideas, string jobs, string? cited)
    {
        Assert.Equal(cited, DesignRule.Required(Board(ideas, jobs), "I-002", Spec));
    }

    [Fact]
    public void An_idea_not_on_the_board_needs_none()
    {
        Assert.Null(DesignRule.Required(Board("[]"), "I-002", Spec));
    }
}
