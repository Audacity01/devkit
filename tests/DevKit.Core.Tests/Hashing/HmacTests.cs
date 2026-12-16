using System.Security.Cryptography;
using System.Text;
using DevKit.Core.Hashing;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Hashing;

public sealed class HmacTests
{
    private const string Jefe = "4a656665";
    private const string WhatDoYaWant = "7768617420646f2079612077616e7420666f72206e6f7468696e673f";

    // RFC 4231 test case 2 (key "Jefe"), used where any known value will do.
    private const string Case2Sha256 = "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843";
    private const string Case2Sha256Base64 = "W9zBRr9gdU5qBCQmCJV1x1oAPwidJzmDnexYuWTsOEM=";

    private const string Case7Data =
        "This is a test using a larger than block-size key and a larger than block-size data. The key needs to be hashed before being used by the HMAC algorithm.";

    private static readonly string s_key131 = Repeat("aa", 131);

    // RFC 4231 section 4: HMAC-SHA-256, -384 and -512 for each test case, with the key, data and HMAC in hex. Test
    // case 5 publishes only the first 128 bits of each HMAC.
    private static readonly (int Case, HmacAlgorithm Algorithm, string Key, string Data, string Mac)[] s_rfc4231 =
    [
        (1, HmacAlgorithm.Sha256, Repeat("0b", 20), "4869205468657265", "b0344c61d8db38535ca8afceaf0bf12b881dc200c9833da726e9376c2e32cff7"),
        (1, HmacAlgorithm.Sha384, Repeat("0b", 20), "4869205468657265", "afd03944d84895626b0825f4ab46907f15f9dadbe4101ec682aa034c7cebc59cfaea9ea9076ede7f4af152e8b2fa9cb6"),
        (1, HmacAlgorithm.Sha512, Repeat("0b", 20), "4869205468657265", "87aa7cdea5ef619d4ff0b4241a1d6cb02379f4e2ce4ec2787ad0b30545e17cdedaa833b7d6b8a702038b274eaea3f4e4be9d914eeb61f1702e696c203a126854"),
        (2, HmacAlgorithm.Sha256, Jefe, WhatDoYaWant, Case2Sha256),
        (2, HmacAlgorithm.Sha384, Jefe, WhatDoYaWant, "af45d2e376484031617f78d2b58a6b1b9c7ef464f5a01b47e42ec3736322445e8e2240ca5e69e2c78b3239ecfab21649"),
        (2, HmacAlgorithm.Sha512, Jefe, WhatDoYaWant, "164b7a7bfcf819e2e395fbe73b56e0a387bd64222e831fd610270cd7ea2505549758bf75c05a994a6d034f65f8f0e6fdcaeab1a34d4a6b4b636e070a38bce737"),
        (3, HmacAlgorithm.Sha256, Repeat("aa", 20), Repeat("dd", 50), "773ea91e36800e46854db8ebd09181a72959098b3ef8c122d9635514ced565fe"),
        (3, HmacAlgorithm.Sha384, Repeat("aa", 20), Repeat("dd", 50), "88062608d3e6ad8a0aa2ace014c8a86f0aa635d947ac9febe83ef4e55966144b2a5ab39dc13814b94e3ab6e101a34f27"),
        (3, HmacAlgorithm.Sha512, Repeat("aa", 20), Repeat("dd", 50), "fa73b0089d56a284efb0f0756c890be9b1b5dbdd8ee81a3655f83e33b2279d39bf3e848279a722c806b485a47e67c807b946a337bee8942674278859e13292fb"),
        (4, HmacAlgorithm.Sha256, "0102030405060708090a0b0c0d0e0f10111213141516171819", Repeat("cd", 50), "82558a389a443c0ea4cc819899f2083a85f0faa3e578f8077a2e3ff46729665b"),
        (4, HmacAlgorithm.Sha384, "0102030405060708090a0b0c0d0e0f10111213141516171819", Repeat("cd", 50), "3e8a69b7783c25851933ab6290af6ca77a9981480850009cc5577c6e1f573b4e6801dd23c4a7d679ccf8a386c674cffb"),
        (4, HmacAlgorithm.Sha512, "0102030405060708090a0b0c0d0e0f10111213141516171819", Repeat("cd", 50), "b0ba465637458c6990e5a8c5f61d4af7e576d97ff94b872de76f8050361ee3dba91ca5c11aa25eb4d679275cc5788063a5f19741120c4f2de2adebeb10a298dd"),
        (5, HmacAlgorithm.Sha256, Repeat("0c", 20), "546573742057697468205472756e636174696f6e", "a3b6167473100ee06e0c796c2955552b"),
        (5, HmacAlgorithm.Sha384, Repeat("0c", 20), "546573742057697468205472756e636174696f6e", "3abf34c3503b2a23a46efc619baef897"),
        (5, HmacAlgorithm.Sha512, Repeat("0c", 20), "546573742057697468205472756e636174696f6e", "415fad6271580a531d4179bc891d87a6"),
        (6, HmacAlgorithm.Sha256, s_key131, Hex("Test Using Larger Than Block-Size Key - Hash Key First"), "60e431591ee0b67f0d8a26aacbf5b77f8e0bc6213728c5140546040f0ee37f54"),
        (6, HmacAlgorithm.Sha384, s_key131, Hex("Test Using Larger Than Block-Size Key - Hash Key First"), "4ece084485813e9088d2c63a041bc5b44f9ef1012a2b588f3cd11f05033ac4c60c2ef6ab4030fe8296248df163f44952"),
        (6, HmacAlgorithm.Sha512, s_key131, Hex("Test Using Larger Than Block-Size Key - Hash Key First"), "80b24263c7c1a3ebb71493c1dd7be8b49b46d1f41b4aeec1121b013783f8f3526b56d037e05f2598bd0fd2215d6a1e5295e64f73f63f0aec8b915a985d786598"),
        (7, HmacAlgorithm.Sha256, s_key131, Hex(Case7Data), "9b09ffa71b942fcb27635fbcd5b0e944bfdc63644f0713938a7f51535c3a35e2"),
        (7, HmacAlgorithm.Sha384, s_key131, Hex(Case7Data), "6617178e941f020d351e2f254e8fd32c602420feb0b8fb9adccebb82461e99c5a678cc31e799176d3860e6110c46523e"),
        (7, HmacAlgorithm.Sha512, s_key131, Hex(Case7Data), "e37b6a775dc87dbaa4dfa9f96e5e3ffddebd71f8867289865df5a32d20cdc944b6022cac3c4982b10d5eeb55c3e4de15134676fb6de0446065c97440fa8c6a58"),
    ];

