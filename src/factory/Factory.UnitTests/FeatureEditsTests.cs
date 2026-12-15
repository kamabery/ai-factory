using System.Text.Json.Nodes;
using Factory.Core;

namespace Factory.UnitTests;

/// <summary>Contract, "Ideas", "Changing a feature" (spec 32): a change applies where the feature is still as it was.</summary>
public class FeatureEditsTests
{
    private const string Md = "# Epic: Modes\nWhy.\n## Features\n### Bye\nSay bye.\n\n### Wave\nWave.\n## Notes\n### Wave\nWave.\n";

    private static JsonObject Edit(string heading, string was, string? to = null, string? text = null) =>
        new() { ["heading"] = heading, ["was"] = was, ["newHeading"] = to, ["text"] = text };

    [Fact]
    public void A_change_replaces_the_heading_and_text_and_nothing_else() =>
        Assert.Equal("# Epic: Modes\nWhy.\n## Features\n### Bye\nSay bye.\n\n### Wave twice\nBoth hands.\n\n## Notes\n### Wave\nWave.\n",
            FeatureEdits.Apply(Md, [Edit(" wave", "Wave.", "Wave twice", "Both hands.")]));

    [Fact]
    public void A_deletion_removes_the_feature() =>
        Assert.Equal("# Epic: Modes\nWhy.\n## Features\n### Wave\nWave.\n## Notes\n### Wave\nWave.\n",
            FeatureEdits.Apply(Md, [Edit("Bye", "Say bye.")]));

    [Fact]
    public void Changes_apply_in_order_and_once_merged_do_nothing()
    {
        JsonArray edits = [Edit("Bye", "Say bye.", "Leave", "Go."), Edit("Leave", "Go.", "Leave", "Go now."), Edit("Wave", "Wave.")];

        var merged = FeatureEdits.Apply(Md, edits);

        Assert.Equal([("Leave", "Go now.")], ProductText.Parse(merged).Features.Select(f => (f.Heading, f.Text)));
        Assert.Same(merged, FeatureEdits.Apply(merged, edits));
    }

    [Fact]
    public void A_newer_text_on_main_wins_and_no_edits_leave_the_document_alone()
    {
        Assert.Same(Md, FeatureEdits.Apply(Md, [Edit("Bye", "An older text.", "Bye", "Mine.")]));
        Assert.Same(Md, FeatureEdits.Apply(Md, null));
    }

    [Fact]
    public void Windows_line_endings_are_kept() =>
        Assert.Equal("## Features\r\n### A\r\nx\r\n", FeatureEdits.Apply("## Features\r\n### B\r\ny\r\n", [Edit("B", "y", "A", "x")]));
}
