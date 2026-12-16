using System.Buffers;
using System.Security.Cryptography;

namespace DevKit.Core.Hashing;

/// <summary>The hash functions <see cref="Hmac"/> supports.</summary>
public enum HmacAlgorithm
{
    /// <summary>HMAC-SHA256: the default, and what GitHub, Stripe and Slack webhooks use.</summary>
    Sha256,

    /// <summary>HMAC-SHA384.</summary>
    Sha384,

    /// <summary>HMAC-SHA512.</summary>
    Sha512,
}

/// <summary>How a key is written in an environment variable or a key file.</summary>
public enum HmacKeyEncoding
{
    /// <summary>The bytes as they are: a key file's raw bytes, or the UTF-8 bytes of a variable's text.</summary>
    Utf8,

    /// <summary>Hexadecimal digits in either case; surrounding whitespace is ignored.</summary>
    Hex,

    /// <summary>Base64 or base64url, with or without <c>=</c> padding; whitespace is ignored.</summary>
    Base64,
}

/// <summary>
/// Computes HMACs (RFC 2104) over streams and checks them against signatures in constant time. Nothing here puts
/// key material into a message.
/// </summary>
public static class Hmac
{
    /// <summary>The names accepted by <see cref="TryParseAlgorithm"/>, in display order.</summary>
    public static IReadOnlyList<string> AlgorithmNames { get; } = ["sha256", "sha384", "sha512"];

    /// <summary>The names accepted by <see cref="TryParseKeyEncoding"/>, in display order.</summary>
    public static IReadOnlyList<string> KeyEncodingNames { get; } = ["utf8", "hex", "base64"];

    /// <summary>Parses an algorithm name such as <c>sha256</c> or <c>SHA-512</c>.</summary>
    public static bool TryParseAlgorithm(string? name, out HmacAlgorithm algorithm)
    {
        algorithm = HmacAlgorithm.Sha256;
        return Checksum.TryParseAlgorithm(name, out var digest) && TryFromChecksum(digest, out algorithm);
    }

    /// <summary>Parses a key encoding name: <c>utf8</c> (or <c>utf-8</c>), <c>hex</c> or <c>base64</c>.</summary>
    public static bool TryParseKeyEncoding(string? name, out HmacKeyEncoding encoding)
    {
        (var found, encoding) = name?.Trim().ToLowerInvariant() switch
        {
            "utf8" or "utf-8" => (true, HmacKeyEncoding.Utf8),
            "hex" => (true, HmacKeyEncoding.Hex),
            "base64" => (true, HmacKeyEncoding.Base64),
            _ => (false, HmacKeyEncoding.Utf8),
        };
        return found;
    }

    /// <summary>Gets the display name of an algorithm, such as <c>HMAC-SHA256</c>.</summary>
    public static string DisplayName(HmacAlgorithm algorithm) => algorithm switch
    {
        HmacAlgorithm.Sha256 => "HMAC-SHA256",
        HmacAlgorithm.Sha384 => "HMAC-SHA384",
        HmacAlgorithm.Sha512 => "HMAC-SHA512",
        _ => algorithm.ToString(),
    };

    /// <summary>Gets the length of the algorithm's HMAC in bytes: 32, 48 or 64.</summary>
    public static int SizeInBytes(HmacAlgorithm algorithm) => algorithm switch
    {
        HmacAlgorithm.Sha256 => HMACSHA256.HashSizeInBytes,
        HmacAlgorithm.Sha384 => HMACSHA384.HashSizeInBytes,
        HmacAlgorithm.Sha512 => HMACSHA512.HashSizeInBytes,
        _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown algorithm."),
    };

