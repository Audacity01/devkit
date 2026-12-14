using System.Text;

namespace DevKit.Core.Uuids;

/// <summary>The UUID versions <see cref="UuidGenerator"/> creates, as defined by RFC 9562.</summary>
public enum UuidVersion
{
    /// <summary>Version 4: 122 random bits.</summary>
    Random = 4,

    /// <summary>
    /// Version 7: a 48-bit Unix timestamp in milliseconds followed by 74 random bits, so the values sort by creation
    /// time. Database keys are the usual use: unlike random keys, new ones are added at the end of an index.
    /// </summary>
    TimeOrdered = 7,
}

/// <summary>Options for <see cref="UuidGenerator.WriteAsync"/>.</summary>
public sealed record UuidOptions
{
    /// <summary>Gets the UUID version to create.</summary>
    public UuidVersion Version { get; init; } = UuidVersion.Random;

    /// <summary>Gets how many UUIDs to create (1 to <see cref="UuidGenerator.MaxCount"/>).</summary>
    public int Count { get; init; } = 1;

    /// <summary>Gets a value indicating whether the hex digits are uppercase rather than lowercase.</summary>
    public bool UpperCase { get; init; }

    /// <summary>Gets a value indicating whether hyphens separate the groups (36 characters) or not (32).</summary>
    public bool Hyphens { get; init; } = true;
}

/// <summary>Creates and formats RFC 9562 UUIDs, also known as GUIDs.</summary>
public static class UuidGenerator
{
    /// <summary>The largest number of UUIDs <see cref="CreateBatch"/> and <see cref="WriteAsync"/> create at once.</summary>
    public const int MaxCount = 10_000;

    // 36 characters in the hyphenated form, plus the line break WriteAsync adds.
    private const int MaxLineLength = 37;

    /// <summary>Creates one UUID.</summary>
    /// <param name="version">The version to create.</param>
    /// <param name="timeProvider">The clock a version 7 UUID takes its timestamp from; the system clock by default.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="version"/> is not a defined value, or a version 7 UUID is asked for and the clock reads a time
    /// before 1970, which the 48-bit Unix timestamp cannot hold.
    /// </exception>
    public static Guid Create(UuidVersion version, TimeProvider? timeProvider = null) => version switch
    {
        UuidVersion.Random => Guid.NewGuid(),
        UuidVersion.TimeOrdered => Guid.CreateVersion7((timeProvider ?? TimeProvider.System).GetUtcNow()),
        _ => throw new ArgumentOutOfRangeException(nameof(version), version, "Only UUID versions 4 and 7 are supported."),
    };

    /// <summary>
    /// Creates <paramref name="count"/> UUIDs. A version 7 batch is returned in ascending order, so each value sorts
    /// after the one before it even when several were created in the same millisecond, as RFC 9562 (section 6.2)
    /// asks of batches. A version 4 batch is left in the order it was created.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="count"/> is less than 1 or greater than <see cref="MaxCount"/>, <paramref name="version"/>
    /// is not a defined value, or the clock reads a time before 1970 (see <see cref="Create"/>).
    /// </exception>
    public static Guid[] CreateBatch(UuidVersion version, int count, TimeProvider? timeProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MaxCount);

        var batch = new Guid[count];
        for (var i = 0; i < batch.Length; i++)
        {
            batch[i] = Create(version, timeProvider);
        }

        if (version == UuidVersion.TimeOrdered)
        {
            // Guid compares its fields as unsigned numbers from the first byte of the text form to the last, and a
            // version 7 UUID starts with its timestamp, so sorting keeps the timestamps ascending and orders the
            // values that share a millisecond.
            Array.Sort(batch);
        }

        return batch;
    }

    /// <summary>
    /// Formats <paramref name="uuid"/> as 36 characters with hyphens (<c>8-4-4-4-12</c>) or 32 without, in
    /// lowercase (the RFC 9562 form) or uppercase.
    /// </summary>
    public static string Format(Guid uuid, bool upperCase = false, bool hyphens = true)
    {
        Span<char> buffer = stackalloc char[MaxLineLength];
        return new string(buffer[..FormatInto(buffer, uuid, upperCase, hyphens)]);
    }

    /// <summary>
    /// Creates <see cref="UuidOptions.Count"/> UUIDs (see <see cref="CreateBatch"/>) and writes them to
    /// <paramref name="output"/>, one per line, each followed by <c>\n</c>.
    /// </summary>
    /// <param name="output">The writer to write the lines to; it is flushed at the end.</param>
    /// <param name="options">The version, count and format.</param>
    /// <param name="timeProvider">The clock version 7 UUIDs take their timestamps from; the system clock by default.</param>
    /// <param name="cancellationToken">Cancels the write between lines.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The count or version in <paramref name="options"/> is out of range, or the clock reads a time before 1970.
    /// </exception>
    public static async Task WriteAsync(
        TextWriter output, UuidOptions options, TimeProvider? timeProvider = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);

        var line = new char[MaxLineLength];
        foreach (var uuid in CreateBatch(options.Version, options.Count, timeProvider))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var length = FormatInto(line, uuid, options.UpperCase, options.Hyphens);
            line[length] = '\n';
            await output.WriteAsync(line.AsMemory(0, length + 1), cancellationToken).ConfigureAwait(false);
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static int FormatInto(Span<char> destination, Guid uuid, bool upperCase, bool hyphens)
    {
        // "D" is 8-4-4-4-12 lowercase hex with hyphens and "N" the same digits without them; neither depends on culture.
        uuid.TryFormat(destination, out var written, hyphens ? "D" : "N");
        if (upperCase)
        {
            Ascii.ToUpperInPlace(destination[..written], out _);
        }

        return written;
    }
}
