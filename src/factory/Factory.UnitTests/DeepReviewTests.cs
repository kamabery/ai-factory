using System.Text.Json.Nodes;
using Factory.Core;

namespace Factory.UnitTests;

/// <summary>The deep review's answer, and the rule that decides what sends a job back (contract, "The deep review").</summary>
public class DeepReviewTests
{
    private static readonly ChecklistItem[] Items = [new("lost-input", "typed input dropped"), new("async", "a blocking wait")];

    private static JsonObject Finding(string effect = "loses-data", bool diff = true, bool normal = true, string file = "src/a.ts", string item = "lost-input") => new()
    {
        ["file"] = file, ["line"] = 36, ["summary"] = "Adding clears the next title", ["scenario"] = "Type while it saves", ["fix"] = "Clear on submit",
        ["causedByDiff"] = diff, ["normalUse"] = normal, ["effect"] = effect, ["item"] = item,
    };

    private static JsonObject Answer(params JsonObject[] findings) => new()
    {
        ["findings"] = new JsonArray([.. findings]),
        ["checklist"] = new JsonObject
        {
            ["lost-input"] = new JsonObject { ["result"] = "failed", ["read"] = "quick-add.tsx" },
            ["async"] = new JsonObject { ["result"] = "not-applicable", ["read"] = "no async | code" },
        },
    };

    [Theory]
    [InlineData("loses-data", true, true, "CHANGES")]
    [InlineData("stuck", true, true, "CHANGES")]
    [InlineData("other-persons-data", true, true, "CHANGES")]
    [InlineData("spec-not-met", true, true, "CHANGES")]
    [InlineData("other", true, true, "PASS")]
    [InlineData("loses-data", false, true, "PASS")]
    [InlineData("loses-data", true, false, "PASS")]
    public void Only_what_the_diff_does_to_someone_using_the_app_normally_sends_the_job_back(string effect, bool diff, bool normal, string verdict) =>
        Assert.Equal(verdict, DeepReview.Read(Answer(Finding(effect, diff, normal)), Items).Verdict);

    [Fact]
    public void One_blocking_finding_among_notes_is_enough_and_none_at_all_passes()
    {
        Assert.Equal("CHANGES", DeepReview.Read(Answer(Finding("other"), Finding()), Items).Verdict);
        Assert.Equal("PASS", DeepReview.Read(Answer(), Items).Verdict);
    }

    [Fact]
    public void An_answer_that_leaves_out_a_checklist_item_is_refused()
    {
        var answer = Answer();
        answer["checklist"]!.AsObject().Remove("async");

        Assert.Equal("the review left out async", Assert.Throws<FactoryException>(() => DeepReview.Read(answer, Items)).Message);
    }

    [Theory]
    [InlineData("file", "")]
    [InlineData("line", 0)]
    [InlineData("effect", "awful")]
    [InlineData("normalUse", "yes")]
    public void An_answer_out_of_shape_is_refused(string key, object value)
    {
        var f = Finding();
        f[key] = value is int n ? n : (string)value;

        Assert.StartsWith("the review's answer is out of shape", Assert.Throws<FactoryException>(() => DeepReview.Read(Answer(f), Items)).Message);
    }

    [Fact]
    public void No_answer_is_refused() =>
        Assert.StartsWith("the review's answer is out of shape", Assert.Throws<FactoryException>(() => DeepReview.Read(null, Items)).Message);

    [Fact]
    public void The_schema_asks_for_every_item_by_name()
    {
        var checklist = DeepReview.Schema(Items)["properties"]!["checklist"]!;

        Assert.Equal(["lost-input", "async"], checklist["required"]!.AsArray().Select(n => (string?)n));
        // Each name once: the schema is on the command line.
        Assert.Equal(["result", "read"], checklist["additionalProperties"]!["properties"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void The_file_has_the_verdict_then_what_blocks_then_the_notes_and_every_item()
    {
        var md = DeepReview.Read(Answer(Finding(), Finding("other", file: "src/b.ts", item: "")), Items).Markdown("J-071", 2, []);

        Assert.StartsWith("Verdict: CHANGES\n\n# deep review: J-071 — round 2\n", md);
        Assert.Equal("- `src/a.ts:36` (`lost-input`, loses data): Adding clears the next title. Type while it saves. **Fix:** Clear on submit", SpecText.Section(md, "Findings")!.Trim());
        Assert.Contains("src/b.ts:36", SpecText.Section(md, "Notes"));
        Assert.DoesNotContain("src/a.ts", SpecText.Section(md, "Notes"));
        Assert.Contains("| `lost-input` | failed | quick-add.tsx |", md);
        Assert.Contains("| `async` | not applicable | no async \\| code |", md);
        Assert.Equal("None.", SpecText.Section(md, "Template gaps")!.Trim());
    }

    [Fact]
    public void A_finding_in_a_file_from_the_template_is_a_template_gap_even_as_a_note()
    {
        var md = DeepReview.Read(Answer(Finding(), Finding("other", file: "src/b.ts")), Items).Markdown("J-071", 1, ["SRC/b.ts"]);

        var gap = SpecText.Section(md, "Template gaps")!.Trim();
        Assert.StartsWith("- `src/b.ts:36`", gap);
        Assert.DoesNotContain("src/a.ts", gap);
    }

    [Theory]
    [InlineData(true, "README.md", "docs/DESIGN.md", "docs/diagram.svg")]
    [InlineData(false, "README.md", "src/a.ts")]
    [InlineData(false, "src/docs/a.ts")]
    [InlineData(false)]
    public void Only_markdown_and_the_docs_folder_are_documentation(bool only, params string[] changed) =>
        Assert.Equal(only, DeepReview.OnlyDocumentation(changed));
}
