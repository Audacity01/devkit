using System.Buffers;
using System.Buffers.Text;

namespace DevKit.Core.Codecs;

/// <summary>
/// Streams Base64 encoding and decoding in fixed-size chunks, so memory use stays flat however large the input
/// is, and each byte is read and transformed once.
/// </summary>
public static class Base64Codec
{
    // A multiple of 3, so every chunk but the last encodes without padding.
    private const int EncodeChunkBytes = 48 * 1024;
    private const int DecodeChunkBytes = 64 * 1024;

    private static readonly byte[] s_newLine = [(byte)'\n'];

    /// <summary>Encodes <paramref name="input"/> as one line of Base64 followed by a newline.</summary>
    public static async Task EncodeAsync(Stream input, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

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
                Base64.EncodeToUtf8(raw.AsSpan(0, read), encoded, out _, out var written);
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
    public static async Task DecodeAsync(Stream input, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);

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
                    var written = Decode(pending.AsSpan(0, ready), decoded, isFinal: false);
                    await output.WriteAsync(decoded.AsMemory(0, written), cancellationToken).ConfigureAwait(false);
                    pending.AsSpan(ready, hold).CopyTo(pending);
                    pendingLength = hold;
                }
            }

            if (pendingLength % 4 != 0)
            {
                throw new FormatException("The Base64 input is truncated: its length is not a multiple of 4.");
            }

            if (pendingLength > 0)
            {
                var written = Decode(pending.AsSpan(0, pendingLength), decoded, isFinal: true);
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

    private static int Decode(ReadOnlySpan<byte> base64, Span<byte> destination, bool isFinal)
    {
        // Padding may only end the input; a chunk with more data after it must not contain any.
        if (!isFinal && base64.Contains((byte)'='))
        {
            throw new FormatException("The input is not valid Base64.");
        }

        var status = Base64.DecodeFromUtf8(base64, destination, out _, out var written);
        return status == OperationStatus.Done ? written : throw new FormatException("The input is not valid Base64.");
    }
}
