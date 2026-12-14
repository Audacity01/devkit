using System.Buffers.Binary;
using System.Text.RegularExpressions;
using DevKit.Core.Uuids;

namespace DevKit.Core.Tests.Uuids;

public sealed class UuidGeneratorTests
{
    private static readonly DateTimeOffset s_instant = DateTimeOffset.FromUnixTimeMilliseconds(1_734_000_000_123);

    [Theory]
    [InlineData(UuidVersion.Random, 4)]
    [InlineData(UuidVersion.TimeOrdered, 7)]
    public void Create_sets_the_version_nibble_and_the_RFC_9562_variant_bits(UuidVersion version, int expectedVersion)
    {
        for (var i = 0; i < 1000; i++)
        {
            var uuid = UuidGenerator.Create(version);
            var bytes = uuid.ToByteArray(bigEndian: true);

            (bytes[6] >> 4).ShouldBe(expectedVersion);
            (bytes[8] & 0b1100_0000).ShouldBe(0b1000_0000);
            uuid.Version.ShouldBe(expectedVersion);
            uuid.Variant.ShouldBeInRange(8, 11);
        }
    }

    [Fact]
    public void Version_7_starts_with_the_clock_time_in_milliseconds()
    {
        var uuid = UuidGenerator.Create(UuidVersion.TimeOrdered, new FixedClock(s_instant));

        TimestampOf(uuid).ShouldBe(s_instant.ToUnixTimeMilliseconds());
        var text = UuidGenerator.Format(uuid);
        (text[..8] + text[9..13]).ShouldBe("0193ba743c7b");
    }

    [Fact]
    public void Version_7_uses_the_system_clock_by_default()
    {
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var uuid = UuidGenerator.Create(UuidVersion.TimeOrdered);
        var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        TimestampOf(uuid).ShouldBeInRange(before, after);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(8)]
    public void Create_rejects_versions_other_than_4_and_7(int version)
    {
        var ex = Should.Throw<ArgumentOutOfRangeException>(() => UuidGenerator.Create((UuidVersion)version));

        ex.ParamName.ShouldBe("version");
    }

    [Theory]
    [InlineData(UuidVersion.Random)]
    [InlineData(UuidVersion.TimeOrdered)]
    public void A_full_batch_has_10000_distinct_values(UuidVersion version)
    {
        var batch = UuidGenerator.CreateBatch(version, UuidGenerator.MaxCount);

        batch.Length.ShouldBe(10_000);
        batch.Distinct().Count().ShouldBe(10_000);
        batch.ShouldAllBe(uuid => uuid.Version == (int)version);
    }

    [Fact]
    public void Version_7_timestamps_never_decrease_across_a_batch()
    {
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var batch = UuidGenerator.CreateBatch(UuidVersion.TimeOrdered, UuidGenerator.MaxCount);
        var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        var timestamps = batch.Select(TimestampOf).ToList();
        timestamps.ShouldBe(timestamps.Order());
        timestamps[0].ShouldBeGreaterThanOrEqualTo(before);
        timestamps[^1].ShouldBeLessThanOrEqualTo(after);
    }

    [Fact]
    public void A_version_7_batch_is_in_ascending_order_even_within_one_millisecond()
    {
        var batch = UuidGenerator.CreateBatch(UuidVersion.TimeOrdered, 1000, new FixedClock(s_instant));

        batch.ShouldAllBe(uuid => TimestampOf(uuid) == s_instant.ToUnixTimeMilliseconds());
        var lines = batch.Select(uuid => UuidGenerator.Format(uuid)).ToList();
        for (var i = 1; i < lines.Count; i++)
        {
            string.CompareOrdinal(lines[i - 1], lines[i]).ShouldBeLessThan(0, $"line {i} does not sort after line {i - 1}");
        }
    }

    [Fact]
    public void A_version_7_batch_stays_in_order_when_the_clock_steps_back()
    {
        long[] clockReadings = [1_000, 1_003, 999, 1_003, 1_001];
        var clock = new SequenceClock([.. clockReadings.Select(DateTimeOffset.FromUnixTimeMilliseconds)]);

        var batch = UuidGenerator.CreateBatch(UuidVersion.TimeOrdered, clockReadings.Length, clock);

        batch.Select(TimestampOf).ShouldBe([999, 1_000, 1_001, 1_003, 1_003]);
    }

