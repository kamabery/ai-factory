using Factory.Store;

namespace Factory.UnitTests;

public class MaxJobsTests
{
    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 1)]
    [InlineData("0", 1)]
    [InlineData("-2", 1)]
    [InlineData("two", 1)]
    [InlineData("1.5", 1)]
    [InlineData("1", 1)]
    [InlineData(" 3 ", 3)]
    public void Is_one_unless_set_to_a_whole_number_above_zero(string? setting, int expected) => Assert.Equal(expected, MaxJobs.Of(setting));
}
