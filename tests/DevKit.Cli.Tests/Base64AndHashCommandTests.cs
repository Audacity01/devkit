using System.Security.Cryptography;

namespace DevKit.Cli.Tests;

public sealed class Base64AndHashCommandTests
{
    private const string HelloSha256 = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";

    [Fact]
    public async Task Base64_round_trips_binary_files()
    {
        using var temp = new TempDirectory();
        var data = RandomNumberGenerator.GetBytes(200_001);
        var original = temp.WriteBytes("blob.bin", data);
        var encoded = temp.PathOf("blob.b64");
        var decoded = temp.PathOf("blob.out");

        (await CliHarness.RunAsync("base64", "encode", original, "-o", encoded)).ExitCode.ShouldBe(0);
        (await CliHarness.RunAsync("base64", "decode", encoded, "-o", decoded)).ExitCode.ShouldBe(0);

        File.ReadAllBytes(decoded).ShouldBe(data);
        File.ReadAllText(encoded).ShouldBe(Convert.ToBase64String(data) + "\n");
    }

    [Fact]
    public async Task Base64_encodes_stdin()
    {
        var result = await CliHarness.RunWithInputAsync("hello", "base64", "encode");

        result.Stdout.ShouldBe("aGVsbG8=\n");
    }

    [Fact]
    public async Task Base64_decode_of_invalid_input_fails()
    {
        var result = await CliHarness.RunWithInputAsync("aGVsbG8", "base64", "decode");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe("error: The Base64 input is truncated: its length is not a multiple of 4.\n");
    }

    [Theory]
    [InlineData("--url")]
    [InlineData("-", "--url")]
    public async Task Base64_url_encodes_stdin_without_padding(params string[] options)
    {
        var result = await CliHarness.RunWithInputAsync("<<???>>", ["base64", "encode", .. options]);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("PDw_Pz8-Pg\n");
        result.Stderr.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("PDw_Pz8-Pg")]
    [InlineData("PDw_Pz8-Pg==")]
    [InlineData("PDw_\r\nPz8-\r\nPg\r\n")]
    public async Task Base64_url_decodes_stdin_with_or_without_padding(string input)
    {
        var result = await CliHarness.RunWithInputAsync(input, "base64", "decode", "--url");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("<<???>>");
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Base64_url_round_trips_binary_files()
    {
        using var temp = new TempDirectory();
        var data = RandomNumberGenerator.GetBytes(200_002);
        var original = temp.WriteBytes("blob.bin", data);
        var encoded = temp.PathOf("blob.b64url");
        var decoded = temp.PathOf("blob.out");

        (await CliHarness.RunAsync("base64", "encode", "--url", original, "-o", encoded)).ExitCode.ShouldBe(0);
        (await CliHarness.RunAsync("base64", "decode", encoded, "--url", "-o", decoded)).ExitCode.ShouldBe(0);

        File.ReadAllBytes(decoded).ShouldBe(data);
        File.ReadAllText(encoded).ShouldBe(
            Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_') + "\n");
    }

    [Theory]
    [InlineData("PDw/Pz8+Pg==", "error: The input is not valid base64url.\n")]
    [InlineData("PDw_Pz8-Pg=", "error: The input is not valid base64url.\n")]
    [InlineData("PDw_Pz8-Pg%%", "error: The input is not valid base64url.\n")]
    [InlineData("PDw_Pz8-P", "error: The base64url input is truncated: its length is one more than a multiple of 4.\n")]
    public async Task Base64_url_decode_of_invalid_input_fails(string input, string error)
    {
        var result = await CliHarness.RunWithInputAsync(input, "base64", "decode", "--url");

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe(error);
    }

    [Fact]
    public async Task Base64_url_decode_failure_leaves_no_output_file()
    {
        using var temp = new TempDirectory();
        var input = temp.Write("token.txt", "PDw_Pz8-P");
        var output = temp.PathOf("token.bin");

        var result = await CliHarness.RunAsync("base64", "decode", "--url", input, "-o", output);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        Directory.GetFiles(temp.Root).ShouldBe(new[] { input });
    }

    [Fact]
    public async Task Base64_decode_without_url_rejects_base64url_input()
    {
        var result = await CliHarness.RunWithInputAsync("PDw_Pz8-Pg==", "base64", "decode");

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("error: The input is not valid Base64.\n");
    }

    [Fact]
    public async Task Hash_compute_prints_sha256sum_lines()
    {
        using var temp = new TempDirectory();
        var a = temp.Write("a.txt", "hello");
        var b = temp.Write("b.txt", "");

        var result = await CliHarness.RunAsync("hash", "compute", a, b);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(
            $"{HelloSha256}  {a}\n" +
            $"e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855  {b}\n");
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Hash_compute_warns_when_the_algorithm_is_weak()
    {
        var result = await CliHarness.RunWithInputAsync("hello", "hash", "compute", "-a", "md5");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("5d41402abc4b2a76b9719d911017c592  -\n");
        result.Stderr.ShouldBe("warning: MD5 is not collision-resistant; use it only to detect accidental corruption.\n");
    }

    [Fact]
    public async Task Hash_verify_infers_the_algorithm_and_accepts_any_case()
    {
        using var temp = new TempDirectory();
        var file = temp.Write("hello.txt", "hello");

        var result = await CliHarness.RunAsync("hash", "verify", file, HelloSha256.ToUpperInvariant());

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe($"OK: {file} matches (SHA-256)\n");
    }

    [Fact]
    public async Task Hash_verify_reports_a_mismatch_with_exit_code_1()
    {
        using var temp = new TempDirectory();
        var file = temp.Write("hello.txt", "hello!");

        var result = await CliHarness.RunAsync("hash", "verify", file, HelloSha256);

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldContain($"MISMATCH: {file} (SHA-256)");
        result.Stderr.ShouldContain($"expected: {HelloSha256}");
    }

    [Theory]
    [InlineData("not-hex", "error: 'not-hex' is not a hex digest.")]
    [InlineData("abcd", "error: cannot tell the algorithm from a 4-character digest; pass --algorithm.")]
    public async Task Hash_verify_rejects_unusable_digests(string digest, string error)
    {
        var result = await CliHarness.RunWithInputAsync("x", "hash", "verify", "-", digest);

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe(error + "\n");
    }

    [Fact]
    public async Task Hash_verify_uses_an_explicit_algorithm()
    {
        var result = await CliHarness.RunWithInputAsync("hello", "hash", "verify", "-", "aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d", "-a", "sha1");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("OK: - matches (SHA-1)\n");
    }

    [Theory]
    [InlineData("same", 0, "identical")]
    [InlineData("other", 1, "different")]
    public async Task Hash_compare_sets_the_exit_code(string secondContent, int exitCode, string verdict)
    {
        using var temp = new TempDirectory();
        var first = temp.Write("1.txt", "same");
        var second = temp.Write("2.txt", secondContent);

        var result = await CliHarness.RunAsync("hash", "compare", first, second);

        result.ExitCode.ShouldBe(exitCode);
        result.Stdout.ShouldStartWith(verdict + "\n");
    }
}