    [Fact]
    public void A_version_7_batch_sorts_timestamps_as_unsigned_numbers()
    {
        // Guid keeps the first 32 bits of the timestamp in an int and the next 16 in a short. The short passes
        // 0x7FFF -> 0x8000 every 65.5 seconds and the int passes 0x7FFFFFFF in the year 6429: a signed comparison
        // would sort the later UUID first at either point.
        long[] clockReadings = [0x8000, 0x7FFF, 0x1_0000, 0xFFFF, 0x8000_0000_0000, 0x7FFF_FFFF_FFFF];
        var clock = new SequenceClock([.. clockReadings.Select(DateTimeOffset.FromUnixTimeMilliseconds)]);

        var batch = UuidGenerator.CreateBatch(UuidVersion.TimeOrdered, clockReadings.Length, clock);

        batch.Select(TimestampOf).ShouldBe(clockReadings.Order());
        var lines = batch.Select(uuid => UuidGenerator.Format(uuid)).ToList();
        lines.ShouldBe(lines.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(253_402_300_799_999L)]
    public void Version_7_accepts_any_clock_time_from_1970_to_the_end_of_9999(long unixMilliseconds)
    {
        var uuid = UuidGenerator.Create(UuidVersion.TimeOrdered, new FixedClock(DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds)));

        TimestampOf(uuid).ShouldBe(unixMilliseconds);
        uuid.Version.ShouldBe(7);
    }

