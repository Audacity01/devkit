using DevKit.Core.Time;

namespace DevKit.Core.Tests.Time;

public sealed class TimeZoneLookupTests
{
    private static readonly DateTimeOffset s_winter = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_summer = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Common zones by IANA ID and by the Windows ID that CLDR maps it to.</summary>
    public static TheoryData<string, string> CommonZones() => new()
    {
        { "UTC", "UTC" },
        { "Asia/Kolkata", "India Standard Time" },
        { "America/New_York", "Eastern Standard Time" },
        { "America/Chicago", "Central Standard Time" },
        { "America/Los_Angeles", "Pacific Standard Time" },
        { "America/Sao_Paulo", "E. South America Standard Time" },
        { "Europe/London", "GMT Standard Time" },
        { "Europe/Berlin", "W. Europe Standard Time" },
        { "Europe/Kyiv", "FLE Standard Time" },
        { "Africa/Johannesburg", "South Africa Standard Time" },
        { "Asia/Kathmandu", "Nepal Standard Time" },
        { "Asia/Shanghai", "China Standard Time" },
        { "Asia/Tokyo", "Tokyo Standard Time" },
        { "Australia/Sydney", "AUS Eastern Standard Time" },
        { "Pacific/Auckland", "New Zealand Standard Time" },
        { "Etc/GMT+12", "Dateline Standard Time" },
    };

    [Theory]
    [MemberData(nameof(CommonZones))]
    public void Finds_common_zones_by_iana_and_windows_id_on_every_system(string ianaId, string windowsId)
    {
        TimeZoneLookup.TryFind(ianaId, out var byIana).ShouldBeTrue(ianaId);
        TimeZoneLookup.TryFind(windowsId, out var byWindows).ShouldBeTrue(windowsId);

        byIana.Id.ShouldBe(ianaId);
        byWindows.Id.ShouldBe(windowsId);
        foreach (var instant in new[] { s_winter, s_summer })
        {
            byIana.Zone.GetUtcOffset(instant).ShouldBe(byWindows.Zone.GetUtcOffset(instant), $"{ianaId} at {instant:O}");
        }
    }

    [Theory]
    [InlineData("asia/kolkata", "Asia/Kolkata")]
    [InlineData("  Asia/Kolkata\t", "Asia/Kolkata")]
    [InlineData("INDIA STANDARD TIME", "India Standard Time")]
    [InlineData("Asia/Calcutta", "Asia/Calcutta")]
    [InlineData("utc", "UTC")]
    [InlineData("Etc/UTC", "Etc/UTC")]
    public void Ignores_case_and_whitespace_and_shows_the_usual_spelling(string id, string shown)
    {
        TimeZoneLookup.TryFind(id, out var zone).ShouldBeTrue();

        zone.Id.ShouldBe(shown);
    }

    [Fact]
    public void Finds_zones_with_daylight_saving_time()
    {
        TimeZoneLookup.TryFind("America/New_York", out var zone).ShouldBeTrue();

        zone.Zone.IsDaylightSavingTime(s_summer).ShouldBeTrue();
        zone.Zone.IsDaylightSavingTime(s_winter).ShouldBeFalse();
        zone.Zone.GetUtcOffset(s_summer).ShouldBe(TimeSpan.FromHours(-4));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("Not A Zone")]
    [InlineData("Asia")]
    [InlineData("../etc/passwd")]
    [InlineData("/etc/localtime")]
    [InlineData("India Standard Time|Asia/Kolkata")]
    [InlineData("+05:30")]
    public void Does_not_find_unknown_zones(string id)
    {
        TimeZoneLookup.TryFind(id, out var zone).ShouldBeFalse();

        zone.ShouldBeNull();
    }

    [Fact]
    public void Translates_iana_ids_on_a_system_that_knows_only_windows_ids()
    {
        var windows = FakeSystem("India Standard Time", "Eastern Standard Time", "UTC");

        Find("Asia/Kolkata", windows).ShouldBe(("Asia/Kolkata", "India Standard Time"));
        Find("asia/calcutta", windows).ShouldBe(("Asia/Calcutta", "India Standard Time"));
        Find("US/Eastern", windows).ShouldBe(("US/Eastern", "Eastern Standard Time"));
        Find("America/Detroit", windows).ShouldBe(("America/Detroit", "Eastern Standard Time"));
        Find("Etc/GMT", windows).ShouldBe(("Etc/GMT", "UTC"));
        Find("India Standard Time", windows).ShouldBe(("India Standard Time", "India Standard Time"));
        Find("Europe/London", windows).ShouldBeNull();
    }

    [Fact]
    public void Translates_windows_ids_on_a_system_that_knows_only_iana_ids()
    {
        var unix = FakeSystem("Asia/Kolkata", "America/New_York", "Europe/Kyiv");

        Find("India Standard Time", unix).ShouldBe(("India Standard Time", "Asia/Kolkata"));
        Find("eastern standard time", unix).ShouldBe(("Eastern Standard Time", "America/New_York"));
        Find("FLE Standard Time", unix).ShouldBe(("FLE Standard Time", "Europe/Kyiv"));
        Find("GMT Standard Time", unix).ShouldBeNull();
    }

