namespace ArgoBooks.Core.Models.India;

/// <summary>The TDS an Indian company took from a supplier's bill when it was entered, on the bill itself and on earlier bills the year's total brought over the limit.</summary>
public sealed record SupplierTdsDeduction
{
    [JsonPropertyName("payment")]
    public TdsPayment Payment { get; set; }

    /// <summary>The Form 140 section code, such as 1023 for contract work paid to a person.</summary>
    [JsonPropertyName("sectionCode")]
    public string SectionCode { get; set; } = string.Empty;

    /// <summary>The bill's amount before GST, in rupees.</summary>
    [JsonPropertyName("base")]
    public decimal Base { get; set; }

    /// <summary>True when the supplier had no valid PAN, so the higher rate was used.</summary>
    [JsonPropertyName("noPan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NoPan { get; set; }

    /// <summary>True when the business is under the turnover line and takes this under item 6(ii), paid with Form 141 rather than reported in Form 140.</summary>
    [JsonPropertyName("form141")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Form141 { get; set; }

    /// <summary>What was taken: on this bill, and on each earlier bill it caught up. Empty while the supplier is under every limit.</summary>
    [JsonPropertyName("rows")]
    public List<SupplierTdsRow> Rows { get; set; } = [];

    /// <summary>Whether this bill itself took TDS, even at a certificate's nil rate, so a later bill doesn't take it again.</summary>
    [JsonIgnore]
    public bool TookTds => Rows.Any(r => r.EarlierBillId == null);

    [JsonIgnore]
    public decimal OnThisBill => Rows.Where(r => r.EarlierBillId == null).Sum(r => r.Tds);

    [JsonIgnore]
    public decimal OnEarlierBills => Rows.Where(r => r.EarlierBillId != null).Sum(r => r.Tds);

    [JsonIgnore]
    public decimal Total => Rows.Sum(r => r.Tds);

    /// <summary>A copy whose rows are its own.</summary>
    public SupplierTdsDeduction Copy() => this with { Rows = Rows.Select(r => r with { }).ToList() };
}

/// <summary>One amount TDS was taken on, at one rate, as Form 140 reports it.</summary>
public sealed record SupplierTdsRow
{
    /// <summary>The earlier bill this row catches up, or null for the bill that holds it.</summary>
    [JsonPropertyName("earlierBillId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EarlierBillId { get; set; }

    [JsonPropertyName("earlierBillDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? EarlierBillDate { get; set; }

    /// <summary>The amount before GST the TDS was worked out on.</summary>
    [JsonPropertyName("base")]
    public decimal Base { get; set; }

    /// <summary>The rate in percent.</summary>
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("tds")]
    public decimal Tds { get; set; }

    /// <summary>The lower-rate certificate the rate came from, or null.</summary>
    [JsonPropertyName("certificate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Certificate { get; set; }
}