    [Fact]
    public void Version_7_rejects_a_clock_before_1970()
    {
        var clock = new FixedClock(DateTimeOffset.UnixEpoch.AddMilliseconds(-1));

        Should.Throw<ArgumentOutOfRangeException>(() => UuidGenerator.CreateBatch(UuidVersion.TimeOrdered, 3, clock));
        UuidGenerator.CreateBatch(UuidVersion.Random, 3, clock).Length.ShouldBe(3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(UuidGenerator.MaxCount)]
    public void CreateBatch_accepts_1_to_10000(int count)
    {
        UuidGenerator.CreateBatch(UuidVersion.Random, count).Length.ShouldBe(count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(UuidGenerator.MaxCount + 1)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void CreateBatch_rejects_counts_outside_1_to_10000(int count)
    {
        var ex = Should.Throw<ArgumentOutOfRangeException>(() => UuidGenerator.CreateBatch(UuidVersion.TimeOrdered, count));

        ex.ParamName.ShouldBe("count");
    }

    [Fact]
    public void CreateBatch_rejects_unknown_versions()
    {
        var ex = Should.Throw<ArgumentOutOfRangeException>(() => UuidGenerator.CreateBatch((UuidVersion)6, 3));

        ex.ParamName.ShouldBe("version");
    }

    [Theory]
    [InlineData(false, true, "0193ba74-3c7b-7cde-8f01-23456789abcd")]
    [InlineData(true, true, "0193BA74-3C7B-7CDE-8F01-23456789ABCD")]
    [InlineData(false, false, "0193ba743c7b7cde8f0123456789abcd")]
    [InlineData(true, false, "0193BA743C7B7CDE8F0123456789ABCD")]
    public void Format_writes_hex_digits_in_the_requested_case_with_or_without_hyphens(bool upperCase, bool hyphens, string expected)
    {
        var uuid = Guid.Parse("0193BA74-3C7B-7CDE-8F01-23456789ABCD");

        UuidGenerator.Format(uuid, upperCase, hyphens).ShouldBe(expected);
    }

    [Fact]
    public void Format_defaults_to_the_lowercase_hyphenated_form()
    {
        UuidGenerator.Format(Guid.Empty).ShouldBe("00000000-0000-0000-0000-000000000000");
        UuidGenerator.Format(Guid.AllBitsSet).ShouldBe("ffffffff-ffff-ffff-ffff-ffffffffffff");
    }

    [Fact]
    public void Options_default_to_one_lowercase_hyphenated_version_4_uuid()
    {
        var options = new UuidOptions();

        options.Version.ShouldBe(UuidVersion.Random);
        options.Count.ShouldBe(1);
        options.UpperCase.ShouldBeFalse();
        options.Hyphens.ShouldBeTrue();
    }

    [Theory]
    [InlineData(UuidVersion.Random, false, true, "^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$")]
    [InlineData(UuidVersion.Random, true, false, "^[0-9A-F]{12}4[0-9A-F]{3}[89AB][0-9A-F]{15}$")]
    [InlineData(UuidVersion.TimeOrdered, false, false, "^[0-9a-f]{12}7[0-9a-f]{3}[89ab][0-9a-f]{15}$")]
    [InlineData(UuidVersion.TimeOrdered, true, true, "^[0-9A-F]{8}-[0-9A-F]{4}-7[0-9A-F]{3}-[89AB][0-9A-F]{3}-[0-9A-F]{12}$")]
    public async Task WriteAsync_writes_one_uuid_per_line_with_the_requested_options(
        UuidVersion version, bool upperCase, bool hyphens, string pattern)
    {
        // A writer whose own line break is CRLF shows that the output always uses \n.
        using var writer = new StringWriter { NewLine = "\r\n" };
        var options = new UuidOptions { Version = version, Count = 25, UpperCase = upperCase, Hyphens = hyphens };

        await UuidGenerator.WriteAsync(writer, options, cancellationToken: TestStreams.Ct);

        var text = writer.ToString();
        text.ShouldEndWith("\n");
        text.ShouldNotContain('\r');
        var lines = text[..^1].Split('\n');
        lines.Length.ShouldBe(25);
        lines.ShouldAllBe(line => Regex.IsMatch(line, pattern));
        lines.Distinct().Count().ShouldBe(25);
    }

    [Fact]
    public async Task WriteAsync_takes_version_7_timestamps_from_the_clock()
    {
        using var writer = new StringWriter();
        var options = new UuidOptions { Version = UuidVersion.TimeOrdered, Count = 3 };

        await UuidGenerator.WriteAsync(writer, options, new FixedClock(s_instant), TestStreams.Ct);

        var lines = writer.ToString().TrimEnd('\n').Split('\n');
        lines.ShouldAllBe(line => line.StartsWith("0193ba74-3c7b-7", StringComparison.Ordinal));
        lines.ShouldBe(lines.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task WriteAsync_rejects_an_invalid_count_before_writing_anything()
    {
        using var writer = new StringWriter();

        var ex = await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => UuidGenerator.WriteAsync(writer, new UuidOptions { Count = 0 }, cancellationToken: TestStreams.Ct));

        ex.ParamName.ShouldBe("count");
        writer.ToString().ShouldBeEmpty();
    }

    [Fact]
    public async Task WriteAsync_stops_when_cancelled()
    {
        using var writer = new StringWriter();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => UuidGenerator.WriteAsync(writer, new UuidOptions { Count = 10 }, cancellationToken: cancelled.Token));

        writer.ToString().ShouldBeEmpty();
    }

    [Fact]
    public async Task WriteAsync_requires_a_writer_and_options()
    {
        using var writer = new StringWriter();

        await Should.ThrowAsync<ArgumentNullException>(() => UuidGenerator.WriteAsync(null!, new UuidOptions()));
        await Should.ThrowAsync<ArgumentNullException>(() => UuidGenerator.WriteAsync(writer, null!));
    }

    /// <summary>Reads the 48-bit Unix timestamp in milliseconds that starts a version 7 UUID.</summary>
    private static long TimestampOf(Guid uuid) =>
        (long)(BinaryPrimitives.ReadUInt64BigEndian(uuid.ToByteArray(bigEndian: true)) >> 16);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class SequenceClock(DateTimeOffset[] readings) : TimeProvider
    {
        private int _next;

        public override DateTimeOffset GetUtcNow() => readings[_next++];
    }
}
