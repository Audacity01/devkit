using System.Text;

namespace DevKit.Core.Tests;

internal static class TestStreams
{
    public static MemoryStream FromText(string text) => new(Encoding.UTF8.GetBytes(text));

    public static string ToText(MemoryStream stream) => Encoding.UTF8.GetString(stream.ToArray());

    public static CancellationToken Ct => TestContext.Current.CancellationToken;
}
