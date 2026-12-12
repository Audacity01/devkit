using DevKit.Core.Hashing;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Hashing;

public sealed class ChecksumTests
{
    // Digests of "abc" from FIPS 180-4 and RFC 1321.
    [Theory]
    [InlineData(ChecksumAlgorithm.Md5, "900150983cd24fb0d6963f7d28e17f72")]
    [InlineData(ChecksumAlgorithm.Sha1, "a9993e364706816aba3e25717850c26c9cd0d89d")]
    [InlineData(ChecksumAlgorithm.Sha256, "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    [InlineData(ChecksumAlgorithm.Sha384, "cb00753f45a35e8bb5a03d699ac65007272c32ab0eded1631a8b605a43ff5bed8086072ba1e7cc2358baeca134c825a7")]
    [InlineData(ChecksumAlgorithm.Sha512, "ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f")]
    public async Task Computes_known_digests_as_lowercase_hex(ChecksumAlgorithm algorithm, string expected)
    {
        var digest = await Checksum.ComputeAsync(FromText("abc"), algorithm, Ct);

        digest.ShouldBe(expected);
        Checksum.TryInferAlgorithm(digest, out var inferred).ShouldBeTrue();
        inferred.ShouldBe(algorithm);
    }

    [Fact]
    public async Task Digest_of_empty_input_is_the_well_known_value()
    {
        var digest = await Checksum.ComputeAsync(new MemoryStream(), ChecksumAlgorithm.Sha256, Ct);

        digest.ShouldBe("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
    }

    [Fact]
    public async Task Unknown_algorithm_value_is_rejected()
    {
        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => Checksum.ComputeAsync(new MemoryStream(), (ChecksumAlgorithm)99, Ct));
    }

    [Theory]
    [InlineData("md5", ChecksumAlgorithm.Md5)]
    [InlineData("SHA1", ChecksumAlgorithm.Sha1)]
    [InlineData("sha-256", ChecksumAlgorithm.Sha256)]
    [InlineData(" SHA-384 ", ChecksumAlgorithm.Sha384)]
    [InlineData("sha512", ChecksumAlgorithm.Sha512)]
    public void Parses_algorithm_names(string name, ChecksumAlgorithm expected)
    {
        Checksum.TryParseAlgorithm(name, out var algorithm).ShouldBeTrue();
        algorithm.ShouldBe(expected);
    }

    [Theory]
    [InlineData("crc32")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_unknown_algorithm_names(string? name)
    {
        Checksum.TryParseAlgorithm(name, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(ChecksumAlgorithm.Md5, true, "MD5")]
    [InlineData(ChecksumAlgorithm.Sha1, true, "SHA-1")]
    [InlineData(ChecksumAlgorithm.Sha256, false, "SHA-256")]
    [InlineData(ChecksumAlgorithm.Sha384, false, "SHA-384")]
    [InlineData(ChecksumAlgorithm.Sha512, false, "SHA-512")]
    public void Flags_weak_algorithms_and_names_them(ChecksumAlgorithm algorithm, bool weak, string display)
    {
        Checksum.IsWeak(algorithm).ShouldBe(weak);
        Checksum.DisplayName(algorithm).ShouldBe(display);
    }

    [Fact]
    public void Display_name_of_an_unknown_value_falls_back_to_the_number()
    {
        Checksum.DisplayName((ChecksumAlgorithm)99).ShouldBe("99");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcdef0")]
    public void Cannot_infer_an_algorithm_from_an_unusual_length(string digest)
    {
        Checksum.TryInferAlgorithm(digest, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("A9993E364706816ABA3E25717850C26C9CD0D89D", true)]
    [InlineData("  a9993e364706816aba3e25717850c26c9cd0d89d\n", true)]
    [InlineData("a9993e3647", true)]
    [InlineData("xyz", false)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    public void Recognises_hex_digests(string text, bool expected)
    {
        Checksum.IsHexDigest(text).ShouldBe(expected);
    }

    [Theory]
    [InlineData("ABCDEF", "abcdef", true)]
    [InlineData(" abcdef\n", "abcdef", true)]
    [InlineData("abcdee", "abcdef", false)]
    public void Compares_digests_ignoring_case_and_whitespace(string expected, string actual, bool equal)
    {
        Checksum.DigestsEqual(expected, actual).ShouldBe(equal);
    }

    [Fact]
    public void Lists_algorithm_names_that_all_parse()
    {
        Checksum.AlgorithmNames.Where(name => !Checksum.TryParseAlgorithm(name, out _)).ShouldBeEmpty();
    }
}
