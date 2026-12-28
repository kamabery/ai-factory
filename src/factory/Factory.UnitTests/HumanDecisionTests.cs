using Factory.Core;

namespace Factory.UnitTests;

/// <summary>Spec 43: a job that stops for the human says what they are deciding, between what, and which one is advised.</summary>
public class HumanDecisionTests
{
    public const string Good = "## Decision needed\nShould a guest see prices?\nAC2 says yes, AC5 says no.\n\n## Options\n- **Yes**: AC5 is dropped.\n- **No**: AC2 is dropped.\n\n## Recommendation\nNo: the brief says members only.\n";

    [Fact]
    public void The_question_is_the_first_line_and_the_text_is_the_three_sections()
    {
        var d = HumanDecision.Read("# Notes\nignored\n\n" + Good + "\n## Other\nignored", "x.md");

        Assert.Equal(("Should a guest see prices?", Good.Trim()), (d.Question, d.Text));
    }

    [Theory]
    [InlineData("## Decision needed\nShould a guest see prices?", "", "x.md has no '## Decision needed'")]
    [InlineData("Should a guest see prices?", "The prices are unclear.", "x.md's '## Decision needed' must start with one question, ending in '?'")]
    [InlineData("\n- **No**: AC2 is dropped.", "", "x.md's '## Options' needs at least two bullets")]
    [InlineData("## Recommendation\nNo: the brief says members only.", "", "x.md has no '## Recommendation'")]
    public void One_that_is_not_clear_is_refused(string cut, string with, string why)
    {
        var x = Assert.Throws<FactoryException>(() => HumanDecision.Read(Good.Replace(cut, with), "x.md"));

        Assert.Equal(2, x.ExitCode);
        Assert.StartsWith(why, x.Message);
    }

    [Fact]
    public void A_missing_file_is_refused() =>
        Assert.StartsWith("x.md has no '## Decision needed'", Assert.Throws<FactoryException>(() => HumanDecision.Read(null, "x.md")).Message);
}
