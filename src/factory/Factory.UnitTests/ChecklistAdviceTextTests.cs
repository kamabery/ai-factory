using Factory.Core;

namespace Factory.UnitTests;

/// <summary>An evaluation's recommendations for the checklist, each with its reasons (contract, "The checklist").</summary>
public class ChecklistAdviceTextTests
{
    private static string Eval(string section) => $"Rating: good\n\n# Eval\n\n## Checklist\n{section}\n\n## Template lessons\nNone.\n";

    [Fact]
    public void Each_bullet_says_what_to_change_and_why()
    {
        var (advice, skipped) = ChecklistAdviceText.Read(Eval("""
            - add `money` (this app): A price held as a double. Why: J-071 rounded twice, and
              every reviewer missed it.
            - add `time-zone` (every app): A date moved by the reader's zone. Why: J-071, round 2.
            - reword `async`: Only a blocking wait. Why: two false alarms.
            - remove `query-cost`. Why: noise on three jobs.
            """));

        Assert.Empty(skipped);
        Assert.Equal(
        [
            new("add", "money", false, "A price held as a double.", "J-071 rounded twice, and every reviewer missed it."),
            new("add", "time-zone", true, "A date moved by the reader's zone.", "J-071, round 2."),
            new("reword", "async", false, "Only a blocking wait.", "two false alarms."),
            new("remove", "query-cost", false, null, "noise on three jobs."),
        ], advice);
    }

    [Theory]
    [InlineData("- add `money` (this app): A price held as a double.", "no reason")]
    [InlineData("- add `money` (this app): A price held as a double. Why:", "no reason")]
    [InlineData("- add `money`: A price. Why: x", "not a checklist change")]
    [InlineData("- drop `money`. Why: x", "not a checklist change")]
    public void A_bullet_with_no_reason_or_no_sense_is_left_out_and_said_so(string bullet, string why)
    {
        var (advice, skipped) = ChecklistAdviceText.Read(Eval(bullet + "\n- remove `async`. Why: noise."));

        Assert.Equal("async", Assert.Single(advice).Name);
        Assert.Contains(why, Assert.Single(skipped));
    }

    [Theory]
    [InlineData("None.")]
    [InlineData("- None.")]
    [InlineData("")]
    public void Nothing_to_recommend_is_nothing(string section)
    {
        var (advice, skipped) = ChecklistAdviceText.Read(Eval(section));

        Assert.Empty(advice);
        Assert.Empty(skipped);
    }

    [Fact]
    public void An_evaluation_with_no_such_section_recommends_nothing() => Assert.Empty(ChecklistAdviceText.Read("Rating: good\n").Advice);
}
