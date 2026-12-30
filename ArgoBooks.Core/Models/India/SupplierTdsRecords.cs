namespace ArgoBooks.Core.Models.India;

/// <summary>What an Indian company has done with the TDS it took from suppliers and the TCS it collected on sales: each payment to the government, each Form 140 and Form 143 filed and each certificate sent.</summary>
public sealed record SupplierTdsRecords
{
    [JsonPropertyName("deposits")]
    public List<SupplierTdsDeposit> Deposits { get; set; } = [];

    [JsonPropertyName("returns")]
    public List<SupplierTdsReturn> Returns { get; set; } = [];

    [JsonPropertyName("certificates")]
    public List<SupplierTdsCertificate> Certificates { get; set; } = [];

    /// <summary>Each payment of a month's TCS, on its own challan since Form 143 reports it apart from TDS.</summary>
    [JsonPropertyName("tcsDeposits")]
    public List<SupplierTdsDeposit> TcsDeposits { get; set; } = [];

    /// <summary>Each Form 143 marked as filed, with its token number.</summary>
    [JsonPropertyName("tcsReturns")]
    public List<SupplierTdsReturn> TcsReturns { get; set; } = [];

    [JsonPropertyName("tcsCertificates")]
    public List<SalesTcsCertificate> TcsCertificates { get; set; } = [];

    public bool IsEmpty => Deposits.Count == 0 && Returns.Count == 0 && Certificates.Count == 0
                           && TcsDeposits.Count == 0 && TcsReturns.Count == 0 && TcsCertificates.Count == 0;

    /// <summary>A copy whose lists and entries are its own.</summary>
    public SupplierTdsRecords Copy() => new()
    {
        Deposits = Deposits.Select(d => d with { }).ToList(),
        Returns = Returns.Select(r => r with { }).ToList(),
        Certificates = Certificates.Select(c => c with { }).ToList(),
        TcsDeposits = TcsDeposits.Select(d => d with { }).ToList(),
        TcsReturns = TcsReturns.Select(r => r with { }).ToList(),
        TcsCertificates = TcsCertificates.Select(c => c with { }).ToList()
    };
}

/// <summary>One payment of a month's supplier TDS to the government: a challan 281N, or for a payer without a TAN a Form 141 for one supplier.</summary>
public sealed record SupplierTdsDeposit
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The first day of the month whose TDS it pays.</summary>
    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    [JsonPropertyName("paidOn")]
    public DateTime PaidOn { get; set; }

    /// <summary>The seven-digit BSR code of the bank branch, as the challan receipt shows it.</summary>
    [JsonPropertyName("bsrCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BsrCode { get; set; }

    /// <summary>The challan's serial number of up to five digits.</summary>
    [JsonPropertyName("challanNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChallanNumber { get; set; }

    /// <summary>The tax paid, in whole rupees.</summary>
    [JsonPropertyName("tax")]
    public decimal Tax { get; set; }

    /// <summary>Interest paid with it for paying late, in whole rupees.</summary>
    [JsonPropertyName("interest")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Interest { get; set; }

    /// <summary>The fee paid with it for filing the statement late, in whole rupees.</summary>
    [JsonPropertyName("fee")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Fee { get; set; }

    /// <summary>The supplier a Form 141 pays for, or null for the monthly challan.</summary>
    [JsonPropertyName("form141Supplier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Form141Supplier { get; set; }

    [JsonIgnore]
    public bool IsForm141 => Form141Supplier != null;

    [JsonIgnore]
    public decimal Total => Tax + Interest + Fee;
}

/// <summary>A Form 140 statement marked as filed, with the token number the portal gave it.</summary>
public sealed record SupplierTdsReturn
{
    /// <summary>The calendar year the tax year starts in, 2026 for 2026-27.</summary>
    [JsonPropertyName("taxYear")]
    public int TaxYear { get; set; }

    /// <summary>1 for April to June through 4 for January to March.</summary>
    [JsonPropertyName("quarter")]
    public int Quarter { get; set; }

    [JsonPropertyName("filedOn")]
    public DateTime FiledOn { get; set; }

    /// <summary>The 15-digit token number, which the next quarter's statement quotes.</summary>
    [JsonPropertyName("token")]
    public string Token { get; set; } = string.Empty;
}

/// <summary>A supplier's Form 131 certificate for a quarter, marked as sent to them.</summary>
public sealed record SupplierTdsCertificate
{
    [JsonPropertyName("taxYear")]
    public int TaxYear { get; set; }

    [JsonPropertyName("quarter")]
    public int Quarter { get; set; }

    [JsonPropertyName("supplierId")]
    public string SupplierId { get; set; } = string.Empty;

    [JsonPropertyName("sentOn")]
    public DateTime SentOn { get; set; }
}

/// <summary>A buyer's Form 133 TCS certificate for a quarter, marked as sent to them.</summary>
public sealed record SalesTcsCertificate
{
    [JsonPropertyName("taxYear")]
    public int TaxYear { get; set; }

    [JsonPropertyName("quarter")]
    public int Quarter { get; set; }

    [JsonPropertyName("customerId")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("sentOn")]
    public DateTime SentOn { get; set; }
}

/// <summary>The person who answers for the company's TDS, whom each TDS statement names.</summary>
public sealed record TdsResponsibleDetails
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Their position, such as Proprietor, Partner or Director.</summary>
    [JsonPropertyName("designation")]
    public string Designation { get; set; } = string.Empty;

    [JsonPropertyName("pan")]
    public string Pan { get; set; } = string.Empty;
}
