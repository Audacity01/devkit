namespace DevKit.Core.Csv;

/// <summary>The CSV input is malformed.</summary>
public sealed class CsvFormatException : FormatException
{
    /// <summary>Creates an exception without a message.</summary>
    public CsvFormatException()
    {
    }

    /// <summary>Creates an exception with a message.</summary>
    public CsvFormatException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception with a message and an inner exception.</summary>
    public CsvFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates an exception with a message and the 1-based line of the problem.</summary>
    public CsvFormatException(string message, long line)
        : base(message) => Line = line;

    /// <summary>Gets the 1-based line on which the problem was found, when known.</summary>
    public long? Line { get; }
}
