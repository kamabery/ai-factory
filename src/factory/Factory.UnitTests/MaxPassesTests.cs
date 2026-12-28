using Factory.Store;

namespace Factory.UnitTests;

public class MaxPassesTests
{
    [Theory]
    [InlineData(null, 5)]
    [InlineData("", 5)]
    [InlineData("0", 5)]
    [InlineData("-2", 5)]
    [InlineData("five", 5)]
    [InlineData("1", 1)]
    [InlineData(" 8 ", 8)]
    public void Is_five_unless_set_to_a_whole_number_above_zero(string? setting, int expected) => Assert.Equal(expected, MaxPasses.Of(setting));
}
