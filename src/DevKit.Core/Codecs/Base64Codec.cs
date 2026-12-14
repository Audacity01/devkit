using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;

namespace DevKit.Core.Codecs;

/// <summary>
/// Streams Base64 and base64url encoding and decoding in fixed-size chunks, so memory use stays flat however large
/// the input is, and each byte is read and transformed once.
/// </summary>
public static class Base64Codec
{
    // A multiple of 3, so every chunk but the last encodes without padding.
    private const int EncodeChunkBytes = 48 * 1024;
    private const int DecodeChunkBytes = 64 * 1024;

    private static readonly byte[] s_newLine = [(byte)'\n'];

    private static readonly SearchValues<char> s_urlAlphabet =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_=");

    /// <summary>Encodes <paramref name="input"/> as one line of Base64 followed by a newline.</summary>
    public static Task EncodeAsync(Stream input, Stream output, CancellationToken cancellationToken = default) =>
        EncodeAsync(input, output, Base64Variant.Standard, cancellationToken);

    /// <summary>
    /// Encodes <paramref name="input"/> as one line of Base64 or base64url followed by a newline. base64url is
    /// written without <c>=</c> padding.
    /// </summary>
    public static async Task EncodeAsync(
        Stream input, Stream output, Base64Variant variant, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ThrowIfUndefined(variant);

        var raw = ArrayPool<byte>.Shared.Rent(EncodeChunkBytes);
        var encoded = ArrayPool<byte>.Shared.Rent(Base64.GetMaxEncodedToUtf8Length(EncodeChunkBytes));
        try
        {
            int read;
            do
            {
                read = await input.ReadAtLeastAsync(
                    raw.AsMemory(0, EncodeChunkBytes), EncodeChunkBytes, throwOnEndOfStream: false, cancellationToken)
                    .ConfigureAwait(false);
                var written = Encode(raw.AsSpan(0, read), encoded, variant);
                await output.WriteAsync(encoded.AsMemory(0, written), cancellationToken).ConfigureAwait(false);
            }
            while (read == EncodeChunkBytes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(raw);
            ArrayPool<byte>.Shared.Return(encoded);
        }

        await output.WriteAsync(s_newLine, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Decodes Base64 text from <paramref name="input"/>. Spaces, tabs and line breaks are ignored, so wrapped
    /// output from other tools decodes too.
    /// </summary>
    /// <exception cref="FormatException">The input has an invalid character, misplaced padding or is truncated.</exception>
    public static Task DecodeAsync(Stream input, Stream output, CancellationToken cancellationToken = default) =>
        DecodeAsync(input, output, Base64Variant.Standard, cancellationToken);

    /// <summary>
    /// Decodes Base64 or base64url text from <paramref name="input"/>. Spaces, tabs and line breaks are ignored, so
    /// wrapped output from other tools decodes too. base64url may be padded or not; padding that is there must
    /// complete the last group of four characters.
    /// </summary>
    /// <exception cref="FormatException">
    /// The input has a character outside the variant's alphabet, misplaced padding or is truncated.
    /// </exception>
    public static async Task DecodeAsync(
        Stream input, Stream output, Base64Variant variant, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ThrowIfUndefined(variant);

        var raw = ArrayPool<byte>.Shared.Rent(DecodeChunkBytes);
        var pending = ArrayPool<byte>.Shared.Rent(DecodeChunkBytes + 4);
        var decoded = ArrayPool<byte>.Shared.Rent(Base64.GetMaxDecodedFromUtf8Length(DecodeChunkBytes + 4));
        try
        {
            var pendingLength = 0;
            int read;
            while ((read = await input.ReadAsync(raw.AsMemory(0, DecodeChunkBytes), cancellationToken).ConfigureAwait(false)) > 0)
            {
                foreach (var b in raw.AsSpan(0, read))
                {
                    if (b is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
                    {
                        pending[pendingLength++] = b;
                    }
                }

                // Hold back the last group: it may carry padding, which is only valid at the very end.
                var hold = pendingLength % 4 == 0 ? Math.Min(4, pendingLength) : pendingLength % 4;
                var ready = pendingLength - hold;
                if (ready > 0)
                {
                    var written = Decode(pending.AsSpan(0, ready), decoded, variant, isFinal: false);
                    await output.WriteAsync(decoded.AsMemory(0, written), cancellationToken).ConfigureAwait(false);
                    pending.AsSpan(ready, hold).CopyTo(pending);
                    pendingLength = hold;
                }
            }

            CheckLastGroup(pending.AsSpan(0, pendingLength), variant);
            if (pendingLength > 0)
            {
                var written = Decode(pending.AsSpan(0, pendingLength), decoded, variant, isFinal: true);
                await output.WriteAsync(decoded.AsMemory(0, written), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(raw);
            ArrayPool<byte>.Shared.Return(pending);
            ArrayPool<byte>.Shared.Return(decoded);
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Decodes short base64url text held in memory, such as one part of a JWT, or returns <see langword="false"/> if
    /// it is not valid base64url. The rules are those of <see cref="DecodeAsync(Stream, Stream, Base64Variant,
    /// CancellationToken)"/> with <see cref="Base64Variant.Url"/>, except that whitespace is not skipped: here it is
    /// invalid.
    /// </summary>
    internal static bool TryDecodeUrl(ReadOnlySpan<char> text, [NotNullWhen(true)] out byte[]? bytes)
    {
        bytes = null;

        // Base64Url would skip whitespace and take '%' as padding; neither is base64url.
        if (text.ContainsAnyExcept(s_urlAlphabet) || HasPartialPadding(text.Length, text.Contains('=')))
        {
            return false;
        }

        var buffer = new byte[Base64Url.GetMaxDecodedLength(text.Length)];
        if (Base64Url.DecodeFromChars(text, buffer, out _, out var written) != OperationStatus.Done)
        {
            return false;
        }

        bytes = buffer.AsSpan(0, written).ToArray();
        return true;
    }

    private static int Encode(ReadOnlySpan<byte> bytes, Span<byte> destination, Base64Variant variant)
    {
        // The destination is large enough for a whole chunk, so encoding always completes.
        _ = variant == Base64Variant.Url
            ? Base64Url.EncodeToUtf8(bytes, destination, out _, out var written)
            : Base64.EncodeToUtf8(bytes, destination, out _, out written);
        return written;
    }

    private static int Decode(ReadOnlySpan<byte> text, Span<byte> destination, Base64Variant variant, bool isFinal)
    {
        // Padding may only end the input; a chunk with more data after it must not contain any.
        if (!isFinal && text.Contains((byte)'='))
        {
            throw InvalidInput(variant);
        }

        // .NET's Base64Url also takes '%' as padding, anywhere it would take '='. RFC 4648 pads with '=' only.
        if (variant == Base64Variant.Url && text.Contains((byte)'%'))
        {
            throw InvalidInput(variant);
        }

        var status = variant == Base64Variant.Url
            ? Base64Url.DecodeFromUtf8(text, destination, out _, out var written)
            : Base64.DecodeFromUtf8(text, destination, out _, out written);
        return status == OperationStatus.Done ? written : throw InvalidInput(variant);
    }

    /// <summary>
    /// Checks the group left at the end of the input (whitespace removed), the only one that may be padded or, in
    /// base64url, shorter than four characters. Everything before it was decoded in whole groups.
    /// </summary>
    private static void CheckLastGroup(ReadOnlySpan<byte> group, Base64Variant variant)
    {
        if (variant == Base64Variant.Standard)
        {
            if (group.Length % 4 != 0)
            {
                throw new FormatException("The Base64 input is truncated: its length is not a multiple of 4.");
            }

            return;
        }

        // Unpadded base64url ends with 2 or 3 characters (1 or 2 bytes); a single character cannot hold a byte.
        if (group.Length % 4 == 1)
        {
            throw new FormatException("The base64url input is truncated: its length is one more than a multiple of 4.");
        }

        if (HasPartialPadding(group.Length, group.Contains((byte)'=')))
        {
            throw InvalidInput(variant);
        }
    }

    /// <summary>
    /// Tells whether base64url padding fails to complete the last group. Padding is optional, but when present it
    /// must fill the group: <c>Zg==</c> or <c>Zg</c>, not <c>Zg=</c>, which .NET's <see cref="Base64Url"/> accepts.
    /// </summary>
    private static bool HasPartialPadding(int length, bool padded) => padded && length % 4 != 0;

    private static FormatException InvalidInput(Base64Variant variant) =>
        new(variant == Base64Variant.Url ? "The input is not valid base64url." : "The input is not valid Base64.");

    private static void ThrowIfUndefined(Base64Variant variant)
    {
        if (!Enum.IsDefined(variant))
        {
            throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown Base64 variant.");
        }
    }
}
