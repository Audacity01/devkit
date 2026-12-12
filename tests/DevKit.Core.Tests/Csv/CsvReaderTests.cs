using DevKit.Core.Csv;

namespace DevKit.Core.Tests.Csv;

public sealed class CsvReaderTests
{
    public static TheoryData<string, string[][]> Rfc4180Cases => new()
    {
        { "a,b,c", [["a", "b", "c"]] },
        { "a,b\r\nc,d\r\n", [["a", "b"], ["c", "d"]] },
        { "a,b\nc,d\n", [["a", "b"], ["c", "d"]] },
        { "a,b\rc,d", [["a", "b"], ["c", "d"]] },
        { "\"a,b\",c", [["a,b", "c"]] },
        { "\"say \"\"hi\"\"\",x", [["say \"hi\"", "x"]] },
        { "\"line1\nline2\",x\ny,z", [["line1\nline2", "x"], ["y", "z"]] },
        { "\"crlf\r\ninside\",x", [["crlf\r\ninside", "x"]] },
        { " padded , b ", [[" padded ", " b "]] },
        { "a,,c,", [["a", "", "c", ""]] },
        { "\"\",\"\"", [["", ""]] },
        { "a\n\n\nb\n", [["a"], ["b"]] },
        { "ab\"c,d", [["ab\"c", "d"]] },
        { "naïve,日本語,emoji 🎉", [["naïve", "日本語", "emoji 🎉"]] },
        { "", [] },
        { "\n\r\n", [] },
    };

    [Theory]
    [MemberData(nameof(Rfc4180Cases))]
    public void Reads_rfc4180_records(string csv, string[][] expected)
    {
        var records = new CsvReader(new StringReader(csv)).ReadRecords(TestContext.Current.CancellationToken).ToArray();

        records.ShouldBe(expected);
    }

    [Fact]
    public void Supports_other_delimiters()
    {
        var records = new CsvReader(new StringReader("a;\"b;c\td\""), ';').ReadRecords(TestContext.Current.CancellationToken).ToArray();

        records.ShouldBe([["a", "b;c\td"]]);
    }

    [Fact]
    public void Reports_the_line_each_record_starts_on()
    {
        var reader = new CsvReader(new StringReader("h1,h2\n\"multi\nline\",x\n\nlast,row\n"));
        var lines = new List<long>();
        while (reader.TryReadRecord(out _))
        {
            lines.Add(reader.RecordLine);
        }

        lines.ShouldBe([1L, 2L, 5L]);
    }

    [Fact]
    public void Reads_fields_longer_than_the_internal_buffer()
    {
        var big = new string('x', 40_000);

        var records = new CsvReader(new StringReader($"\"{big}\",{big}\n")).ReadRecords(TestContext.Current.CancellationToken).ToArray();

        records.ShouldHaveSingleItem().ShouldBe([big, big]);
    }

    [Fact]
    public void Throws_on_an_unterminated_quote()
    {
        var reader = new CsvReader(new StringReader("a,b\n\"open,c\nd"));
        reader.TryReadRecord(out _).ShouldBeTrue();

        var ex = Should.Throw<CsvFormatException>(() => reader.TryReadRecord(out _));

        ex.Line.ShouldBe(2);
        ex.Message.ShouldContain("never closed");
    }

    [Fact]
    public void Throws_on_text_after_a_closing_quote()
    {
        var ex = Should.Throw<CsvFormatException>(() => new CsvReader(new StringReader("\"a\"b,c")).ReadRecords(TestContext.Current.CancellationToken).ToArray());

        ex.Line.ShouldBe(1);
        ex.Message.ShouldContain("'b'");
    }

    [Theory]
    [InlineData('"')]
    [InlineData('\n')]
    [InlineData('\r')]
    public void Rejects_unusable_delimiters(char delimiter)
    {
        Should.Throw<ArgumentException>(() => new CsvReader(new StringReader("a"), delimiter));
    }

    [Fact]
    public void Exception_constructors_keep_their_message()
    {
        new CsvFormatException().Line.ShouldBeNull();
        new CsvFormatException("m").Message.ShouldBe("m");
        new CsvFormatException("m", new InvalidOperationException()).InnerException.ShouldBeOfType<InvalidOperationException>();
    }
}
