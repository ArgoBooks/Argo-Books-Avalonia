namespace ArgoBooks.Core.Models.Invoices;

/// <summary>Where a document's number sits in its series: which series, the financial year it was numbered in, and its running number.</summary>
public sealed class SeriesNumber
{
    /// <summary>The series the number came from. A business with no GST registration numbers its invoices from the tax invoice series.</summary>
    [JsonPropertyName("kind")]
    public IndiaDocumentKind Kind { get; init; }

    /// <summary>The year the document's financial year starts in: 2026 for April 2026 to March 2027.</summary>
    [JsonPropertyName("year")]
    public int Year { get; init; }

    /// <summary>The running number, which {0000} in the pattern prints.</summary>
    [JsonPropertyName("number")]
    public int Number { get; init; }
}

/// <summary>One kind of document's number pattern, and the last running number it gave out.</summary>
public sealed class DocumentSeries
{
    [JsonPropertyName("kind")]
    public IndiaDocumentKind Kind { get; set; }

    /// <summary>The number pattern, such as INV/{FY}/{0000}.</summary>
    [JsonPropertyName("pattern")]
    public string Pattern { get; set; } = string.Empty;

    /// <summary>The last running number given out in each financial year, keyed by the year it starts in, or by 0 when numbers don't start again each April.</summary>
    [JsonPropertyName("last")]
    public Dictionary<int, int> Last { get; set; } = [];
}

/// <summary>The number series an Indian business keeps, one for each kind of GST document.</summary>
public sealed class DocumentSeriesSettings
{
    /// <summary>True when every series starts again at 1 on 1 April, as GST numbering usually does.</summary>
    [JsonPropertyName("restartEachApril")]
    public bool RestartEachApril { get; set; } = true;

    [JsonPropertyName("series")]
    public List<DocumentSeries> Series { get; set; } = [];
}
