using Factory.Core;

namespace Factory.UnitTests;

public class EpicTextTests
{
    private static string Epic(int features, string title = "# Epic: Goodbye modes") =>
        title + "\nWhat the epic is for.\n\n## Features\n"
        + string.Concat(Enumerable.Range(1, features).Select(k => $"### Feature {k}\nWhat feature {k} does.\n\n"));

    [Fact]
    public void Parse_reads_the_name_and_the_features_in_order()
    {
        var e = EpicText.Parse(Epic(2));

        Assert.Equal("Goodbye modes", e.Name);
        Assert.Equal([("Feature 1", "What feature 1 does."), ("Feature 2", "What feature 2 does.")], e.Features.Select(f => (f.Heading, f.Text)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    public void Error_is_null_for_2_to_10_features(int n) => Assert.Null(EpicText.Error(Epic(n)));

    [Theory]
    [InlineData(1, "epic refused: list 2 to 10 features, each a ### heading under ## Features (it has 1)")]
    [InlineData(11, "epic refused: list 2 to 10 features, each a ### heading under ## Features (it has 11)")]
    public void Error_refuses_too_few_or_too_many_features(int n, string why) => Assert.Equal(why, EpicText.Error(Epic(n)));

    [Fact]
    public void Error_refuses_no_title() =>
        Assert.Equal("epic refused: the first line must be '# Epic: <name>'", EpicText.Error(Epic(2, "# Product: X")));

    [Fact]
    public void Error_refuses_a_duplicate_heading() =>
        Assert.Equal("epic refused: feature 'a' is listed twice", EpicText.Error("# Epic: X\n## Features\n### A\nx\n### a \ny\n"));

    [Theory]
    [InlineData("Goodbye modes", "docs/epics/goodbye-modes.md")]
    [InlineData("  Tags & Filters (v2)! ", "docs/epics/tags-filters-v2.md")]
    public void Path_is_the_name_as_a_slug_under_docs_epics(string name, string path) => Assert.Equal(path, EpicText.PathFor(name));
}
