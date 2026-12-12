using System.Reflection;

namespace DevKit.Cli.Tests;

/// <summary>
/// Approved-file snapshots: the expected text lives in <c>Snapshots/&lt;name&gt;.verified.txt</c>. On a mismatch the
/// actual text is written next to it as <c>.received.txt</c> (git-ignored) so the two can be diffed. Run the tests
/// with <c>DEVKIT_UPDATE_SNAPSHOTS=1</c> to accept new output.
/// </summary>
internal static class Snapshot
{
    private static readonly string s_directory = typeof(Snapshot).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "SnapshotDirectory").Value!;

    /// <summary>Gets the names of the approved snapshots, without the <c>.verified.txt</c> suffix.</summary>
    public static IEnumerable<string> VerifiedNames() =>
        Directory.EnumerateFiles(s_directory, "*.verified.txt").Select(path => Path.GetFileName(path)[..^".verified.txt".Length]);

    public static void Match(string name, string actual)
    {
        // Compare without trailing spaces (help wrapping leaves some) and with exactly one final newline.
        actual = string.Join('\n', actual.ReplaceLineEndings("\n").Split('\n').Select(line => line.TrimEnd())).TrimEnd('\n') + "\n";
        var verifiedPath = Path.Combine(s_directory, $"{name}.verified.txt");
        var receivedPath = Path.Combine(s_directory, $"{name}.received.txt");

        if (Environment.GetEnvironmentVariable("DEVKIT_UPDATE_SNAPSHOTS") == "1")
        {
            Directory.CreateDirectory(s_directory);
            File.WriteAllText(verifiedPath, actual);
            File.Delete(receivedPath);
            return;
        }

        var expected = File.Exists(verifiedPath) ? File.ReadAllText(verifiedPath).ReplaceLineEndings("\n") : null;
        if (expected == actual)
        {
            File.Delete(receivedPath);
            return;
        }

        Directory.CreateDirectory(s_directory);
        File.WriteAllText(receivedPath, actual);
        Assert.Fail(expected is null
            ? $"No snapshot {verifiedPath}; the output was written to {receivedPath}. Review it, then rename it or run with DEVKIT_UPDATE_SNAPSHOTS=1."
            : $"Output differs from {verifiedPath}; see {receivedPath}. If the change is intended, run with DEVKIT_UPDATE_SNAPSHOTS=1.");
    }
}
