using System.Security.Cryptography;
using System.Text;

namespace DevKit.Cli.Tests;

public sealed class HmacCommandTests
{
    // RFC 4231 test case 2: key "Jefe".
    private const string Data = "what do ya want for nothing?";
    private const string Sha256 = "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843";
    private const string Sha256Base64 = "W9zBRr9gdU5qBCQmCJV1x1oAPwidJzmDnexYuWTsOEM=";
    private const string Sha384 = "af45d2e376484031617f78d2b58a6b1b9c7ef464f5a01b47e42ec3736322445e8e2240ca5e69e2c78b3239ecfab21649";
    private const string Sha512 = "164b7a7bfcf819e2e395fbe73b56e0a387bd64222e831fd610270cd7ea2505549758bf75c05a994a6d034f65f8f0e6fdcaeab1a34d4a6b4b636e070a38bce737";

    private const string Ok = "OK: - matches the signature (HMAC-SHA256)\n";
    private const string Mismatch = "MISMATCH: - does not match the signature (HMAC-SHA256)";

    private const string NotSet =
        "error: the environment variable named by --key-env is not set; pass the variable's name, such as --key-env WEBHOOK_SECRET, not the key itself.\n";

    // A key that is neither hex nor Base64, so it can be pushed through every failure path.
    private const string Secret = "Zq9 secret key! do not print";

    private static readonly Dictionary<string, string> s_environment = new()
    {
        ["DEVKIT_KEY"] = "Jefe",
        ["DEVKIT_EMPTY"] = string.Empty,
        ["DEVKIT_SECRET"] = Secret,
    };

    private static Task<CliResult> RunAsync(string? stdin, params string[] args) =>
        CliHarness.RunAsync(
            ["hash", "hmac", .. args], stdin is null ? null : Encoding.UTF8.GetBytes(stdin), environment: s_environment);

    [Theory]
    [InlineData(null, Sha256)]
    [InlineData("sha256", Sha256)]
    [InlineData("sha384", Sha384)]
    [InlineData("sha512", Sha512)]
    public async Task Computes_rfc4231_test_case_2_with_a_key_from_an_environment_variable(string? algorithm, string expected)
    {
        string[] args = algorithm is null ? ["--key-env", "DEVKIT_KEY"] : ["--key-env", "DEVKIT_KEY", "-a", algorithm];

        var result = await RunAsync(Data, args);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(expected + "\n");
        result.Stderr.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("sha256", Sha256)]
    [InlineData("sha512", Sha512)]
    public async Task Base64_prints_the_hmac_as_base64(string algorithm, string hex)
    {
        var result = await RunAsync(Data, "--key-env", "DEVKIT_KEY", "-a", algorithm, "--base64");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(Convert.ToBase64String(Convert.FromHexString(hex)) + "\n");
    }

    [Fact]
    public async Task Reads_the_input_from_a_file_or_from_standard_input_for_a_dash()
    {
        using var temp = new TempDirectory();
        var input = temp.Write("data.txt", Data);

        var fromFile = await RunAsync(null, input, "--key-env", "DEVKIT_KEY");
        var fromDash = await RunAsync(Data, "-", "--key-env", "DEVKIT_KEY");

        fromFile.Stdout.ShouldBe(Sha256 + "\n");
        fromDash.Stdout.ShouldBe(Sha256 + "\n");
    }

    [Fact]
    public async Task Reads_a_binary_key_file_as_raw_bytes()
    {
        // RFC 4231 test case 1: a 20-byte key of 0x0b, which is not text.
        using var temp = new TempDirectory();
        var key = temp.WriteBytes("key.bin", Enumerable.Repeat((byte)0x0b, 20).ToArray());
        var input = temp.Write("data.txt", "Hi There");

        var result = await RunAsync(null, input, "--key-file", key);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("b0344c61d8db38535ca8afceaf0bf12b881dc200c9833da726e9376c2e32cff7\n");
    }

    [Theory]
    [InlineData("Jefe")]
    [InlineData("Jefe\n")]
    [InlineData("Jefe\r\n")]
    public async Task Drops_one_trailing_line_break_from_the_key_file(string content)
    {
        using var temp = new TempDirectory();
        var key = temp.Write("key.txt", content);

        var result = await RunAsync(Data, "--key-file", key);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(Sha256 + "\n");
    }

