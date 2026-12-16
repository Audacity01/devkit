using System.Diagnostics.CodeAnalysis;

namespace DevKit.Core.Time;

/// <summary>A time zone and the ID to show for it.</summary>
/// <param name="Id">
/// The ID the zone was asked for by, in its usual spelling (<c>Asia/Kolkata</c> for <c>asia/kolkata</c>), or the
/// zone's own ID.
/// </param>
/// <param name="Zone">The zone's rules.</param>
public sealed record NamedTimeZone(string Id, TimeZoneInfo Zone)
{
    /// <summary>Gets <paramref name="zone"/> under its own ID, as for the local time zone.</summary>
    public static NamedTimeZone Of(TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return new NamedTimeZone(zone.Id, zone);
    }
}

/// <summary>
/// Finds time zones by IANA ID, such as <c>Asia/Kolkata</c>, or Windows ID, such as <c>India Standard Time</c>, on
/// any operating system.
/// </summary>
/// <remarks>
/// The operating system's own zones come first: IANA IDs on Linux and macOS (from the tz database in
/// <c>/usr/share/zoneinfo</c>), Windows IDs on Windows (from the registry), and <c>UTC</c> everywhere. Without ICU,
/// .NET cannot translate between the two kinds of ID, so the other kind is translated with CLDR's table (see
/// <see cref="WindowsTimeZones"/>): an IANA ID on Windows becomes the Windows zone that CLDR maps it to, and a Windows
/// ID on Linux or macOS becomes CLDR's default IANA zone for it. Windows keeps less history than the tz database, so
/// the offset of a past time can differ between Windows and Linux or macOS (India in the 1940s, for example).
/// </remarks>
public static class TimeZoneLookup
{
    /// <summary>Finds the time zone with the IANA or Windows ID <paramref name="id"/>, ignoring case and surrounding whitespace.</summary>
    /// <returns><see langword="true"/> if the zone was found; <see langword="false"/> if this system does not know it.</returns>
    public static bool TryFind(string id, [NotNullWhen(true)] out NamedTimeZone? zone) => TryFind(id, FindSystemZone, out zone);

    /// <summary>As <see cref="TryFind(string, out NamedTimeZone?)"/>, with the operating system's lookup replaced (for tests).</summary>
    internal static bool TryFind(string id, Func<string, TimeZoneInfo?> findSystemZone, [NotNullWhen(true)] out NamedTimeZone? zone)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(findSystemZone);

        zone = null;
        var trimmed = id.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        var isIana = WindowsTimeZones.TryGetByIanaId(trimmed, out var ianaSpelling, out var ianaEntry);
        var isWindows = WindowsTimeZones.TryGetByWindowsId(trimmed, out var windowsEntry);
        var shownId = isIana ? ianaSpelling! : isWindows ? windowsEntry!.WindowsId : null;

        // The tz database's file names are case-sensitive on Linux, so a known IANA ID is asked for as CLDR spells it.
        if (findSystemZone(isIana ? ianaSpelling! : trimmed) is { } system)
        {
            zone = new NamedTimeZone(shownId ?? system.Id, system);
            return true;
        }

        // An IANA ID on Windows: the Windows zone that CLDR maps it to.
        if (isIana && findSystemZone(ianaEntry!.WindowsId) is { } windowsZone)
        {
            zone = new NamedTimeZone(shownId!, windowsZone);
            return true;
        }

        // A Windows ID on Linux or macOS, or a former name of an IANA zone that this tz database no longer has
        // (such as Asia/Calcutta): CLDR's default IANA zone, under its current name or, failing that, a former one.
        var entry = isWindows ? windowsEntry
            : isIana && ianaEntry!.DefaultIanaIds.Contains(ianaSpelling!, StringComparer.Ordinal) ? ianaEntry
            : null;
        foreach (var candidate in entry?.DefaultIanaIds ?? [])
        {
            if (findSystemZone(candidate) is { } ianaZone)
            {
                zone = new NamedTimeZone(shownId!, ianaZone);
                return true;
            }
        }

        return false;
    }

    private static TimeZoneInfo? FindSystemZone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : null;
}
