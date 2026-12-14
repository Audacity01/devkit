namespace DevKit.Core.Codecs;

/// <summary>The Base64 encodings defined by RFC 4648.</summary>
public enum Base64Variant
{
    /// <summary>Base64 (RFC 4648 section 4): <c>+</c> and <c>/</c> as the last two characters, padded with <c>=</c>.</summary>
    Standard,

    /// <summary>
    /// base64url (RFC 4648 section 5), the URL- and filename-safe alphabet: <c>-</c> and <c>_</c> instead of
    /// <c>+</c> and <c>/</c>. It is encoded without padding and decoded with or without it.
    /// </summary>
    Url,
}
