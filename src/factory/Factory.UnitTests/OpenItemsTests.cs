using Factory.Core;

namespace Factory.UnitTests;

/// <summary>Spec 43: what the human reads when the passes run out.</summary>
public class OpenItemsTests
{
    [Fact]
    public void Lists_each_askers_findings_and_what_the_builder_tried()
    {
        var why = OpenItems.Why([("ui", "Verdict: CHANGES\n\n## Findings\n1. The toggle is below the list.\n\n## Notes\n- x"), ("sre", "Verdict: CHANGES\n## Telemetry\nno log")],
            "# Build\n## Intent\n- AC3: open, tried a memo\n\n## Evidence\nx");

        Assert.Equal("## Still open\n\n**ui**\n\n1. The toggle is below the list.\n\n**sre**\n\n## Telemetry\nno log\n\n## What the builder tried\n\n- AC3: open, tried a memo", why);
    }

    [Fact]
    public void Says_nothing_when_there_is_nothing_to_read() => Assert.Null(OpenItems.Why([("ui", null)], null));
}
