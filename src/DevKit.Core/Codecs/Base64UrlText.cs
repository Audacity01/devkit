using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;

namespace DevKit.Core.Codecs;

/// <summary>
/// Decodes short base64url text (RFC 4648 section 5), such as the parts of a JWT, held in memory. The trailing
/// <c>=</c> padding is optional, but when present it must complete the last group of four characters. Unlike
/// <see cref="Base64Codec"/>, whitespace is not skipped, and the standard alphabet's <c>+</c> and <c>/</c> are
/// rejected.
/// </summary>
internal static class Base64UrlText
{
    private static readonly SearchValues<char> s_alphabet =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_=");

    /// <summary>Decodes <paramref name="text"/>, or returns <see langword="false"/> if it is not valid base64url.</summary>
    public static bool TryDecode(ReadOnlySpan<char> text, [NotNullWhen(true)] out byte[]? bytes)
    {
        bytes = null;

        // System.Buffers.Text.Base64Url skips whitespace, which a JWT part must not contain.
        if (text.ContainsAnyExcept(s_alphabet))
        {
            return false;
        }

        // Padding is optional, but padding that is there must complete the last group of four characters: "Zg==" or
        // "Zg", not "Zg=", which Base64Url would accept.
        if (text.Contains('=') && text.Length % 4 != 0)
        {
            return false;
        }

        var buffer = new byte[Base64Url.GetMaxDecodedLength(text.Length)];
        if (Base64Url.DecodeFromChars(text, buffer, out _, out var written) != OperationStatus.Done)
        {
            return false;
        }

        bytes = buffer.AsSpan(0, written).ToArray();
        return true;
    }
}
