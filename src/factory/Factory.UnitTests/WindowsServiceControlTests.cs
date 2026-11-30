using Factory.Cli;

namespace Factory.UnitTests;

/// <summary>Spec 25: the ACE that lets the installing user start and stop the host's service without elevation.</summary>
public class WindowsServiceControlTests
{
    private const string Ace = "(A;;CCLCSWRPWPDTLOCRRC;;;S-1-5-21-1-2-3-1001)";

    [Fact]
    public void The_ace_goes_at_the_end_of_the_DACL_before_the_SACL() =>
        Assert.Equal("D:(A;;CCLCSWLOCRRC;;;IU)" + Ace + "S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)",
            WindowsServiceControl.WithStartStop("D:(A;;CCLCSWLOCRRC;;;IU)S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)", "S-1-5-21-1-2-3-1001"));

    [Fact]
    public void Without_a_SACL_it_is_appended() =>
        Assert.Equal("D:(A;;CCLCSWLOCRRC;;;IU)" + Ace, WindowsServiceControl.WithStartStop("D:(A;;CCLCSWLOCRRC;;;IU)", "S-1-5-21-1-2-3-1001"));
}
