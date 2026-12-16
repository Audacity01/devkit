using DevKit.Core.Time;

namespace DevKit.Core.Tests.Time;

public sealed class RelativeTimeTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 14, 5, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, "1 second")]
    [InlineData(59, "59 seconds")]
    [InlineData(119.9, "119 seconds")]
    [InlineData(120, "2 minutes")]
    [InlineData(7199, "119 minutes")]
    [InlineData(7200, "2 hours")]
    [InlineData(172_799, "47 hours")]
    [InlineData(172_800, "2 days")]
    [InlineData(63_071_999, "729 days")]
    [InlineData(63_072_000, "2 years")]
    [InlineData(315_360_000, "10 years")]
    public void Formats_durations_in_whole_units(double seconds, string expected)
    {
        RelativeTime.FormatDuration(TimeSpan.FromSeconds(seconds)).ShouldBe(expected);
    }

    [Theory]
    [InlineData(0, "now")]
    [InlineData(0.999, "now")]
    [InlineData(-0.999, "now")]
    [InlineData(1, "in 1 second")]
    [InlineData(-1, "1 second ago")]
    [InlineData(-10_800, "3 hours ago")]
    [InlineData(-14_399, "3 hours ago")]
    [InlineData(172_800, "in 2 days")]
    [InlineData(259_199, "in 2 days")]
    [InlineData(-31_536_000 * 3.0, "3 years ago")]
    public void Describes_a_time_relative_to_now(double secondsFromNow, string expected)
    {
        RelativeTime.Describe(s_now.AddSeconds(secondsFromNow), s_now).ShouldBe(expected);
    }

    [Fact]
    public void Compares_instants_whatever_their_offsets()
    {
        var sameInstantInIndia = s_now.ToOffset(new TimeSpan(5, 30, 0));

        RelativeTime.Describe(sameInstantInIndia, s_now).ShouldBe("now");
        RelativeTime.Describe(sameInstantInIndia.AddHours(-3), s_now).ShouldBe("3 hours ago");
    }

    [Fact]
    public void Describes_the_ends_of_the_supported_range()
    {
        RelativeTime.Describe(DateTimeOffset.MinValue, s_now).ShouldBe("2027 years ago"); // 365-day years
        RelativeTime.Describe(DateTimeOffset.MaxValue, s_now).ShouldBe("in 7978 years");
    }
}
