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
}
