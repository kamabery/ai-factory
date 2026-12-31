using Factory.Core;

namespace Factory.UnitTests;

/// <summary>What the evaluator and the issue-fixer write (contract, "Issues").</summary>
public class IssueTextTests
{
    [Fact]
    public void An_evaluation_names_the_issues_it_met_and_the_new_ones()
    {
        var (advice, skipped) = IssueAdviceText.Read("""
            Rating: good

            ## Issues
            - ISS-4: The first deploy
              failed the same way.
            - new template: A read hangs
              - What: The page waits
                95 seconds.
              - Cause: Six retries
              - Belongs: `PersistenceConfigurator.cs`
              - Here: Measured by the SRE stage

            ## Checklist
            None.
            """);

        Assert.Empty(skipped);
        Assert.Equal([new("The first deploy failed the same way.", "ISS-4"),
            new("Measured by the SRE stage", null, "template", "A read hangs", "The page waits 95 seconds.", "Six retries", "`PersistenceConfigurator.cs`")], advice);
    }

    [Fact]
    public void A_new_or_a_known_issue_may_say_why_it_is_serious()
    {
        const string rest = "\n  - What: b\n  - Cause: c\n  - Belongs: d\n  - Here: e";
        var (advice, skipped) = IssueAdviceText.Read($"## Issues\n- ISS-4: again\n  - Serious: security, a code\n    leaks\n- new template: A{rest}\n  - Serious: data is lost\n- new template: B{rest}\n  - Serious: No.\n- ISS-5: again\n");

        Assert.Empty(skipped);
        Assert.Equal(["security, a code leaks", "data is lost", null, null], advice.Select(a => a.Serious));
    }

    [Theory]
    [InlineData("No, only a nuisance.", false)]
    [InlineData("none", false)]
    [InlineData("N/A", false)]
    [InlineData("Not serious", false)]
    [InlineData("no - it is a cost", false)]
    [InlineData("No new app can deploy", true)]
    [InlineData("Nothing checks the merge", true)]
    public void A_serious_line_that_says_no_is_none(string text, bool serious) =>
        Assert.Equal(serious ? text : null, Assert.Single(IssueAdviceText.Read($"## Issues\n- ISS-4: again\n  - Serious: {text}\n").Advice).Serious);

    [Fact]
    public void A_bullet_that_says_too_little_is_left_out_with_why()
    {
        var (advice, skipped) = IssueAdviceText.Read("## Issues\n- new template: A\n  - What: b\n  - Cause: c\n- new app: B\n- Something else\n");

        Assert.Empty(advice);
        Assert.Equal(["no Belongs, Here: new template: A", "neither an issue nor a new one: new app: B", "neither an issue nor a new one: Something else"], skipped);
    }

    [Theory]
    [InlineData("## Issues\nNone.\n")]
    [InlineData("## Issues\n- None.\n")]
    [InlineData("Rating: good")]
    [InlineData(null)]
    public void None_is_none(string? md) => Assert.Equal((0, 0), (IssueAdviceText.Read(md).Advice.Count, IssueAdviceText.Read(md).Skipped.Count));

    [Fact]
    public void A_proposal_says_the_cause_the_fix_and_what_changes()
    {
        var p = IssueProposalText.Read("""

            # Fix: Keep the filter in the address
            - Cause: It is kept in the page
            - Belongs: `list.tsx`
            - From: J-061, the scaffold
            - Templates: The list loses its filter
            - Size: Small
            - Cost: Nothing a month

            ## Changes
            - Read it from the address
            - A browser test
            """);

        Assert.Equal(("Keep the filter in the address", "It is kept in the page", "`list.tsx`", "J-061", "The list loses its filter", "Small", null, null, null),
            (p.Fix, p.Cause, p.Belongs, p.From, p.Templates, p.Size, p.Kind, p.Person, p.Ask));
        Assert.Equal(["Read it from the address", "A browser test"], p.Changes);
        Assert.Equal("Nothing a month", p.Cost);
    }

    [Fact]
    public void A_proposals_lines_may_wrap()
    {
        var p = IssueProposalText.Read("# Fix: x\n- Cause: It is kept in the page, so\n  going back loses it.\n- Belongs: b\n- Size: Small\n- Cost: Nothing\n\n## Changes\n- Drop the index\n  and rebuild it\n- A test\n");

        Assert.Equal("It is kept in the page, so going back loses it.", p.Cause);
        Assert.Equal(["Drop the index and rebuild it", "A test"], p.Changes);
    }

    [Fact]
    public void What_it_could_not_check_is_read_apart_from_the_changes()
    {
        const string fix = "# Fix: x\n- Cause: c\n- Belongs: b\n- Size: s\n- Cost: n\n\n## Changes\n- y\n";
        var p = IssueProposalText.Read(fix + "\n## Not checked\n- That it compiles, as I\n  cannot build\n- The version\n");

        Assert.Equal(["y"], p.Changes);
        Assert.Equal(["That it compiles, as I cannot build", "The version"], p.Unchecked);
        Assert.Empty(IssueProposalText.Read(fix).Unchecked!);
    }

    [Fact]
    public void A_question_is_kept_whole() =>
        Assert.Equal("Which page were you on?\nI read the list and the chart.", IssueProposalText.Read("# Ask: Which page were you on?\n\nI read the list and the chart.\n").Ask);

    [Theory]
    [InlineData("Fixed", "fixed")]
    [InlineData("Dismiss", "dismissed")]
    public void One_that_finds_nothing_to_change_says_why_and_what_shows_it(string head, string close)
    {
        var p = IssueProposalText.Read($"# {head}: PR #35 orders it\n\n`IaC/app.tf` line 40 has\nthe `depends_on`.\n");

        Assert.Equal((close, "PR #35 orders it", "`IaC/app.tf` line 40 has\nthe `depends_on`."), (p.Close, p.Fix, p.Shows));
        Assert.Contains("does not say what shows it", Assert.Throws<FactoryException>(() => IssueProposalText.Read($"# {head}: x\n")).Message);
    }

    [Theory]
    [InlineData(null, "does not start with")]
    [InlineData("Fix it", "does not start with")]
    [InlineData("# Fix: x\n- Cause: c\n- Belongs: b\n- Size: s\n- Cost: n\n", "nothing under '## Changes'")]
    [InlineData("# Fix: x\n- Belongs: b\n- Size: s\n- Cost: n\n\n## Changes\n- y\n", "no '- Cause: ' line")]
    [InlineData("# Fix: x\n- Cause: c\n- Belongs: b\n- Size: s\n\n## Changes\n- y\n", "no '- Cost: ' line")]
    public void One_that_leaves_something_out_is_refused(string? md, string why) =>
        Assert.Contains(why, Assert.Throws<FactoryException>(() => IssueProposalText.Read(md)).Message);
}
