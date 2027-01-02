namespace ArgoBooks.Core.Models.Franchise;

/// <summary>Where an account sits in a location's profit and loss.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FranchiseAccountKind
{
    Sales,
    CostOfSales,
    Expense
}

/// <summary>How a fee in the franchise agreement is worked out each month.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FeeBasis
{
    /// <summary>A share of the month's gross sales.</summary>
    PercentOfGrossSales,

    /// <summary>The same amount every month.</summary>
    Monthly
}

/// <summary>One account in the system's chart of accounts, which every location's books use as a category with the same number.</summary>
public sealed class FranchiseAccount
{
    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public FranchiseAccountKind Kind { get; set; }

    /// <summary>For a sales account, whether its sales count toward the gross sales the fees are worked out on.</summary>
    [JsonPropertyName("countsTowardGrossSales")]
    public bool CountsTowardGrossSales { get; set; }

    /// <summary>Why a sales account is left out of gross sales, in the franchise agreement's words.</summary>
    [JsonPropertyName("leftOutBecause")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LeftOutBecause { get; set; }

    /// <summary>The key of the template tax code the account's sales or purchases use.</summary>
    [JsonPropertyName("taxCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TaxCode { get; set; }

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "📦";
}

/// <summary>An item on the system's menu, with the price head office suggests.</summary>
public sealed class FranchiseMenuItem
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Size { get; set; }

    [JsonPropertyName("account")]
    public string AccountNumber { get; set; } = string.Empty;

    /// <summary>The suggested price before tax, or null for an item sold at any amount, such as a gift card.</summary>
    [JsonPropertyName("price")]
    public decimal? Price { get; set; }

    /// <summary>Whether a location may set its own price, since rents and wages differ from city to city.</summary>
    [JsonPropertyName("priceMayChange")]
    public bool PriceMayChange { get; set; } = true;
}

/// <summary>A sales tax code the template sets up, for the provinces where the system has locations.</summary>
public sealed class FranchiseTaxCode
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Each province's rate, keyed by its two-letter code, so a location gets the one for where it trades.</summary>
    [JsonPropertyName("rates")]
    public Dictionary<string, decimal> Rates { get; set; } = [];

    [JsonPropertyName("usedFor")]
    public string UsedFor { get; set; } = string.Empty;
}

/// <summary>One line of the monthly report every location sends: a heading, the accounts it adds up, or a total of earlier lines.</summary>
public sealed class FranchiseReportLine
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("accounts")]
    public List<string> Accounts { get; set; } = [];

    /// <summary>For a total, the titles of the lines it adds, with a leading minus for a line it takes away.</summary>
    [JsonPropertyName("totalOf")]
    public List<string> TotalOf { get; set; } = [];

    [JsonPropertyName("isTotal")]
    public bool IsTotal { get; set; }

    /// <summary>Whether the line is shown as a share of net sales, for comparing locations of different sizes.</summary>
    [JsonPropertyName("showShare")]
    public bool ShowShare { get; set; }
}

/// <summary>A fee the franchise agreement charges each month.</summary>
public sealed class FranchiseFee
{
    /// <summary>A stable key, such as royalty, so a location's own rate can replace the system's.</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    /// <summary>The fee's name as the franchise agreement and disclosure document give it.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("basis")]
    public FeeBasis Basis { get; set; }

    /// <summary>The percentage of gross sales, or for a monthly fee the amount.</summary>
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    /// <summary>The account the location records the fee in.</summary>
    [JsonPropertyName("account")]
    public string AccountNumber { get; set; } = string.Empty;

    [JsonPropertyName("salesTaxApplies")]
    public bool SalesTaxApplies { get; set; } = true;

    /// <summary>What the fee pays for, in one line, as the disclosure document describes it.</summary>
    [JsonPropertyName("purpose")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Purpose { get; set; }
}

/// <summary>Head office as the locations know it: who reports go to and who collects the fees.</summary>
public sealed class FranchiseHeadOffice
{
    [JsonPropertyName("legalName")]
    public string LegalName { get; set; } = string.Empty;

    [JsonPropertyName("address")]
    public List<string> Address { get; set; } = [];

    [JsonPropertyName("reportsEmail")]
    public string ReportsEmail { get; set; } = string.Empty;

    [JsonPropertyName("phone")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Phone { get; set; }

    [JsonPropertyName("gstNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GstNumber { get; set; }

    /// <summary>The company file id reports sent through Argo are addressed to.</summary>
    [JsonPropertyName("companyId")]
    public string CompanyId { get; set; } = string.Empty;
}

/// <summary>The company template a franchisor makes once and hands to every location, so every location's books line up.</summary>
public sealed class FranchiseTemplate
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The brand every location trades under.</summary>
    [JsonPropertyName("systemName")]
    public string SystemName { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; set; }

    [JsonPropertyName("headOffice")]
    public FranchiseHeadOffice HeadOffice { get; set; } = new();

    [JsonPropertyName("accounts")]
    public List<FranchiseAccount> Accounts { get; set; } = [];

    [JsonPropertyName("menu")]
    public List<FranchiseMenuItem> Menu { get; set; } = [];

    [JsonPropertyName("taxCodes")]
    public List<FranchiseTaxCode> TaxCodes { get; set; } = [];

    [JsonPropertyName("reportLayout")]
    public List<FranchiseReportLine> ReportLayout { get; set; } = [];

    /// <summary>The fees at the system's standard rates; a location's agreement can give its own.</summary>
    [JsonPropertyName("fees")]
    public List<FranchiseFee> Fees { get; set; } = [];

    /// <summary>Whether refunds to customers come off gross sales.</summary>
    [JsonPropertyName("refundsComeOff")]
    public bool RefundsComeOff { get; set; } = true;

    /// <summary>The day of the next month each location's report is due.</summary>
    [JsonPropertyName("reportDueDay")]
    public int ReportDueDay { get; set; } = 5;

    /// <summary>The day of the next month head office collects the fees.</summary>
    [JsonPropertyName("paymentDay")]
    public int PaymentDay { get; set; } = 10;

    /// <summary>Whether each report carries the month's profit and loss, by the report layout's lines.</summary>
    [JsonPropertyName("sendProfitAndLoss")]
    public bool SendProfitAndLoss { get; set; } = true;

    /// <summary>Whether a location may add its own categories under the template's accounts.</summary>
    [JsonPropertyName("locationsMayAddBelow")]
    public bool LocationsMayAddBelow { get; set; } = true;

    public FranchiseAccount? Account(string number) => Accounts.FirstOrDefault(a => a.Number == number);
}