    public static TheoryData<int, HmacAlgorithm, string, string, string> Rfc4231Vectors()
    {
        var data = new TheoryData<int, HmacAlgorithm, string, string, string>();
        foreach (var (testCase, algorithm, key, input, mac) in s_rfc4231)
        {
            data.Add(testCase, algorithm, key, input, mac);
        }

        return data;
    }

    public static TheoryData<HmacAlgorithm, string> Rfc4231FullLengthMacs()
    {
        var data = new TheoryData<HmacAlgorithm, string>();
        foreach (var vector in s_rfc4231.Where(vector => vector.Case != 5))
        {
            data.Add(vector.Algorithm, vector.Mac);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Rfc4231Vectors))]
    public async Task Computes_the_rfc4231_test_vectors(int testCase, HmacAlgorithm algorithm, string key, string data, string expected)
    {
        var mac = await Hmac.ComputeAsync(new MemoryStream(Convert.FromHexString(data)), Convert.FromHexString(key), algorithm, Ct);

        mac.Length.ShouldBe(Hmac.SizeInBytes(algorithm));
        var hex = Convert.ToHexStringLower(mac);
        (testCase == 5 ? hex[..expected.Length] : hex).ShouldBe(expected, $"RFC 4231 test case {testCase}");
    }

    [Theory]
    [MemberData(nameof(Rfc4231FullLengthMacs))]
    public void Rfc4231_macs_verify_as_hex_and_base64(HmacAlgorithm algorithm, string mac)
    {
        var bytes = Convert.FromHexString(mac);
        foreach (var signature in new[] { mac, mac.ToUpperInvariant(), Convert.ToBase64String(bytes), Base64Url(bytes) })
        {
            Hmac.TryParseSignature(signature, algorithm, out var parsed, out var problem).ShouldBeTrue(problem);
            Hmac.Matches(bytes, parsed).ShouldBeTrue();
        }
    }

    [Theory]
    [InlineData(HmacAlgorithm.Sha256)]
    [InlineData(HmacAlgorithm.Sha384)]
    [InlineData(HmacAlgorithm.Sha512)]
    public async Task Streams_large_input_in_small_reads(HmacAlgorithm algorithm)
    {
        var data = new byte[3 * 1024 * 1024 + 11];
        new Random(7).NextBytes(data);
        var key = Encoding.UTF8.GetBytes("streaming key");

        var mac = await Hmac.ComputeAsync(new TrickleStream(data, maxRead: 4093), key, algorithm, Ct);

        var expected = algorithm switch
        {
            HmacAlgorithm.Sha256 => HMACSHA256.HashData(key, data),
            HmacAlgorithm.Sha384 => HMACSHA384.HashData(key, data),
            _ => HMACSHA512.HashData(key, data),
        };
        mac.ShouldBe(expected);
    }

    [Fact]
    public async Task Empty_input_has_an_hmac_too()
    {
        var mac = await Hmac.ComputeAsync(new MemoryStream(), "key"u8.ToArray(), HmacAlgorithm.Sha256, Ct);

        Convert.ToHexStringLower(mac).ShouldBe("5d5d139563c95b5967b9bd9a8c9b233a9dedb45072794cd232dc1b74832607d0");
    }

    [Fact]
    public async Task Unknown_algorithm_values_are_rejected()
    {
        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => Hmac.ComputeAsync(new MemoryStream(), "k"u8.ToArray(), (HmacAlgorithm)99, Ct));
        Should.Throw<ArgumentOutOfRangeException>(() => Hmac.SizeInBytes((HmacAlgorithm)99));
        Should.Throw<ArgumentOutOfRangeException>(() => Hmac.TryDecodeKey("k"u8, (HmacKeyEncoding)99, out _));
        Hmac.DisplayName((HmacAlgorithm)99).ShouldBe("99");
    }

    [Fact]
    public async Task Null_input_is_rejected()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => Hmac.ComputeAsync(null!, "k"u8.ToArray(), HmacAlgorithm.Sha256, Ct));
        Should.Throw<ArgumentNullException>(() => Hmac.TryParseSignature(null!, HmacAlgorithm.Sha256, out _, out _));
    }

    [Theory]
    [InlineData(HmacAlgorithm.Sha256, 32, "HMAC-SHA256")]
    [InlineData(HmacAlgorithm.Sha384, 48, "HMAC-SHA384")]
    [InlineData(HmacAlgorithm.Sha512, 64, "HMAC-SHA512")]
    public void Knows_sizes_and_display_names(HmacAlgorithm algorithm, int size, string display)
    {
        Hmac.SizeInBytes(algorithm).ShouldBe(size);
        Hmac.DisplayName(algorithm).ShouldBe(display);
    }

    [Theory]
    [InlineData("sha256", HmacAlgorithm.Sha256)]
    [InlineData("SHA-384", HmacAlgorithm.Sha384)]
    [InlineData(" sha512 ", HmacAlgorithm.Sha512)]
    public void Parses_algorithm_names(string name, HmacAlgorithm expected)
    {
        Hmac.TryParseAlgorithm(name, out var algorithm).ShouldBeTrue();
        algorithm.ShouldBe(expected);
    }

    [Theory]
    [InlineData("md5")]
    [InlineData("sha1")]
    [InlineData("crc32")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_algorithms_it_does_not_offer(string? name)
    {
        Hmac.TryParseAlgorithm(name, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData("utf8", HmacKeyEncoding.Utf8)]
    [InlineData("UTF-8", HmacKeyEncoding.Utf8)]
    [InlineData("hex", HmacKeyEncoding.Hex)]
    [InlineData(" Base64 ", HmacKeyEncoding.Base64)]
    public void Parses_key_encoding_names(string name, HmacKeyEncoding expected)
    {
        Hmac.TryParseKeyEncoding(name, out var encoding).ShouldBeTrue();
        encoding.ShouldBe(expected);
    }

    [Theory]
    [InlineData("latin1")]
    [InlineData("base64url")]
    [InlineData(null)]
    public void Rejects_unknown_key_encodings(string? name)
    {
        Hmac.TryParseKeyEncoding(name, out _).ShouldBeFalse();
    }

    [Fact]
    public void Lists_names_that_all_parse()
    {
        Hmac.AlgorithmNames.Where(name => !Hmac.TryParseAlgorithm(name, out _)).ShouldBeEmpty();
        Hmac.KeyEncodingNames.Where(name => !Hmac.TryParseKeyEncoding(name, out _)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("key\n", "key")]
    [InlineData("key\r\n", "key")]
    [InlineData("key\n\n", "key\n")]
    [InlineData("key\r", "key\r")]
    [InlineData("key", "key")]
    [InlineData("\n", "")]
    [InlineData("", "")]
    public void Trims_one_trailing_line_break(string content, string expected)
    {
        Encoding.UTF8.GetString(Hmac.TrimTrailingNewline(Encoding.UTF8.GetBytes(content))).ShouldBe(expected);
    }

    [Fact]
    public void Utf8_keys_are_the_bytes_as_they_are()
    {
        byte[] content = [0xFF, 0x00, (byte)' ', 0xEF, 0xBB, 0xBF, (byte)'\n'];

        Hmac.TryDecodeKey(content, HmacKeyEncoding.Utf8, out var key).ShouldBeTrue();

        key.ShouldBe(content);
    }

    [Theory]
    [InlineData("4a656665")]
    [InlineData("4A656665")]
    [InlineData("  4a656665\r\n")]
    [InlineData("\uFEFF4a656665\n")]
    public void Decodes_hex_keys(string text)
    {
        Hmac.TryDecodeKey(Encoding.UTF8.GetBytes(text), HmacKeyEncoding.Hex, out var key).ShouldBeTrue();

        Encoding.UTF8.GetString(key).ShouldBe("Jefe");
    }

    [Theory]
    [InlineData("SmVmZQ==")]
    [InlineData("SmVmZQ")]
    [InlineData("SmVm\nZQ==\n")]
    [InlineData(" SmVmZQ== ")]
    [InlineData("\uFEFFSmVmZQ==")]
    public void Decodes_base64_keys_with_or_without_padding(string text)
    {
        Hmac.TryDecodeKey(Encoding.UTF8.GetBytes(text), HmacKeyEncoding.Base64, out var key).ShouldBeTrue();

        Encoding.UTF8.GetString(key).ShouldBe("Jefe");
    }

    [Theory]
    [InlineData("-_8")]
    [InlineData("-_8=")]
    [InlineData("+/8=")]
    [InlineData("+/8")]
    public void Decodes_both_base64_alphabets(string text)
    {
        Hmac.TryDecodeKey(Encoding.UTF8.GetBytes(text), HmacKeyEncoding.Base64, out var key).ShouldBeTrue();

        key.ShouldBe(new byte[] { 0xFB, 0xFF });
    }

    [Theory]
    [InlineData(HmacKeyEncoding.Hex, "4a65666")]
    [InlineData(HmacKeyEncoding.Hex, "4a6566zz")]
    [InlineData(HmacKeyEncoding.Hex, "4a 65 66 65")]
    [InlineData(HmacKeyEncoding.Hex, "")]
    [InlineData(HmacKeyEncoding.Hex, " \n")]
    [InlineData(HmacKeyEncoding.Hex, "4a65666é")]
    [InlineData(HmacKeyEncoding.Base64, "S")]
    [InlineData(HmacKeyEncoding.Base64, "SmVmZQ=")]
    [InlineData(HmacKeyEncoding.Base64, "SmVm!Q==")]
    [InlineData(HmacKeyEncoding.Base64, "+_8=")]
    [InlineData(HmacKeyEncoding.Base64, "")]
    [InlineData(HmacKeyEncoding.Base64, "\r\n")]
    [InlineData(HmacKeyEncoding.Base64, "SmVmZé==")]
    public void Rejects_malformed_keys(HmacKeyEncoding encoding, string text)
    {
        Hmac.TryDecodeKey(Encoding.UTF8.GetBytes(text), encoding, out var key).ShouldBeFalse();

        key.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(Case2Sha256)]
    [InlineData("5BDCC146BF60754E6A042426089575C75A003F089D2739839DEC58B964EC3843")]
    [InlineData("sha256=" + Case2Sha256)]
    [InlineData("SHA-256=" + Case2Sha256)]
    [InlineData("v0=" + Case2Sha256)]
    [InlineData("  sha256=" + Case2Sha256 + "\n")]
    [InlineData(Case2Sha256Base64)]
    [InlineData("W9zBRr9gdU5qBCQmCJV1x1oAPwidJzmDnexYuWTsOEM")]
    [InlineData("W9zBRr9gdU5qBCQmCJV1x1oAPwidJzmDnexYuWTsOEM=\r\n")]
    [InlineData("sha256=" + Case2Sha256Base64)]
    [InlineData("v1=" + Case2Sha256Base64)]
    public void Parses_hex_and_base64_signatures_with_an_optional_prefix(string signature)
    {
        Hmac.TryParseSignature(signature, HmacAlgorithm.Sha256, out var parsed, out var problem).ShouldBeTrue();

        problem.ShouldBeNull();
        Convert.ToHexStringLower(parsed).ShouldBe(Case2Sha256);
    }

    [Theory]
    [InlineData("", "the signature is not hex or Base64")]
    [InlineData("   ", "the signature is not hex or Base64")]
    [InlineData("sha256=", "the signature is not hex or Base64")]
    [InlineData("sha256=not a signature!", "the signature is not hex or Base64")]
    [InlineData("t=1492774577,v1=5257a869e7ecebeda32affa62cdca3fa51cad7e77a0e56ff536d0ce8e108d8bd", "the signature is not hex or Base64")]
    [InlineData("sha512=" + Case2Sha256, "the signature's 'sha512=' prefix does not match HMAC-SHA256")]
    [InlineData("sha1=aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d", "the signature's 'sha1=' prefix does not match HMAC-SHA256")]
    [InlineData("SHA-512=" + Case2Sha256, "the signature's 'sha512=' prefix does not match HMAC-SHA256")]
    [InlineData("-\r\n-\t-sha1\n-=" + Case2Sha256, "the signature's 'sha1=' prefix does not match HMAC-SHA256")]
    [InlineData("aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d", "the signature is 20 bytes long, but an HMAC-SHA256 is 32 bytes")]
    [InlineData("SmVmZQ==", "the signature is 4 bytes long, but an HMAC-SHA256 is 32 bytes")]
    [InlineData(
        "164b7a7bfcf819e2e395fbe73b56e0a387bd64222e831fd610270cd7ea2505549758bf75c05a994a6d034f65f8f0e6fdcaeab1a34d4a6b4b636e070a38bce737",
        "the signature is 64 bytes long, but an HMAC-SHA256 is 32 bytes")]
    public void Explains_signatures_that_can_never_match(string signature, string expectedProblem)
    {
        Hmac.TryParseSignature(signature, HmacAlgorithm.Sha256, out var parsed, out var problem).ShouldBeFalse();

        problem.ShouldBe(expectedProblem);
        parsed.ShouldBeEmpty();
    }

    [Fact]
    public void A_prefix_must_name_the_algorithm_in_use()
    {
        var sha512 = "sha512=" + new string('a', 128);

        Hmac.TryParseSignature(sha512, HmacAlgorithm.Sha512, out _, out _).ShouldBeTrue();
        Hmac.TryParseSignature(sha512, HmacAlgorithm.Sha384, out _, out var problem).ShouldBeFalse();
        problem.ShouldBe("the signature's 'sha512=' prefix does not match HMAC-SHA384");
    }

    [Fact]
    public void Hex_digits_that_are_also_base64_are_read_by_the_expected_length()
    {
        // 64 hex digits: 32 bytes as hex, or 48 bytes as Base64. The algorithm decides which was meant.
        var text = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));

        Hmac.TryParseSignature(text, HmacAlgorithm.Sha256, out var asHex, out _).ShouldBeTrue();
        Hmac.TryParseSignature(text, HmacAlgorithm.Sha384, out var asBase64, out _).ShouldBeTrue();

        asHex.ShouldBe(Convert.FromHexString(text));
        asBase64.ShouldBe(Convert.FromBase64String(text));
    }

    [Fact]
    public void Matches_only_identical_bytes()
    {
        var mac = Convert.FromHexString(Case2Sha256);
        var flipped = mac.ToArray();
        flipped[^1] ^= 1;

        Hmac.Matches(mac, mac.ToArray()).ShouldBeTrue();
        Hmac.Matches(mac, flipped).ShouldBeFalse();
        Hmac.Matches(mac, mac.AsSpan(0, 16)).ShouldBeFalse();
        Hmac.Matches(mac, []).ShouldBeFalse();
    }

    private static string Repeat(string hexByte, int count) => string.Concat(Enumerable.Repeat(hexByte, count));

    private static string Hex(string text) => Convert.ToHexStringLower(Encoding.ASCII.GetBytes(text));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
