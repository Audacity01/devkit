using System.Text;

namespace DevKit.Core.Tests;

internal static class TestStreams
{
    public static MemoryStream FromText(string text) => new(Encoding.UTF8.GetBytes(text));

    public static string ToText(MemoryStream stream) => Encoding.UTF8.GetString(stream.ToArray());

    public static CancellationToken Ct => TestContext.Current.CancellationToken;
}

/// <summary>A readable stream that returns at most <paramref name="maxRead"/> bytes per read, like a slow pipe.</summary>
internal sealed class TrickleStream(byte[] bytes, int maxRead) : MemoryStream(bytes)
{
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        base.ReadAsync(buffer[..Math.Min(buffer.Length, maxRead)], cancellationToken);
}
