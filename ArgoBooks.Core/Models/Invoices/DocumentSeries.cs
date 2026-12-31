namespace ArgoBooks.Core.Models.Invoices;

/// <summary>Where a document's number sits in its series: which series, the financial year it was numbered in, and its running number.</summary>
public sealed class SeriesNumber
{
    /// <summary>The series the number came from. An Indian business with no GST registration numbers its invoices from the tax invoice series.</summary>
    [JsonPropertyName("kind")]
    public DocumentKind Kind { get; init; }

    /// <summary>The year the document's financial year starts in: in India 2026 for April 2026 to March 2027, elsewhere the calendar year.</summary>
    [JsonPropertyName("year")]
    public int Year { get; init; }

    /// <summary>The running number, which {0000} in the pattern prints.</summary>
    [JsonPropertyName("number")]
    public int Number { get; init; }

    /// <summary>The place the series runs in, such as a Croatian premises and device ("P1/1"), or null for a series that runs company-wide.</summary>
    [JsonPropertyName("scope")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Scope { get; init; }
}

/// <summary>Where a Croatian invoice is issued: the premises and device marks its three-part number prints, and whether the running number counts per device or per premises.</summary>
public sealed record SeriesPlace(string Premises, string Device, bool CountsPerDevice = true)
{
    /// <summary>The key the running number counts under.</summary>
    public string Scope => CountsPerDevice ? $"{Premises}/{Device}" : Premises;
}

/// <summary>One kind of document's number pattern, and the last running number it gave out.</summary>
public sealed class DocumentSeries
{
    [JsonPropertyName("kind")]
    public DocumentKind Kind { get; set; }

    /// <summary>The place the series runs in, or null for a series that runs company-wide.</summary>
    [JsonPropertyName("scope")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Scope { get; set; }

    /// <summary>The number pattern, such as INV/{FY}/{0000}.</summary>
    [JsonPropertyName("pattern")]
    public string Pattern { get; set; } = string.Empty;

    /// <summary>The last running number given out in each financial year, keyed by the year it starts in, or by 0 when numbers don't start again each April.</summary>
    [JsonPropertyName("last")]
    public Dictionary<int, int> Last { get; set; } = [];
}

/// <summary>The number series a business keeps: in India one for each kind of GST document, and in an e-invoicing country its invoice series.</summary>
public sealed class DocumentSeriesSettings
{
    /// <summary>True when every series starts again at 1 each financial year: on 1 April in India, as GST numbering usually does, and on 1 January in an e-invoicing country.</summary>
    [JsonPropertyName("restartEachApril")]
    public bool RestartEachApril { get; set; } = true;

    [JsonPropertyName("series")]
    public List<DocumentSeries> Series { get; set; } = [];
}
