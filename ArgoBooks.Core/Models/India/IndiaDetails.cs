namespace ArgoBooks.Core.Models.India;

/// <summary>Whether a customer or supplier is registered for GST, and how, which decides how GST shows on their documents and where they go in the returns.</summary>
public enum GstStatus
{
    Registered,
    /// <summary>A consumer, or a business without a GST registration.</summary>
    Unregistered,
    Composition,
    /// <summary>A unit in a special economic zone, whose purchases are zero-rated.</summary>
    Sez,
    Overseas
}

/// <summary>The supplies an unregistered supplier makes on which the buyer pays the GST under reverse charge.</summary>
public enum ReverseChargeSupply
{
    ShopRent,
    LegalServices,
    GoodsTransport,
    SecurityServices,
    DirectorServices,
    Other
}

/// <summary>What a business pays a supplier for, which decides the TDS rate and the yearly thresholds.</summary>
public enum TdsPayment
{
    ContractWork,
    ProfessionalFees,
    TechnicalServices,
    Commission,
    RentOfProperty,
    RentOfMachinery,
    BuyingGoods
}

/// <summary>The goods a seller collects TCS on.</summary>
public enum TcsGoods
{
    Scrap,

    /// <summary>Forest produce other than timber and tendu leaves, obtained under a forest lease.</summary>
    ForestProduce,

    /// <summary>Coal, lignite or iron ore.</summary>
    Minerals,

    /// <summary>A motor vehicle sold for more than ten lakh rupees.</summary>
    MotorVehicle,

    /// <summary>Timber obtained other than under a forest lease, as a timber trader buys it.</summary>
    Timber
}

/// <summary>An Indian company's tax numbers and the facts Indian tax rules depend on, from Edit Company's India section.</summary>
public sealed record CompanyIndia
{
    /// <summary>The Permanent Account Number. For a sole proprietor this is the owner's.</summary>
    [JsonPropertyName("pan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Pan { get; set; }

    /// <summary>The TDS account number, needed once the business deducts TDS.</summary>
    [JsonPropertyName("tan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Tan { get; set; }

    /// <summary>True for a profession such as a doctor, lawyer or architect, which has its own income tax scheme and TDS limit.</summary>
    [JsonPropertyName("isProfession")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsProfession { get; set; }

    /// <summary>Last financial year's turnover in rupees, or null when it hasn't been given.</summary>
    [JsonPropertyName("turnoverLastYear")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? TurnoverLastYear { get; set; }

    /// <summary>The UPI ID customers pay from the QR code on invoices.</summary>
    [JsonPropertyName("upiId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UpiId { get; set; }

    /// <summary>True for a seller of scrap, forest produce, minerals or costly motor vehicles, whose products then show their TCS kind.</summary>
    [JsonPropertyName("sellsTcsGoods")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SellsTcsGoods { get; set; }

    /// <summary>The person the TDS statements name as responsible, or null to use the proprietor for a sole proprietor's business.</summary>
    [JsonPropertyName("tdsResponsible")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TdsResponsibleDetails? TdsResponsible { get; set; }
}

/// <summary>A Letter of Undertaking ARN for one financial year, which lets an exporter export without paying IGST.</summary>
public sealed record GstLut
{
    /// <summary>The year the financial year starts in: 2026 for 2026-27.</summary>
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("arn")]
    public string Arn { get; set; } = string.Empty;
}

/// <summary>What the GST registration window holds besides the GSTIN, the scheme and the frequency, which the registration keeps in its usual fields.</summary>
public sealed record GstRegistrationDetails
{
    /// <summary>The name on the PAN: the owner's for a sole proprietor.</summary>
    [JsonPropertyName("legalName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegalName { get; set; }

    /// <summary>The name the business trades under, when it differs from the legal name.</summary>
    [JsonPropertyName("tradeName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TradeName { get; set; }

    [JsonPropertyName("registeredFrom")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? RegisteredFrom { get; set; }

    /// <summary>The first day on the composition scheme; null for one on it since it registered.</summary>
    [JsonPropertyName("compositionFrom")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CompositionFrom { get; set; }

    /// <summary>The last day on the composition scheme for a business that has left it; null while it is still on it, or was never on it.</summary>
    [JsonPropertyName("compositionUntil")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CompositionUntil { get; set; }

    /// <summary>True when a quarterly filer pays each month what it actually owes, rather than the portal's fixed sum.</summary>
    [JsonPropertyName("paysSelfAssessed")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PaysSelfAssessed { get; set; }

    /// <summary>The LUT ARN for each financial year the business filed one.</summary>
    [JsonPropertyName("luts")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<GstLut>? Luts { get; set; }

    /// <summary>A copy whose list of LUTs is its own.</summary>
    public GstRegistrationDetails Copy() => this with { Luts = Luts?.Select(l => l with { }).ToList() };
}

/// <summary>A product's HSN or SAC code, GST unit, GST rate and TCS kind.</summary>
public sealed record ProductIndia
{
    /// <summary>The HSN code of goods or the SAC code of a service, digits only.</summary>
    [JsonPropertyName("hsnCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HsnCode { get; set; }

    /// <summary>The unit GST returns count the goods in, such as NOS. Null for a service.</summary>
    [JsonPropertyName("gstUnit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GstUnit { get; set; }

    /// <summary>The GST rate in percent, such as 18; 0 is nil-rated. Null for an exempt product or one whose rate isn't set.</summary>
    [JsonPropertyName("gstRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? GstRate { get; set; }

    [JsonPropertyName("isExempt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsExempt { get; set; }

    [JsonPropertyName("tcs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TcsGoods? Tcs { get; set; }
}

/// <summary>A customer's GST status; their GSTIN is the customer's tax number.</summary>
public sealed record CustomerIndia
{
    [JsonPropertyName("gstStatus")]
    public GstStatus GstStatus { get; set; } = GstStatus.Unregistered;

    /// <summary>The PAN of a customer without a GSTIN, which TCS on their purchases is reported under.</summary>
    [JsonPropertyName("pan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Pan { get; set; }
}

/// <summary>A certificate that lets the business deduct TDS from a supplier at a lower rate, up to an amount, within its dates.</summary>
public sealed record LowerTdsCertificate
{
    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    /// <summary>The lower rate in percent.</summary>
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("validFrom")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ValidFrom { get; set; }

    [JsonPropertyName("validTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ValidTo { get; set; }

    /// <summary>The most the lower rate covers, in rupees, or null for no limit.</summary>
    [JsonPropertyName("upTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UpTo { get; set; }
}

/// <summary>A supplier's GST status, GSTIN and reverse-charge supply, and what TDS the business deducts when it pays them.</summary>
public sealed record SupplierIndia
{
    [JsonPropertyName("gstStatus")]
    public GstStatus GstStatus { get; set; } = GstStatus.Unregistered;

    [JsonPropertyName("gstin")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Gstin { get; set; }

    /// <summary>What they supply on which the business pays the GST itself, or null when they charge it.</summary>
    [JsonPropertyName("reverseCharge")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReverseChargeSupply? ReverseCharge { get; set; }

    [JsonPropertyName("pan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Pan { get; set; }

    [JsonPropertyName("deductTds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DeductTds { get; set; }

    [JsonPropertyName("tdsPayment")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TdsPayment? TdsPayment { get; set; }

    [JsonPropertyName("lowerRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LowerTdsCertificate? LowerRate { get; set; }
}
