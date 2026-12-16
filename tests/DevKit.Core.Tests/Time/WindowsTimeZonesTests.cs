using DevKit.Core.Time;

namespace DevKit.Core.Tests.Time;

public sealed class WindowsTimeZonesTests
{
    [Fact]
    public void Lists_every_windows_zone_that_cldr_maps()
    {
        WindowsTimeZones.Entries.Count.ShouldBe(142);
        WindowsTimeZones.Entries[0].WindowsId.ShouldBe("Dateline Standard Time");
        WindowsTimeZones.Entries.Select(entry => entry.WindowsId).ShouldBeUnique();
        WindowsTimeZones.Entries.ShouldAllBe(entry => entry.DefaultIanaIds.Count > 0);
    }

    [Fact]
    public void Lists_each_iana_id_once()
    {
        var ianaIds = WindowsTimeZones.Entries.SelectMany(entry => entry.DefaultIanaIds.Concat(entry.OtherIanaIds)).ToList();

        ianaIds.Select(id => id.ToUpperInvariant()).ShouldBeUnique();
        ianaIds.ShouldAllBe(id => id.Length > 0 && !id.Contains(' ') && !id.Contains('|'));
        ianaIds.Count.ShouldBe(594);
    }

    [Fact]
    public void Only_utc_is_both_a_windows_id_and_an_iana_id()
    {
        var ianaIds = WindowsTimeZones.Entries.SelectMany(entry => entry.DefaultIanaIds.Concat(entry.OtherIanaIds));

        WindowsTimeZones.Entries.Select(entry => entry.WindowsId)
            .Intersect(ianaIds, StringComparer.OrdinalIgnoreCase)
            .ShouldBe(["UTC"]);
    }

    [Theory]
    [InlineData("India Standard Time", "Asia/Kolkata", "Asia/Calcutta")]
    [InlineData("FLE Standard Time", "Europe/Kyiv", "Europe/Kiev")]
    [InlineData("Greenland Standard Time", "America/Nuuk", "America/Godthab")]
    [InlineData("Nepal Standard Time", "Asia/Kathmandu", "Asia/Katmandu")]
    [InlineData("Myanmar Standard Time", "Asia/Yangon", "Asia/Rangoon")]
    [InlineData("Argentina Standard Time", "America/Argentina/Buenos_Aires", "America/Buenos_Aires")]
    [InlineData("US Eastern Standard Time", "America/Indiana/Indianapolis", "America/Indianapolis")]
    [InlineData("Eastern Standard Time", "America/New_York", "US/Eastern")]
    public void Puts_the_current_iana_name_first_and_keeps_former_names(string windowsId, string current, string former)
    {
        WindowsTimeZones.TryGetByWindowsId(windowsId, out var entry).ShouldBeTrue();

        entry.DefaultIanaIds[0].ShouldBe(current);
        entry.DefaultIanaIds.ShouldContain(former);
    }

    [Fact]
    public void Finds_entries_by_either_kind_of_id_ignoring_case()
    {
        WindowsTimeZones.TryGetByWindowsId("india standard time", out var india).ShouldBeTrue();
        india.WindowsId.ShouldBe("India Standard Time");

        WindowsTimeZones.TryGetByIanaId("ASIA/CALCUTTA", out var spelling, out var entry).ShouldBeTrue();
        spelling.ShouldBe("Asia/Calcutta");
        entry.ShouldBeSameAs(india);

        WindowsTimeZones.TryGetByIanaId("America/Toronto", out spelling, out entry).ShouldBeTrue();
        spelling.ShouldBe("America/Toronto");
        entry.WindowsId.ShouldBe("Eastern Standard Time");
        entry.OtherIanaIds.ShouldContain("America/Toronto");
        entry.DefaultIanaIds.ShouldNotContain("America/Toronto");

        WindowsTimeZones.TryGetByWindowsId("Asia/Kolkata", out _).ShouldBeFalse();
        WindowsTimeZones.TryGetByIanaId("India Standard Time", out spelling, out entry).ShouldBeFalse();
        spelling.ShouldBeNull();
        entry.ShouldBeNull();
    }
}