    [Theory]
    [InlineData("Jefe\n", true)]
    [InlineData("Jefe\n\n", false)]
    public async Task No_trim_keeps_the_line_break_in_the_key(string content, bool noTrim)
    {
        using var temp = new TempDirectory();
        var key = temp.Write("key.txt", content);
        string[] args = noTrim ? ["--key-file", key, "--no-trim"] : ["--key-file", key];

        var result = await RunAsync(Data, args);

        // HMAC-SHA256 with the five-byte key "Jefe\n".
        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe("b224915cc413d6b0615f7cd4864d39f24feb907e7752b1fdaba1a3513d7e16ed\n");
    }

    [Theory]
    [InlineData("env", "utf8", "Jefe")]
    [InlineData("env", "hex", "4a656665")]
    [InlineData("env", "hex", "4A656665")]
    [InlineData("env", "base64", "SmVmZQ==")]
    [InlineData("env", "base64", "SmVmZQ")]
    [InlineData("file", "utf8", "Jefe\n")]
    [InlineData("file", "hex", "4a656665\n")]
    [InlineData("file", "hex", "  4A656665  \n")]
    [InlineData("file", "base64", "SmVmZQ==\r\n")]
    [InlineData("file", "base64", "SmVm\nZQ==\n")]
    public async Task Decodes_the_key_encoding_from_either_source(string source, string encoding, string content)
    {
        using var temp = new TempDirectory();
        string[] key = source == "env"
            ? ["--key-env", "DEVKIT_ENCODED"]
            : ["--key-file", temp.Write("key.txt", content)];

        var result = await CliHarness.RunAsync(
            ["hash", "hmac", .. key, "--key-encoding", encoding],
            Encoding.UTF8.GetBytes(Data),
            environment: new Dictionary<string, string> { ["DEVKIT_ENCODED"] = content });

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(Sha256 + "\n");
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_text_key_is_used_as_utf8()
    {
        var result = await CliHarness.RunAsync(
            ["hash", "hmac", "--key-env", "K"], Encoding.UTF8.GetBytes(Data), environment: new Dictionary<string, string> { ["K"] = "clé ☕" });

        result.Stdout.ShouldBe(Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes("clé ☕"), Encoding.UTF8.GetBytes(Data))) + "\n");
    }

    [Fact]
    public async Task Reads_the_key_from_standard_input_when_the_key_file_is_a_dash()
    {
        using var temp = new TempDirectory();
        var input = temp.Write("data.txt", Data);

        var result = await RunAsync("Jefe\n", input, "--key-file", "-");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(Sha256 + "\n");
    }

    [Theory]
    [InlineData]
    [InlineData("-")]
    public async Task Standard_input_cannot_hold_both_the_key_and_the_input(params string[] input)
    {
        var result = await RunAsync("Jefe\n", [.. input, "--key-file", "-"]);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe("error: standard input cannot hold both the key and the input; pass the input as a file.\n");
    }

    [Fact]
    public async Task Streams_large_input()
    {
        using var temp = new TempDirectory();
        var data = RandomNumberGenerator.GetBytes(3 * 1024 * 1024 + 5);
        var input = temp.WriteBytes("big.bin", data);

        var result = await RunAsync(null, input, "--key-env", "DEVKIT_KEY", "-a", "sha384");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(Convert.ToHexStringLower(HMACSHA384.HashData("Jefe"u8, data)) + "\n");
    }

    [Theory]
    [InlineData(Sha256)]
    [InlineData("5BDCC146BF60754E6A042426089575C75A003F089D2739839DEC58B964EC3843")]
    [InlineData("sha256=" + Sha256)]
    [InlineData("v0=" + Sha256)]
    [InlineData(Sha256Base64)]
    [InlineData("W9zBRr9gdU5qBCQmCJV1x1oAPwidJzmDnexYuWTsOEM")]
    [InlineData("sha256=" + Sha256Base64)]
    [InlineData(" sha256=" + Sha256 + "\n")]
    public async Task Verify_accepts_a_matching_signature_in_hex_or_base64(string signature)
    {
        var result = await RunAsync(Data, "--key-env", "DEVKIT_KEY", "--verify", signature);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(Ok);
        result.Stderr.ShouldBeEmpty();
    }

    [Fact]
    public async Task Verify_checks_a_github_webhook_delivery()
    {
        // The example from GitHub's "Validating webhook deliveries" documentation.
        using var temp = new TempDirectory();
        var payload = temp.Write("payload.json", "Hello, World!");
        var environment = new Dictionary<string, string> { ["WEBHOOK_SECRET"] = "It's a Secret to Everybody" };

        var result = await CliHarness.RunAsync(
            ["hash", "hmac", payload, "--key-env", "WEBHOOK_SECRET", "--verify", "sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17"],
            stdin: null,
            environment: environment);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe($"OK: {payload} matches the signature (HMAC-SHA256)\n");
    }

    [Theory]
    [InlineData("sha384", "sha384=" + Sha384, "HMAC-SHA384")]
    [InlineData("sha512", Sha512, "HMAC-SHA512")]
    public async Task Verify_uses_the_chosen_algorithm(string algorithm, string signature, string display)
    {
        var result = await RunAsync(Data, "--key-env", "DEVKIT_KEY", "-a", algorithm, "--verify", signature);

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe($"OK: - matches the signature ({display})\n");
    }

    [Fact]
    public async Task Verify_reports_a_mismatch_with_exit_code_1_without_revealing_the_right_hmac()
    {
        const string tampered = "what do ya want for nothing!";

        var result = await RunAsync(tampered, "--key-env", "DEVKIT_KEY", "--verify", "sha256=" + Sha256);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(Mismatch + "\n");
        var right = HMACSHA256.HashData("Jefe"u8, Encoding.UTF8.GetBytes(tampered));
        result.Stderr.ShouldNotContain(Convert.ToHexStringLower(right), Case.Insensitive);
        result.Stderr.ShouldNotContain(Convert.ToBase64String(right));
    }

    [Theory]
    [InlineData("sha384", Sha384, "HMAC-SHA384")]
    [InlineData("sha512", Sha512, "HMAC-SHA512")]
    public async Task Verify_reports_a_mismatch_with_the_chosen_algorithm(string algorithm, string signature, string display)
    {
        var result = await RunAsync(Data + "!", "--key-env", "DEVKIT_KEY", "-a", algorithm, "--verify", signature);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe($"MISMATCH: - does not match the signature ({display})\n");
    }

    [Fact]
    public async Task Verify_reports_a_mismatch_for_a_different_key()
    {
        var result = await CliHarness.RunAsync(
            ["hash", "hmac", "--key-env", "K", "--verify", Sha256],
            Encoding.UTF8.GetBytes(Data),
            environment: new Dictionary<string, string> { ["K"] = "jefe" });

        result.ExitCode.ShouldBe(1);
        result.Stderr.ShouldBe(Mismatch + "\n");
    }

    [Theory]
    [InlineData("", "the signature is not hex or Base64")] // --verify "$HEADER" when the delivery had no signature header
    [InlineData("not a signature", "the signature is not hex or Base64")]
    [InlineData("sha256=", "the signature is not hex or Base64")]
    [InlineData("sha512=" + Sha256, "the signature's 'sha512=' prefix does not match HMAC-SHA256")]
    [InlineData("sha1=aaf4c61ddcc5e8a2dabede0f3b482cd9aea9434d", "the signature's 'sha1=' prefix does not match HMAC-SHA256")]
    [InlineData(Sha512, "the signature is 64 bytes long, but an HMAC-SHA256 is 32 bytes")]
    [InlineData("5bdcc146", "the signature is 4 bytes long, but an HMAC-SHA256 is 32 bytes")]
    public async Task Verify_explains_a_signature_that_can_never_match(string signature, string problem)
    {
        var result = await RunAsync(Data, "--key-env", "DEVKIT_KEY", "--verify", signature);

        result.ExitCode.ShouldBe(1);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe($"{Mismatch}: {problem}\n");
    }

    [Theory]
    [InlineData(new string[] { }, "no key: pass --key-env <variable> or --key-file <file> (the key itself is never an argument).")]
    [InlineData(new[] { "--key-env", "DEVKIT_KEY", "--key-file", "key.txt" }, "use either --key-env or --key-file, not both.")]
    [InlineData(new[] { "--key-env", "DEVKIT_KEY", "--no-trim" }, "--no-trim applies only to --key-file.")]
    [InlineData(new[] { "--key-env", "DEVKIT_KEY", "--base64", "--verify", Sha256 }, "--base64 only changes how the HMAC is printed; it cannot be combined with --verify.")]
    [InlineData(new[] { "--key-env", "" }, "--key-env needs the name of an environment variable.")]
    [InlineData(new[] { "--key-env", " " }, "--key-env needs the name of an environment variable.")]
    [InlineData(new[] { "--key-env", "DEVKIT_EMPTY" }, "the environment variable named by --key-env is empty.")]
    [InlineData(new[] { "--key-env", "DEVKIT_SECRET", "--key-encoding", "hex" }, "the environment variable named by --key-env is not valid hex (--key-encoding hex).")]
    [InlineData(new[] { "--key-env", "DEVKIT_SECRET", "--key-encoding", "base64" }, "the environment variable named by --key-env is not valid Base64 (--key-encoding base64).")]
    public async Task Key_problems_are_usage_errors(string[] args, string error)
    {
        var result = await RunAsync(Data, args);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe($"error: {error}\n");
    }

    [Theory]
    [InlineData("--key", Secret)]
    [InlineData("--key=" + Secret)]
    [InlineData("--key:" + Secret)]
    [InlineData("--key-env", "DEVKIT_KEY", "--key", Secret)]
    public async Task A_key_given_as_an_argument_is_refused_without_repeating_it(params string[] args)
    {
        var result = await RunAsync(Data, args);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldBe(
            "error: the key cannot be an argument, where shell history and process lists would keep it; use --key-env <variable> or --key-file <file>.\n");
    }

    [Fact]
    public async Task The_key_option_is_not_offered_in_help()
    {
        var result = await CliHarness.RunAsync("hash", "hmac", "--help");

        result.Stdout.ShouldContain("--key-env <variable>");
        result.Stdout.ShouldNotContain("--key <");
    }

    [Fact]
    public async Task An_unset_variable_is_a_usage_error_that_does_not_repeat_its_name()
    {
        var result = await RunAsync(Data, "--key-env", "DEVKIT_MISSING");

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe(NotSet);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task An_empty_key_file_is_a_usage_error(string content)
    {
        using var temp = new TempDirectory();
        var key = temp.Write("key.txt", content);

        var result = await RunAsync(Data, "--key-file", key);

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe("error: the key file is empty.\n");
    }

    [Fact]
    public async Task A_key_file_of_only_a_line_break_is_a_key_with_no_trim()
    {
        using var temp = new TempDirectory();
        var key = temp.Write("key.txt", "\n");

        var result = await RunAsync(Data, "--key-file", key, "--no-trim");

        result.ExitCode.ShouldBe(0);
        result.Stdout.ShouldBe(Convert.ToHexStringLower(HMACSHA256.HashData("\n"u8, Encoding.UTF8.GetBytes(Data))) + "\n");
    }

    [Fact]
    public async Task Key_files_up_to_64_KiB_are_read_and_larger_ones_refused()
    {
        using var temp = new TempDirectory();
        var largest = RandomNumberGenerator.GetBytes(Commands.HmacCommand.MaxKeyFileBytes);
        var fits = temp.WriteBytes("fits.bin", largest);
        var tooBig = temp.WriteBytes("big.bin", [.. largest, 0x42]);

        var accepted = await RunAsync(Data, "--key-file", fits, "--no-trim");
        var refused = await RunAsync(Data, "--key-file", tooBig);

        accepted.ExitCode.ShouldBe(0);
        accepted.Stdout.ShouldBe(Convert.ToHexStringLower(HMACSHA256.HashData(largest, Encoding.UTF8.GetBytes(Data))) + "\n");
        refused.ExitCode.ShouldBe(2);
        refused.Stderr.ShouldBe("error: the key file is larger than 64 KiB; is it the right file?\n");
    }

    [Theory]
    [InlineData(new[] { "--key-env", "DEVKIT_KEY", "-a", "md5" }, "Argument 'md5' not recognized.")]
    [InlineData(new[] { "--key-env", "DEVKIT_KEY", "--key-encoding", "latin1" }, "Argument 'latin1' not recognized.")]
    [InlineData(new[] { "--key-env", "DEVKIT_KEY", "--verify" }, "Required argument missing for option: '--verify'.")]
    [InlineData(new[] { "--key-env" }, "Required argument missing for option: '--key-env'.")]
    [InlineData(new[] { "--key-env", "DEVKIT_KEY", "--key" }, "Required argument missing for option: '--key'.")]
    public async Task Bad_options_are_usage_errors(string[] args, string error)
    {
        var result = await RunAsync(Data, args);

        result.ExitCode.ShouldBe(2);
        result.Stdout.ShouldBeEmpty();
        result.Stderr.ShouldContain(error);
        result.Stderr.ShouldEndWith("Run 'devkit hash hmac --help' for usage.\n");
    }

    [Fact]
    public async Task No_input_at_a_terminal_is_a_usage_error()
    {
        var result = await CliHarness.RunAsync(["hash", "hmac", "--key-env", "DEVKIT_KEY"], stdin: null, environment: s_environment);

        result.ExitCode.ShouldBe(2);
        result.Stderr.ShouldBe("error: no input: pass a file path, or pipe data to standard input ('-' reads it explicitly)\n");
    }

    [Fact]
    public async Task Missing_files_are_io_errors()
    {
        using var temp = new TempDirectory();
        var missing = temp.PathOf("missing.txt");
        var key = temp.Write("key.txt", "Jefe");

        var noKey = await RunAsync(Data, "--key-file", missing);
        var noInput = await RunAsync(null, missing, "--key-file", key);
        var keyIsDirectory = await RunAsync(Data, "--key-file", temp.Root);

        noKey.ExitCode.ShouldBe(3);
        noKey.Stderr.ShouldStartWith("error: ");
        noKey.Stderr.ShouldContain("missing.txt");
        noInput.ExitCode.ShouldBe(3);
        noInput.Stderr.ShouldContain("missing.txt");
        keyIsDirectory.ExitCode.ShouldBe(3);
        keyIsDirectory.Stderr.ShouldStartWith("error: ");
    }

    [Theory]
    [InlineData("invalid hex in a variable")]
    [InlineData("invalid Base64 in a variable")]
    [InlineData("invalid hex in a file")]
    [InlineData("the key passed to --key")]
    [InlineData("the key passed to --key-env by mistake")]
    [InlineData("the key passed to --key-env by mistake, while verifying")]
    [InlineData("a mismatch")]
    [InlineData("a malformed signature")]
    [InlineData("a wrong-length signature")]
    [InlineData("a missing input file")]
    [InlineData("an oversized key file")]
    [InlineData("an invalid algorithm")]
    public async Task The_key_never_appears_in_any_output(string scenario)
    {
        using var temp = new TempDirectory();
        var keyFile = temp.Write("key.txt", Secret + "\n");
        string[] args = scenario switch
        {
            "invalid hex in a variable" => ["--key-env", "DEVKIT_SECRET", "--key-encoding", "hex"],
            "invalid Base64 in a variable" => ["--key-env", "DEVKIT_SECRET", "--key-encoding", "base64"],
            "invalid hex in a file" => ["--key-file", keyFile, "--key-encoding", "hex"],
            "the key passed to --key" => ["--key", Secret, "--key-env", "DEVKIT_KEY"],
            "the key passed to --key-env by mistake" => ["--key-env", Secret],
            "the key passed to --key-env by mistake, while verifying" => ["--key-env", Secret, "--verify", Sha256],
            "a mismatch" => ["--key-env", "DEVKIT_SECRET", "--verify", Sha256],
            "a malformed signature" => ["--key-file", keyFile, "--verify", "sha256=???"],
            "a wrong-length signature" => ["--key-env", "DEVKIT_SECRET", "--verify", "abcd"],
            "a missing input file" => [temp.PathOf("missing.txt"), "--key-file", keyFile],
            "an oversized key file" => ["--key-file", temp.Write("big.txt", string.Concat(Enumerable.Repeat(Secret, 3000)))],
            "an invalid algorithm" => ["--key-env", "DEVKIT_SECRET", "-a", "sha1"],
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        var result = await RunAsync(Data, args);

        result.ExitCode.ShouldNotBe(0);
        result.Stderr.ShouldNotBeEmpty();
        var output = result.Stdout + result.Stderr;
        var bytes = Encoding.UTF8.GetBytes(Secret);
        output.ShouldNotContain(Secret);
        output.ShouldNotContain("secret key!");
        output.ShouldNotContain(Convert.ToHexStringLower(bytes), Case.Insensitive);
        output.ShouldNotContain(Convert.ToBase64String(bytes));
    }
}
