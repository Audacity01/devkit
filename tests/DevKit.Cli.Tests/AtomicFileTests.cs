using System.Runtime.Versioning;

namespace DevKit.Cli.Tests;

public sealed class AtomicFileTests
{
    [Fact]
    public async Task A_cancelled_write_keeps_the_original_and_leaves_no_temporary_file()
    {
        using var temp = new TempDirectory();
        var file = temp.Write("data.txt", "original");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => AtomicFile.WriteAllBytesAsync(file, "replacement"u8.ToArray(), cancelled.Token));

        temp.Read("data.txt").ShouldBe("original");
        Directory.GetFiles(temp.Root).ShouldBe([file]);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task The_temporary_file_is_never_more_readable_than_the_file_it_replaces()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        using var temp = new TempDirectory();
        var file = temp.Write("secrets.json", "{}");
        const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(file, OwnerOnly);
        var tempPath = AtomicFile.CreateTempPath(file);

        // Before the content is written, so not even the moment before the rename exposes it to other users.
        await using (AtomicFile.CreateTempFile(file, tempPath, bufferSize: 4096))
        {
            File.GetUnixFileMode(tempPath).ShouldBe(OwnerOnly);
        }

        File.Delete(tempPath);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task A_write_keeps_an_owner_only_mode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes do not exist on Windows.");
        using var temp = new TempDirectory();
        var file = temp.Write("secrets.json", "{}");
        const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(file, OwnerOnly);

        await AtomicFile.WriteAllBytesAsync(file, "{\"a\": 1}"u8.ToArray(), TestContext.Current.CancellationToken);

        temp.Read("secrets.json").ShouldBe("{\"a\": 1}");
        File.GetUnixFileMode(file).ShouldBe(OwnerOnly);
        Directory.GetFiles(temp.Root).ShouldBe([file]);
    }
}
