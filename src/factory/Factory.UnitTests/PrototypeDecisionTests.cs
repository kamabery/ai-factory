using Factory.Core;

namespace Factory.UnitTests;

/// <summary>The brief's and the product's <c>- Prototype:</c> line (contract, "Ideas", "A UI idea decides its prototype").</summary>
public class PrototypeDecisionTests
{
    [Theory]
    [InlineData("# Brief: x\n## Prototype\n- Prototype: yes - a new board screen\n", "yes")]
    [InlineData("# Brief: x\n## Prototype\n- Prototype: no - API only\n## Next\n", "no")]
    [InlineData("# Brief: x\n## Prototype\r\n- Prototype: Yes, three new screens\r\n", "yes")]
    [InlineData("# Brief: x\n## Prototype\n- Prototype: maybe\n", null)]
    [InlineData("# Brief: x\n- Prototype: yes - outside its section\n", null)]
    [InlineData("# Brief: x\n## Prototype\n## Other\n- Prototype: yes\n", null)]
    [InlineData("# Brief: x\n## Prototype\n- Prototype: yesterday's look\n", null)]
    [InlineData(null, null)]
    public void Reads_yes_or_no_only_from_the_prototype_section(string? markdown, string? decision) =>
        Assert.Equal(decision, PrototypeDecision.Of(markdown));

    [Fact]
    public void Names_the_document_it_refuses()
    {
        Assert.Equal("the brief needs '## Prototype' with '- Prototype: yes - <why>' or '- Prototype: no - <why>'", PrototypeDecision.Error("# Brief: x", "brief"));
        Assert.Equal("the product needs '## Prototype' with '- Prototype: yes - <why>' or '- Prototype: no - <why>'", PrototypeDecision.Error("# Product: x", "product"));
        Assert.Null(PrototypeDecision.Error("## Prototype\n- Prototype: no - nothing new", "brief"));
    }
}
