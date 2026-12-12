using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace DevKit.Core.Hashing;

/// <summary>The digest algorithms <see cref="Checksum"/> supports.</summary>
public enum ChecksumAlgorithm
{
    /// <summary>MD5: 128-bit, broken for security use; checksums only.</summary>
    Md5,

    /// <summary>SHA-1: 160-bit, broken for security use; checksums only.</summary>
    Sha1,

    /// <summary>SHA-256: the default.</summary>
    Sha256,

    /// <summary>SHA-384.</summary>
    Sha384,

    /// <summary>SHA-512.</summary>
    Sha512,
}

/// <summary>Computes and compares file digests as lowercase hex.</summary>
public static class Checksum
{
    /// <summary>The names accepted by <see cref="TryParseAlgorithm"/>, in display order.</summary>
    public static IReadOnlyList<string> AlgorithmNames { get; } = ["md5", "sha1", "sha256", "sha384", "sha512"];

    /// <summary>Streams <paramref name="input"/> through the algorithm and returns the digest as lowercase hex.</summary>
    [SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "SHA-1 is offered for verifying published checksums, never for security; the CLI warns.")]
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "MD5 is offered for verifying published checksums, never for security; the CLI warns.")]
    public static async Task<string> ComputeAsync(
        Stream input, ChecksumAlgorithm algorithm, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        var digest = algorithm switch
        {
            ChecksumAlgorithm.Md5 => await MD5.HashDataAsync(input, cancellationToken).ConfigureAwait(false),
            ChecksumAlgorithm.Sha1 => await SHA1.HashDataAsync(input, cancellationToken).ConfigureAwait(false),
            ChecksumAlgorithm.Sha256 => await SHA256.HashDataAsync(input, cancellationToken).ConfigureAwait(false),
            ChecksumAlgorithm.Sha384 => await SHA384.HashDataAsync(input, cancellationToken).ConfigureAwait(false),
            ChecksumAlgorithm.Sha512 => await SHA512.HashDataAsync(input, cancellationToken).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown algorithm."),
        };

        return Convert.ToHexStringLower(digest);
    }

    /// <summary>Gets whether the algorithm is unsuitable for anything but accidental-corruption checks.</summary>
    public static bool IsWeak(ChecksumAlgorithm algorithm) => algorithm is ChecksumAlgorithm.Md5 or ChecksumAlgorithm.Sha1;

    /// <summary>Parses an algorithm name such as <c>sha256</c>, <c>SHA-256</c> or <c>md5</c>.</summary>
    public static bool TryParseAlgorithm(string? name, out ChecksumAlgorithm algorithm)
    {
        var normalized = name?.Replace("-", string.Empty, StringComparison.Ordinal).Trim().ToLowerInvariant();
        (var found, algorithm) = normalized switch
        {
            "md5" => (true, ChecksumAlgorithm.Md5),
            "sha1" => (true, ChecksumAlgorithm.Sha1),
            "sha256" => (true, ChecksumAlgorithm.Sha256),
            "sha384" => (true, ChecksumAlgorithm.Sha384),
            "sha512" => (true, ChecksumAlgorithm.Sha512),
            _ => (false, ChecksumAlgorithm.Sha256),
        };
        return found;
    }

    /// <summary>Gets the display name of an algorithm, such as <c>SHA-256</c>.</summary>
    public static string DisplayName(ChecksumAlgorithm algorithm) => algorithm switch
    {
        ChecksumAlgorithm.Md5 => "MD5",
        ChecksumAlgorithm.Sha1 => "SHA-1",
        ChecksumAlgorithm.Sha256 => "SHA-256",
        ChecksumAlgorithm.Sha384 => "SHA-384",
        ChecksumAlgorithm.Sha512 => "SHA-512",
        _ => algorithm.ToString(),
    };

    /// <summary>Infers the algorithm from the length of a hex digest (32 = MD5 ... 128 = SHA-512).</summary>
    public static bool TryInferAlgorithm(string hexDigest, out ChecksumAlgorithm algorithm)
    {
        ArgumentNullException.ThrowIfNull(hexDigest);

        (var found, algorithm) = NormalizeHex(hexDigest).Length switch
        {
            32 => (true, ChecksumAlgorithm.Md5),
            40 => (true, ChecksumAlgorithm.Sha1),
            64 => (true, ChecksumAlgorithm.Sha256),
            96 => (true, ChecksumAlgorithm.Sha384),
            128 => (true, ChecksumAlgorithm.Sha512),
            _ => (false, ChecksumAlgorithm.Sha256),
        };
        return found;
    }

    /// <summary>Gets whether the text is a hex digest (surrounding whitespace allowed, any case).</summary>
    public static bool IsHexDigest(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var hex = NormalizeHex(text);
        return hex.Length > 0 && hex.Length % 2 == 0 && hex.All(char.IsAsciiHexDigit);
    }

    /// <summary>Compares two hex digests, ignoring case and surrounding whitespace.</summary>
    public static bool DigestsEqual(string expected, string actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        return string.Equals(NormalizeHex(expected), NormalizeHex(actual), StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeHex(string text) => text.Trim();
}
