using System.Text.Json;
using DevKit.Core.Csv;
using static DevKit.Core.Tests.TestStreams;

namespace DevKit.Core.Tests.Csv;

public sealed class CsvConverterTests
{
    [Fact]
    public async Task CsvToJson_writes_an_array_of_string_valued_objects()
    {
        var json = new MemoryStream();

        var result = await CsvConverter.CsvToJsonAsync(
            new StringReader("name,age,note\r\nAda,36,\"likes \"\"maths\"\", logic\"\r\nLinus,,\n"), json, cancellationToken: Ct);

        result.Records.ShouldBe(2);
        result.RenamedColumns.ShouldBeEmpty();
        ToText(json).ShouldBe("""
            [
              {
                "name": "Ada",
                "age": "36",
                "note": "likes \"maths\", logic"
              },
              {
                "name": "Linus",
                "age": "",
                "note": ""
              }
            ]

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task CsvToJson_compact_keeps_unicode_and_multiline_values()
    {
        var json = new MemoryStream();

        await CsvConverter.CsvToJsonAsync(
            new StringReader("city,motto\nMünchen,\"Mit\nHerz\"\n"), json, indented: false, cancellationToken: Ct);

        ToText(json).ShouldBe("[{\"city\":\"München\",\"motto\":\"Mit\\nHerz\"}]\n");
    }

    [Theory]
    [InlineData("", "[]\n")]
    [InlineData("a,b\n", "[]\n")]
    public async Task CsvToJson_handles_input_without_data_rows(string csv, string expected)
    {
        var json = new MemoryStream();

        var result = await CsvConverter.CsvToJsonAsync(new StringReader(csv), json, indented: false, cancellationToken: Ct);

        result.Records.ShouldBe(0);
        ToText(json).ShouldBe(expected);
    }

    [Fact]
    public async Task CsvToJson_renames_empty_and_duplicate_headers()
    {
        var json = new MemoryStream();

        var result = await CsvConverter.CsvToJsonAsync(
            new StringReader("id,name,,name,name_2\n1,a,b,c,d\n"), json, indented: false, cancellationToken: Ct);

        ToText(json).ShouldBe("[{\"id\":\"1\",\"name\":\"a\",\"column3\":\"b\",\"name_2\":\"c\",\"name_2_2\":\"d\"}]\n");
        result.RenamedColumns.ShouldBe(["column 3 (empty) -> column3", "name -> name_2", "name_2 -> name_2_2"]);
    }

    [Theory]
    [InlineData("a,b\n1,2,3\n", 2, 3)]
    [InlineData("a,b\n1,2\n3\n", 3, 1)]
    public async Task CsvToJson_rejects_records_with_the_wrong_field_count(string csv, long line, int fields)
    {
        var ex = await Should.ThrowAsync<CsvFormatException>(
            () => CsvConverter.CsvToJsonAsync(new StringReader(csv), new MemoryStream(), cancellationToken: Ct));

        ex.Line.ShouldBe(line);
        ex.Message.ShouldBe($"The record on line {line} has {fields} field(s); the header has 2.");
    }

    [Fact]
    public async Task CsvToJson_writes_nothing_when_the_header_is_malformed()
    {
        var json = new MemoryStream();

        await Should.ThrowAsync<CsvFormatException>(
            () => CsvConverter.CsvToJsonAsync(new StringReader("\"never closed,b\n1,2\n"), json, cancellationToken: Ct));

        json.Length.ShouldBe(0);
    }

    [Fact]
    public async Task CsvToJson_uses_the_delimiter()
    {
        var json = new MemoryStream();

        await CsvConverter.CsvToJsonAsync(new StringReader("a\tb\n1,5\t2\n"), json, '\t', indented: false, Ct);

        ToText(json).ShouldBe("[{\"a\":\"1,5\",\"b\":\"2\"}]\n");
    }

    [Fact]
    public async Task JsonToCsv_unions_headers_and_formats_each_value_kind()
    {
        const string json = """
            [
              { "id": 1, "name": "Ada, Countess", "tags": ["a", "b"], "active": true },
              { "id": 2.5, "name": null, "extra": { "k": "v" }, "active": false },
              { "name": "say \"hi\"" }
            ]
            """;
        var csv = new StringWriter();

        var records = await CsvConverter.JsonToCsvAsync(FromText(json), csv, cancellationToken: Ct);

        records.ShouldBe(3);
        csv.ToString().ShouldBe(
            "id,name,tags,active,extra\r\n" +
            "1,\"Ada, Countess\",\"[\"\"a\"\",\"\"b\"\"]\",true,\r\n" +
            "2.5,,,false,\"{\"\"k\"\":\"\"v\"\"}\"\r\n" +
            ",\"say \"\"hi\"\"\",,,\r\n");
    }

    [Fact]
    public async Task JsonToCsv_writes_nothing_for_an_empty_array()
    {
        var csv = new StringWriter();

        var records = await CsvConverter.JsonToCsvAsync(FromText("[]"), csv, cancellationToken: Ct);

        records.ShouldBe(0);
        csv.ToString().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("{\"a\":1}", "Expected a JSON array of objects but the input is an object.")]
    [InlineData("\"x\"", "Expected a JSON array of objects but the input is a string.")]
    [InlineData("[{\"a\":1}, 5]", "Array item 1 is a number; expected an object.")]
    [InlineData("[[1]]", "Array item 0 is an array; expected an object.")]
    [InlineData("[true]", "Array item 0 is a boolean; expected an object.")]
    [InlineData("[null]", "Array item 0 is null; expected an object.")]
    public async Task JsonToCsv_rejects_other_shapes(string json, string message)
    {
        var ex = await Should.ThrowAsync<InvalidDataException>(
            () => CsvConverter.JsonToCsvAsync(FromText(json), new StringWriter(), cancellationToken: Ct));

        ex.Message.ShouldBe(message);
    }

    [Fact]
    public async Task JsonToCsv_throws_on_invalid_json()
    {
        await Should.ThrowAsync<JsonException>(
            () => CsvConverter.JsonToCsvAsync(FromText("[{"), new StringWriter(), cancellationToken: Ct));
    }

    [Fact]
    public async Task JsonToCsv_rejects_input_that_is_not_utf8()
    {
        byte[] latin1 = [.. "[{\"city\":\"M"u8.ToArray(), 0xFC, .. "nchen\"}]"u8.ToArray()];

        var ex = await Should.ThrowAsync<JsonException>(
            () => CsvConverter.JsonToCsvAsync(new MemoryStream(latin1), new StringWriter(), cancellationToken: Ct));

        ex.Message.ShouldContain("not UTF-8 (byte 0xFC)");
    }

    [Fact]
    public async Task Csv_survives_a_round_trip_through_json()
    {
        const string original = "id,text\r\n1,\"a, \"\"quoted\"\"\r\nvalue\"\r\n2,plain\r\n";
        var json = new MemoryStream();
        await CsvConverter.CsvToJsonAsync(new StringReader(original), json, cancellationToken: Ct);
        json.Position = 0;
        var csv = new StringWriter();

        await CsvConverter.JsonToCsvAsync(json, csv, cancellationToken: Ct);

        csv.ToString().ShouldBe(original);
    }

    [Fact]
    public void GetStats_counts_rows_empty_values_and_longest_values()
    {
        var stats = CsvConverter.GetStats(new StringReader("name,city\nAda,London\nLinus,\n,Zürich\n"), cancellationToken: Ct);

        stats.Rows.ShouldBe(3);
        stats.Columns.ShouldBe([new CsvColumnStats("name", 1, 5), new CsvColumnStats("city", 1, 6)]);
    }

    [Fact]
    public void GetStats_of_empty_input_has_no_columns()
    {
        var stats = CsvConverter.GetStats(new StringReader(""), cancellationToken: Ct);

        stats.Rows.ShouldBe(0);
        stats.Columns.ShouldBeEmpty();
    }

    [Fact]
    public void GetStats_rejects_ragged_records()
    {
        Should.Throw<CsvFormatException>(() => CsvConverter.GetStats(new StringReader("a,b\n1\n")));
    }
}