    [Fact]
    public void Falls_back_to_another_name_of_the_same_zone_when_the_tz_database_lacks_one()
    {
        var older = FakeSystem("Asia/Calcutta", "Europe/Kiev");

        Find("India Standard Time", older).ShouldBe(("India Standard Time", "Asia/Calcutta"));
        Find("Asia/Kolkata", older).ShouldBe(("Asia/Kolkata", "Asia/Calcutta"));
        Find("Europe/Kyiv", older).ShouldBe(("Europe/Kyiv", "Europe/Kiev"));

        var newer = FakeSystem("Asia/Kolkata", "America/New_York");

        Find("Asia/Calcutta", newer).ShouldBe(("Asia/Calcutta", "Asia/Kolkata"));
        Find("US/Eastern", newer).ShouldBe(("US/Eastern", "America/New_York"));
    }

    [Fact]
    public void Does_not_swap_in_a_different_iana_zone_that_only_shares_the_windows_zone()
    {
        // America/Detroit follows New York's rules today, but has its own history; it is not a name for New York.
        Find("America/Detroit", FakeSystem("America/New_York")).ShouldBeNull();
    }

    [Fact]
    public void Asks_a_case_sensitive_system_for_a_known_iana_id_as_cldr_spells_it()
    {
        // As on Linux, where the tz database is a directory of files: America/Detroit exists, america/detroit does not.
        var linux = FakeSystem(StringComparison.Ordinal, "America/Detroit", "America/New_York", "Antarctica/Troll");

        Find("america/detroit", linux).ShouldBe(("America/Detroit", "America/Detroit"));
        Find("AMERICA/NEW_YORK", linux).ShouldBe(("America/New_York", "America/New_York"));
        Find("Antarctica/Troll", linux).ShouldBe(("Antarctica/Troll", "Antarctica/Troll"));

        // The table does not list Antarctica/Troll, so only the tz database's own spelling finds it.
        Find("antarctica/troll", linux).ShouldBeNull();
    }

    [Fact]
    public void Shows_the_system_zone_id_for_zones_the_table_does_not_list()
    {
        Find("Test/Custom", FakeSystem("Test/Custom")).ShouldBe(("Test/Custom", "Test/Custom"));
    }

    [Fact]
    public void Does_not_ask_the_system_about_an_empty_id()
    {
        var asked = new List<string>();

        TimeZoneLookup.TryFind(" ", id => { asked.Add(id); return null; }, out _).ShouldBeFalse();

        asked.ShouldBeEmpty();
    }

    [Fact]
    public void Of_names_a_zone_by_its_own_id()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test/Zone", TimeSpan.FromHours(3), "Test", "Test");

        NamedTimeZone.Of(zone).ShouldBe(new NamedTimeZone("Test/Zone", zone));
        Should.Throw<ArgumentNullException>(() => NamedTimeZone.Of(null!));
    }

    [Fact]
    public void Rejects_null_arguments()
    {
        Should.Throw<ArgumentNullException>(() => TimeZoneLookup.TryFind(null!, out _));
        Should.Throw<ArgumentNullException>(() => TimeZoneLookup.TryFind("UTC", null!, out _));
    }

    /// <summary>Every Windows ID in the table, and the default IANA ID of each, resolves on this operating system.</summary>
    [Fact]
    public void Every_zone_in_the_table_resolves_on_this_system()
    {
        var missing = new List<string>();
        foreach (var entry in WindowsTimeZones.Entries)
        {
            foreach (var id in new[] { entry.WindowsId, entry.DefaultIanaIds[0] })
            {
                if (!TimeZoneLookup.TryFind(id, out _))
                {
                    missing.Add(id);
                }
            }
        }

        missing.ShouldBeEmpty();
    }

    /// <summary>A system lookup that knows only the given IDs, ignoring case as Windows and macOS do.</summary>
    private static Func<string, TimeZoneInfo?> FakeSystem(params string[] ids) => FakeSystem(StringComparison.OrdinalIgnoreCase, ids);

    /// <summary>A system lookup that knows only the given IDs, compared as <paramref name="comparison"/> says.</summary>
    private static Func<string, TimeZoneInfo?> FakeSystem(StringComparison comparison, params string[] ids) => id =>
        ids.FirstOrDefault(known => known.Equals(id, comparison)) is { } match
            ? TimeZoneInfo.CreateCustomTimeZone(match, TimeSpan.Zero, match, match)
            : null;

    /// <summary>Looks <paramref name="id"/> up; returns the shown ID and the system zone's ID, or null.</summary>
    private static (string Shown, string SystemId)? Find(string id, Func<string, TimeZoneInfo?> system) =>
        TimeZoneLookup.TryFind(id, system, out var zone) ? (zone.Id, zone.Zone.Id) : null;
}
