using DevKit.Core.Csv;

namespace DevKit.Core.Tests.Csv;

public sealed class CsvWriterTests
{
    [Theory]
    [InlineData(new[] { "a", "b" }, "a,b\r\n")]
    [InlineData(new[] { "a,b", "c" }, "\"a,b\",c\r\n")]
    [InlineData(new[] { "say \"hi\"" }, "\"say \"\"hi\"\"\"\r\n")]
    [InlineData(new[] { "two\nlines", "x" }, "\"two\nlines\",x\r\n")]
    [InlineData(new[] { "cr\rhere" }, "\"cr\rhere\"\r\n")]
    [InlineData(new[] { " keep spaces ", "" }, " keep spaces ,\r\n")]
    [InlineData(new[] { "日本", "café" }, "日本,café\r\n")]
    public void Writes_rfc4180_fields(string[] fields, string expected)
    {
        var text = new StringWriter();

        new CsvWriter(text).WriteRecord(fields);

        text.ToString().ShouldBe(expected);
    }

    [Fact]
    public void Writes_null_as_an_empty_field_and_uses_the_given_delimiter_and_newline()
    {
        var text = new StringWriter();

        new CsvWriter(text, ';', "\n").WriteRecord(["a;b", null, "c"]);

        text.ToString().ShouldBe("\"a;b\";;c\n");
    }

    [Fact]
    public void Round_trips_through_the_reader()
    {
        string[][] records = [["id", "note"], ["1", "comma, quote \" and\r\nnewline"], ["2", ""]];
        var text = new StringWriter();
        var writer = new CsvWriter(text);
        foreach (var record in records)
        {
            writer.WriteRecord(record);
        }

        var parsed = new CsvReader(new StringReader(text.ToString())).ReadRecords(TestContext.Current.CancellationToken).ToArray();

        parsed.ShouldBe(records);
    }

    [Fact]
    public void Rejects_a_quote_delimiter()
    {
        Should.Throw<ArgumentException>(() => new CsvWriter(new StringWriter(), '"'));
    }
}
