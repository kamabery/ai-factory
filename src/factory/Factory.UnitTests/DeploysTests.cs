using Factory.Store;

namespace Factory.UnitTests;

/// <summary>FACTORY_DEPLOYS: only <c>on</c>, in any case, turns deploys on.</summary>
public class DeploysTests
{
    [Theory]
    [InlineData("on", true)]
    [InlineData(" ON ", true)]
    [InlineData("off", false)]
    [InlineData("true", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_on_is_on(string? setting, bool on) => Assert.Equal(on, Deploys.On(setting));
}
