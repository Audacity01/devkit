using System.Text;

namespace DevKit.Core.Tests.Json;

/// <summary>
/// Hand-written configuration files for the differential tests: comments, trailing commas, byte-order marks and other
/// encodings, duplicate keys, and the values and structures around them. Each is a file's exact bytes.
/// </summary>
internal static class JsoncEdgeCases
{
    private static readonly string s_lineSeparator = ((char)0x2028).ToString();
    private static readonly string s_paragraphSeparator = ((char)0x2029).ToString();

    /// <summary>Gets the files that .NET and DevKit.Core must read alike, by name.</summary>
    public static IReadOnlyDictionary<string, byte[]> Agreeing { get; } = new Dictionary<string, byte[]>
    {
        // Comments
        ["line comment at the end of the file"] = Utf8("""{"a": 1} // end"""),
        ["line comment at the end of the file, then CRLF"] = Utf8("{\"a\": 1}\r\n// end\r\n"),
        ["block comment at the end of the file"] = Utf8("""{"a": 1} /* end */"""),
        ["unterminated block comment at the end of the file"] = Utf8("""{"a": 1} /* end"""),
        ["comments before and after the root"] = Utf8("// head\n/* more */ {\"a\": 1} // tail\n"),
        ["only a line comment"] = Utf8("// nothing else"),
        ["only a block comment"] = Utf8("/* nothing else */"),
        ["only whitespace"] = Utf8(" \r\n\t "),
        ["empty file"] = [],
        ["comment after a colon"] = Utf8("""{"a": /* c */ 1}"""),
        ["comment between a name and its colon"] = Utf8("""{"a" /* c */ : 1}"""),
        ["nested block comments"] = Utf8("""{"a": 1 /* outer /* inner */ outer again */}"""),
        ["line comment marker inside a block comment"] = Utf8("""{"a": /* // not a line comment */ 1}"""),
        ["block comment opener inside a line comment"] = Utf8("{\"a\": 1 // /* not a block comment\n}"),
        ["comment markers inside strings"] = Utf8("""{"url": "https://example.com//path", "glob": "/* */", "//": "/*", "/*": "*/"}"""),
        ["a slash that starts no comment"] = Utf8("""{"a": 1 / 2}"""),
        ["star slash outside a comment"] = Utf8("""{"a": 1 */}"""),
        ["line comment ended by CR alone"] = Utf8("{\"a\": 1 // c\r}"),
        ["line comment ended by CRLF"] = Utf8("{\"a\": 1 // c\r\n}"),
        ["line separator in a line comment"] = Utf8("{\"a\": 1 // c" + s_lineSeparator + " d\n}"),
        ["paragraph separator in a line comment"] = Utf8("{\"a\": 1 // c" + s_paragraphSeparator + " d\n}"),
        ["line separator in a block comment"] = Utf8("{\"a\": 1 /* c" + s_lineSeparator + " d */}"),
        ["non-ASCII text in comments"] = Utf8("{\"a\": 1 // café ☕ 日本\n/* Zoë */}"),
        ["empty comments"] = Utf8("{\"a\": /**/ 1 //\n}"),
        ["a hash comment"] = Utf8("{\"a\": 1 # not a comment\n}"),
        ["comments around array items and commas"] = Utf8("{\"a\": [1 /* a */, /* b */ 2 // c\n, 3]}"),
        ["comment between items without a comma"] = Utf8("""{"a": [1 /* c */ 2]}"""),
        ["block comment over several lines"] = Utf8("{\n/*\nThe following settings\nneed to be configured.\n*/\n  \"a\": 1\n}"),
        ["CRLF document with comments"] = Utf8("{\r\n  // c\r\n  \"a\": [\r\n    1, // one\r\n    2,\r\n  ],\r\n}\r\n"),

        // Trailing commas
        ["trailing comma in an object"] = Utf8("""{"a": 1,}"""),
        ["trailing comma in an array"] = Utf8("""{"a": [1, 2,]}"""),
        ["trailing commas at every level"] = Utf8("""{"a": {"b": [1, {"c": 2,},],},}"""),
        ["two trailing commas in an array"] = Utf8("""{"a": [1,,]}"""),
        ["two trailing commas in an object"] = Utf8("""{"a": 1,,}"""),
        ["only a comma in an array"] = Utf8("""{"a": [,]}"""),
        ["only a comma in an object"] = Utf8("{,}"),
        ["leading comma in an array"] = Utf8("""{"a": [,1]}"""),
        ["comma after the root"] = Utf8("""{"a": 1},"""),
        ["trailing comma before a comment"] = Utf8("{\"a\": 1, // c\n}"),
        ["trailing comma after a comment"] = Utf8("""{"a": 1 /* c */,}"""),
        ["trailing comma after an empty array"] = Utf8("""{"a": [],}"""),

        // Byte-order marks and encodings
        ["UTF-8 byte-order mark"] = [0xEF, 0xBB, 0xBF, .. Utf8("""{"a": "é"}""")],
        ["UTF-8 byte-order mark, then a comment"] = [0xEF, 0xBB, 0xBF, .. Utf8("// c\n{}")],
        ["only a UTF-8 byte-order mark"] = [0xEF, 0xBB, 0xBF],
        ["two UTF-8 byte-order marks"] = [0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF, .. Utf8("{}")],
        ["byte-order mark inside a string"] = [.. Utf8("{\"a\": \""), 0xEF, 0xBB, 0xBF, .. Utf8("\"}")],
        ["UTF-16 little-endian with a byte-order mark"] = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Sample)],
        ["UTF-16 big-endian with a byte-order mark"] = [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(Sample)],
        ["UTF-32 little-endian with a byte-order mark"] = [0xFF, 0xFE, 0x00, 0x00, .. Encoding.UTF32.GetBytes(Sample)],
        ["UTF-32 big-endian with a byte-order mark"] = [0x00, 0x00, 0xFE, 0xFF, .. new UTF32Encoding(bigEndian: true, byteOrderMark: false).GetBytes(Sample)],
        ["UTF-16 without a byte-order mark"] = Encoding.Unicode.GetBytes("""{"a": 1}"""),
        ["only a UTF-16 byte-order mark"] = [0xFF, 0xFE],
        ["only a UTF-32 byte-order mark"] = [0x00, 0x00, 0xFE, 0xFF],
        ["one byte"] = [(byte)'{'],

        // Duplicate keys
        ["same key twice"] = Utf8("""{"a": 1, "a": 2}"""),
        ["keys that differ in case"] = Utf8("""{"a": 1, "A": 2}"""),
        ["nested keys that differ in case"] = Utf8("""{"Logging": {"LogLevel": {"Default": "Information"}}, "logging": {"loglevel": {"default": "Debug"}}}"""),
        ["objects that merge without a duplicate"] = Utf8("""{"a": {"b": 1}, "A": {"c": 2}}"""),
        ["empty object, then a value"] = Utf8("""{"a": {}, "a": 1}"""),
        ["value, then an empty object"] = Utf8("""{"a": 1, "a": {}}"""),
        ["empty array, then a value"] = Utf8("""{"a": [], "a": 1}"""),
        ["value, then an empty array"] = Utf8("""{"a": 1, "a": []}"""),
        ["value, then an object with members"] = Utf8("""{"a": 1, "a": {"b": 2}}"""),
        ["object with members, then a value"] = Utf8("""{"a": {"b": 2}, "a": 1}"""),
        ["empty object twice"] = Utf8("""{"a": {}, "a": {}}"""),
        ["empty array twice"] = Utf8("""{"a": [], "a": []}"""),
        ["empty object, then an empty array"] = Utf8("""{"a": {}, "a": []}"""),
        ["null twice"] = Utf8("""{"a": null, "a": null}"""),
        ["null, then a value"] = Utf8("""{"a": null, "a": 1}"""),
        ["a name with a colon, then the same key nested"] = Utf8("""{"a:b": 1, "a": {"b": 2}}"""),
        ["a nested key, then a name with a colon"] = Utf8("""{"a": {"b": 1}, "a:b": 2}"""),
        ["array item, then an object member named like its index"] = Utf8("""{"a": [1], "a": {"0": 2}}"""),
        ["array item, then a name with a colon and its index"] = Utf8("""{"a": [1], "A:0": 2}"""),
        ["arrays under the same key"] = Utf8("""{"a": [1, 2], "a": [3]}"""),
        ["keys with accents that differ in case"] = Utf8("""{"é": 1, "É": 2}"""),
        ["sigma and final sigma"] = Utf8("""{"σ": 1, "ς": 2}"""),
        ["sharp s and SS"] = Utf8("""{"ß": 1, "SS": 2}"""),
        ["dotless and dotted i"] = Utf8("""{"i": 1, "İ": 2, "ı": 3}"""),
        ["title-case digraph"] = Utf8("""{"ǅ": 1, "Ǆ": 2}"""),
        ["Deseret letters outside the BMP"] = Utf8("""{"𐐨": 1, "𐐀": 2}"""),
        ["Kelvin sign and k"] = Utf8("{\"k\": 1, \"" + (char)0x212A + "\": 2}"),
        ["a name written with an escape"] = Utf8("{\"a\\u0062\": 1, \"ab\": 2}"),
        ["empty names"] = Utf8("""{"": 1, "": 2}"""),
        ["empty nested name and a trailing colon"] = Utf8("""{"a": {"": 1}, "a:": 2}"""),
        ["duplicate inside an array of objects"] = Utf8("""{"a": [{"b": 1, "B": 2}]}"""),
        ["three spellings of one key"] = Utf8("""{"a": 1, "A": 2, "a": 3}"""),
        ["duplicate, then an unpaired surrogate"] = Utf8("""{"a": 1, "a": "\ud800"}"""),
        ["duplicate around comments and trailing commas"] = Utf8("{\n  \"a\": 1, // first\n  /* again */ \"A\": 2,\n}"),
        ["duplicate deep in a document"] = Utf8("""{"x": {"y": [{"z": {"w": 1}}, {"z": {"w": 2, "W": 3}}]}}"""),

        // Values and structure
        ["every kind of value"] = Utf8("""{"s": "text", "n": 42, "t": true, "f": false, "z": null, "o": {}, "e": [], "x": [[], {}]}"""),
        ["numbers stay as written"] = Utf8("""{"a": 1.50, "b": -0, "c": 1E+2, "d": 1e400, "e": 0.0000001, "f": -12345678901234567890}"""),
        ["escapes in strings"] = Utf8("{\"a\": \"tab\\tnew\\nquote\\\"slash\\/back\\\\\", \"b\": \"\\u00e9 \\ud83d\\ude00 \\u0000\"}"),
        ["non-ASCII text"] = Utf8("""{"café": "Zoë", "日本": "☕", "emoji": "😀"}"""),
        ["unpaired high surrogate in a value"] = Utf8("""{"a": "\ud800"}"""),
        ["unpaired low surrogate in a value"] = Utf8("""{"a": "x\udc00"}"""),
        ["unpaired surrogate in a name"] = Utf8("""{"\ud800": 1}"""),
        ["unpaired surrogate in an array item"] = Utf8("""{"a": ["ok", "\udfff"]}"""),
        ["raw control character in a string"] = Utf8("{\"a\": \"tab\there\"}"),
        ["root array"] = Utf8("[1, 2]"),
        ["root string"] = Utf8("\"text\""),
        ["root number"] = Utf8("42"),
        ["root true"] = Utf8("true"),
        ["root null"] = Utf8("null"),
        ["two root values"] = Utf8("""{"a": 1} {"b": 2}"""),
        ["empty root object"] = Utf8("{}"),
        ["empty object and array inside arrays"] = Utf8("""{"a": [[]], "b": [{}], "c": [[], {}, []]}"""),
        ["64 levels deep"] = Utf8(Nest(64)),
        ["65 levels deep"] = Utf8(Nest(65)),
        ["truncated document"] = Utf8("""{"a": [1, 2,"""),
        ["unquoted name"] = Utf8("{a: 1}"),
        ["single-quoted string"] = Utf8("{'a': 1}"),
        ["NaN"] = Utf8("""{"a": NaN}"""),
        ["leading zero"] = Utf8("""{"a": 01}"""),
        ["hexadecimal number"] = Utf8("""{"a": 0x10}"""),
        ["plus sign"] = Utf8("""{"a": +1}"""),
        ["misspelt literal"] = Utf8("""{"a": tru}"""),
        ["form feed as whitespace"] = Utf8("{\"a\":\f1}"),
        ["no-break space as whitespace"] = Utf8("{\"a\":" + (char)0xA0 + "1}"),
        ["long key and value"] = Utf8($$"""{"{{new string('k', 5000)}}": "{{new string('v', 100_000)}}"}"""),
        ["names with colons, spaces and dots"] = Utf8("""{"Serilog": {"WriteTo": [{"Name": "Console", "Args": {"outputTemplate": "{Timestamp:HH:mm:ss} {Message}"}}]}, "a b": {"c.d": 1}, "ConnectionStrings:Default": "x"}"""),
    };

    /// <summary>
    /// Gets files that DevKit.Core reads differently from .NET on purpose: bytes that are not valid text in their
    /// encoding, which .NET reads as U+FFFD replacement characters and DevKit.Core reports.
    /// </summary>
    public static IReadOnlyDictionary<string, byte[]> Differing { get; } = new Dictionary<string, byte[]>
    {
        ["Windows-1252 text in a string"] = [.. Utf8("""{"city": "M"""), 0xFC, .. Utf8("""nchen"}""")],
        ["Windows-1252 text in a comment"] = [.. Utf8("{\"a\": 1} // M"), 0xFC, .. Utf8("nchen\n")],
        ["UTF-16 with an unpaired surrogate"] = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("{\"a\": \""), 0x00, 0xD8, .. Encoding.Unicode.GetBytes("\"}")],
        ["UTF-32 with a value beyond U+10FFFF"] = [0xFF, 0xFE, 0x00, 0x00, .. Encoding.UTF32.GetBytes("{\"a\": \""), 0x00, 0x00, 0x11, 0x00, .. Encoding.UTF32.GetBytes("\"}")],
        // FF FE 00 00 is a UTF-32 byte-order mark (as StreamReader decides), so this UTF-16 text is not valid UTF-32.
        ["UTF-16 little-endian byte-order mark, then a NUL character"] = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("\0{}")],
    };

    /// <summary>Gets the names of <see cref="Agreeing"/>, for a theory.</summary>
    public static TheoryData<string> AgreeingNames() => [.. Agreeing.Keys];

    /// <summary>Gets the names of <see cref="Differing"/>, for a theory.</summary>
    public static TheoryData<string> DifferingNames() => [.. Differing.Keys];

    // A document with comments, non-ASCII text and a character outside the BMP, for the other encodings.
    private static string Sample => "{\"a\": \"é\", \"b\": [\"😀\",], // c\n}";

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static string Nest(int depth) =>
        string.Concat(Enumerable.Repeat("{\"a\":", depth)) + "1" + new string('}', depth);
}