    /// <summary>Streams <paramref name="input"/> through the HMAC and returns the result.</summary>
    public static async Task<byte[]> ComputeAsync(
        Stream input, ReadOnlyMemory<byte> key, HmacAlgorithm algorithm, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        return algorithm switch
        {
            HmacAlgorithm.Sha256 => await HMACSHA256.HashDataAsync(key, input, cancellationToken).ConfigureAwait(false),
            HmacAlgorithm.Sha384 => await HMACSHA384.HashDataAsync(key, input, cancellationToken).ConfigureAwait(false),
            HmacAlgorithm.Sha512 => await HMACSHA512.HashDataAsync(key, input, cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown algorithm."),
        };
    }

    /// <summary>Removes one trailing line break (LF or CRLF), such as the one an editor or <c>echo</c> adds to a file.</summary>
    public static ReadOnlySpan<byte> TrimTrailingNewline(ReadOnlySpan<byte> content) =>
        content.EndsWith("\r\n"u8) ? content[..^2]
        : content.EndsWith("\n"u8) ? content[..^1]
        : content;

    /// <summary>
    /// Decodes a key written in <paramref name="encoding"/>. <see cref="HmacKeyEncoding.Utf8"/> takes the bytes as
    /// they are; hex and Base64 text may be surrounded by whitespace and may start with a UTF-8 byte-order mark.
    /// </summary>
    /// <returns><see langword="false"/> when the text is not valid in that encoding.</returns>
    public static bool TryDecodeKey(ReadOnlySpan<byte> content, HmacKeyEncoding encoding, out byte[] key)
    {
        switch (encoding)
        {
            case HmacKeyEncoding.Utf8:
                key = content.ToArray();
                return true;
            case HmacKeyEncoding.Hex:
            case HmacKeyEncoding.Base64:
                return TryDecodeText(content, encoding, out key);
            default:
                throw new ArgumentOutOfRangeException(nameof(encoding), encoding, "Unknown key encoding.");
        }
    }

    /// <summary>
    /// Reads a signature to check an HMAC against: hex, or Base64 (standard or URL-safe, padding optional),
    /// optionally after a label such as GitHub's <c>sha256=</c> or Slack's <c>v0=</c>. A label that names an
    /// algorithm must name <paramref name="algorithm"/>; other labels are ignored. Surrounding whitespace is ignored.
    /// </summary>
    /// <param name="signature">The signature text.</param>
    /// <param name="algorithm">The algorithm the HMAC is computed with.</param>
    /// <param name="expected">The signature's bytes, when it is usable.</param>
    /// <param name="problem">Why the signature can never match, such as a wrong length; <see langword="null"/> when usable.</param>
    /// <returns><see langword="true"/> when the signature is well formed and has the algorithm's length.</returns>
    public static bool TryParseSignature(string signature, HmacAlgorithm algorithm, out byte[] expected, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(signature);

        expected = [];
        var value = signature.AsSpan().Trim();

        // "sha256=<hex>": the first '=' starts a value unless it is only Base64 padding at the very end.
        var equals = value.IndexOf('=');
        if (equals > 0 && !value[equals..].TrimStart('=').IsEmpty)
        {
            var label = value[..equals].Trim().ToString();
            value = value[(equals + 1)..].Trim();
            if (Checksum.TryParseAlgorithm(label, out var named)
                && !(TryFromChecksum(named, out var labelled) && labelled == algorithm))
            {
                // The canonical name, not the label as written: a webhook signature is untrusted input, and a label
                // such as "-\n-sha1" still parses, so echoing it would put control characters in a log.
                problem = $"the signature's '{named.ToString().ToLowerInvariant()}=' prefix does not match {DisplayName(algorithm)}";
                return false;
            }
        }

        var size = SizeInBytes(algorithm);
        var isHex = TryDecodeHex(value, out var hex);
        var isBase64 = TryDecodeBase64(value, out var base64);
        if (!isHex && !isBase64)
        {
            problem = "the signature is not hex or Base64";
            return false;
        }

        // Even-length hex is often valid Base64 too; the algorithm's length decides which reading was meant.
        expected = isHex && (hex.Length == size || !isBase64 || base64.Length != size) ? hex : base64;
        if (expected.Length != size)
        {
            problem = $"the signature is {expected.Length} bytes long, but an {DisplayName(algorithm)} is {size} bytes";
            expected = [];
            return false;
        }

        problem = null;
        return true;
    }

    /// <summary>
    /// Compares a computed HMAC with a signature in constant time, so the time taken does not reveal how many
    /// leading bytes were right.
    /// </summary>
    public static bool Matches(ReadOnlySpan<byte> computed, ReadOnlySpan<byte> signature) =>
        CryptographicOperations.FixedTimeEquals(computed, signature);

    private static bool TryFromChecksum(ChecksumAlgorithm digest, out HmacAlgorithm algorithm)
    {
        (var supported, algorithm) = digest switch
        {
            ChecksumAlgorithm.Sha256 => (true, HmacAlgorithm.Sha256),
            ChecksumAlgorithm.Sha384 => (true, HmacAlgorithm.Sha384),
            ChecksumAlgorithm.Sha512 => (true, HmacAlgorithm.Sha512),
            _ => (false, HmacAlgorithm.Sha256),
        };
        return supported;
    }

    private static bool TryDecodeText(ReadOnlySpan<byte> content, HmacKeyEncoding encoding, out byte[] key)
    {
        key = [];
        if (content is [0xEF, 0xBB, 0xBF, ..])
        {
            content = content[3..];
        }

        // Hex and Base64 are ASCII; widening each byte keeps the key out of immutable strings and lets it be wiped.
        var text = new char[content.Length];
        try
        {
            for (var i = 0; i < content.Length; i++)
            {
                if (content[i] > 0x7F)
                {
                    return false;
                }

                text[i] = (char)content[i];
            }

            var trimmed = text.AsSpan().Trim();
            return encoding == HmacKeyEncoding.Hex ? TryDecodeHex(trimmed, out key) : TryDecodeBase64(trimmed, out key);
        }
        finally
        {
            Array.Clear(text);
        }
    }

    private static bool TryDecodeHex(ReadOnlySpan<char> text, out byte[] bytes)
    {
        bytes = [];
        if (text.IsEmpty || text.Length % 2 != 0)
        {
            return false;
        }

        var buffer = new byte[text.Length / 2];
        if (Convert.FromHexString(text, buffer, out _, out _) != OperationStatus.Done)
        {
            CryptographicOperations.ZeroMemory(buffer);
            return false;
        }

        bytes = buffer;
        return true;
    }

    private static bool TryDecodeBase64(ReadOnlySpan<char> text, out byte[] bytes)
    {
        bytes = [];
        var buffer = new char[text.Length + 2];
        try
        {
            // Drop whitespace (wrapped Base64) and map base64url to the standard alphabet. Mixing the two is invalid.
            var length = 0;
            var standardOnly = false;
            var urlOnly = false;
            foreach (var c in text)
            {
                switch (c)
                {
                    case ' ' or '\t' or '\r' or '\n':
                        continue;
                    case '+' or '/':
                        standardOnly = true;
                        break;
                    case '-' or '_':
                        urlOnly = true;
                        break;
                }

                buffer[length++] = c switch
                {
                    '-' => '+',
                    '_' => '/',
                    _ => c,
                };
            }

            if (length == 0 || (standardOnly && urlOnly))
            {
                return false;
            }

            // Padding is optional: complete the last group when it is missing.
            if (buffer[length - 1] != '=')
            {
                switch (length % 4)
                {
                    case 1:
                        return false;
                    case 2:
                        buffer[length++] = '=';
                        buffer[length++] = '=';
                        break;
                    case 3:
                        buffer[length++] = '=';
                        break;
                }
            }

            var decoded = new byte[length / 4 * 3];
            var valid = Convert.TryFromBase64Chars(buffer.AsSpan(0, length), decoded, out var written);
            if (valid)
            {
                bytes = decoded[..written];
            }

            CryptographicOperations.ZeroMemory(decoded);
            return valid;
        }
        finally
        {
            Array.Clear(buffer);
        }
    }
}
