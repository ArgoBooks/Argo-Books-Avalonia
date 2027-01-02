namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>The registered platforms Argo can connect a French business to. Each one is added with its own client.</summary>
public enum FrenchPlatform
{
    SuperPdp
}

/// <summary>Where the platform's check of the business's identity stands; it sends nothing before the check passes.</summary>
public enum FrenchVerification
{
    NotStarted,
    Pending,
    Verified
}

/// <summary>The size category of the reform, which sets the day a business must start sending e-invoices and e-reporting.</summary>
public enum FrenchCompanySize
{
    Micro,
    Pme,
    Eti,
    Large
}

/// <summary>The VAT regimes e-reporting follows: each sets how often data goes out and by when.</summary>
public enum FrenchVatRegime
{
    /// <summary>Réel normal with a monthly CA3: transactions every ten days, payments every month.</summary>
    MonthlyReal,
    /// <summary>Réel normal with a quarterly CA3: transactions and payments every month.</summary>
    QuarterlyReal,
    /// <summary>Franchise en base: transactions and payments every two months.</summary>
    Franchise
}

/// <summary>What an invoice covers, a mention every French invoice carries and the first letter of its BT-23.</summary>
public enum FrenchOperationCategory
{
    Goods,
    Services,
    Both
}

/// <summary>Who set a lifecycle status.</summary>
public enum FrenchStatusParty
{
    Seller,
    SellerPlatform,
    BuyerPlatform,
    Buyer,
    Agent
}

public enum FrenchReportKind
{
    Transactions,
    Payments
}

/// <summary>Where a period of e-reporting stands once it has left Argo.</summary>
public enum FrenchReportState
{
    /// <summary>The platform has it and has passed it on; the tax administration hasn't answered yet.</summary>
    Sent,
    /// <summary>The tax administration's data concentrator acknowledged it.</summary>
    Accepted,
    Rejected
}

/// <summary>One lifecycle status an invoice reached, as the platform reported it or Argo sent it.</summary>
public class FrenchStatusEvent
{
    /// <summary>The official code, such as 200 for Déposée or 212 for Encaissée.</summary>
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("at")]
    public DateTime At { get; set; }

    [JsonPropertyName("by")]
    public FrenchStatusParty By { get; set; }

    /// <summary>The reason a Refusée, En litige, Suspendue or Rejetée carries, in the words the platform sent.</summary>
    [JsonPropertyName("reason")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }

    /// <summary>The official reason code (MDT-113) behind the reason, such as DOUBLON, which the platform sends.</summary>
    [JsonPropertyName("reasonCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasonCode { get; set; }

    /// <summary>The note the other side added, such as the customer's message with a refusal.</summary>
    [JsonPropertyName("note")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; set; }

    /// <summary>The amount a Paiement transmis or Encaissée carries, VAT included.</summary>
    [JsonPropertyName("amount")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Amount { get; set; }

    /// <summary>For Encaissée, the amount received at each VAT rate, which is what the tax administration reads.</summary>
    [JsonPropertyName("byRate")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<FrenchRateAmount>? ByRate { get; set; }

    [JsonPropertyName("platformEventId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlatformEventId { get; set; }
}

public class FrenchRateAmount
{
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    /// <summary>The amount received at this rate, VAT included.</summary>
    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

/// <summary>A French invoice's journey through the platforms: the platform's id for it, the address it went to and every status.</summary>
public class FrenchInvoiceTrack
{
    [JsonPropertyName("platformInvoiceId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlatformInvoiceId { get; set; }

    /// <summary>The processing rule the platform applied: B2B for an invoice between French businesses.</summary>
    [JsonPropertyName("processingRule")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProcessingRule { get; set; }

    /// <summary>The customer's address in the national directory, such as 0225:534072194.</summary>
    [JsonPropertyName("recipientAddress")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RecipientAddress { get; set; }

    /// <summary>When Argo last handed the file to the platform, so a send whose answer was lost is looked for before the file goes again.</summary>
    [JsonPropertyName("sendTriedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SendTriedAt { get; set; }

    [JsonPropertyName("events")]
    public List<FrenchStatusEvent> Events { get; set; } = [];

    [JsonIgnore]
    public FrenchStatusEvent? Latest => Events.Count == 0 ? null : Events.OrderBy(e => e.At).ThenBy(e => e.Code).Last();

    public bool Has(int code) => Events.Any(e => e.Code == code);
}

/// <summary>Where goods were delivered or the work was done, printed when it differs from the customer's own address.</summary>
public class FrenchDeliveryAddress
{
    [JsonPropertyName("name")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    [JsonPropertyName("line1")]
    public string Line1 { get; set; } = string.Empty;

    [JsonPropertyName("postCode")]
    public string PostCode { get; set; } = string.Empty;

    [JsonPropertyName("city")]
    public string City { get; set; } = string.Empty;

    [JsonPropertyName("countryCode")]
    public string CountryCode { get; set; } = "FR";

    public override string ToString() =>
        string.Join(", ", new[] { Name, Line1, $"{PostCode} {City}".Trim() }.Where(v => !string.IsNullOrWhiteSpace(v)));
}

/// <summary>What the national directory holds for a business: where its invoices go, and whether that address is live.</summary>
public class FrenchDirectoryEntry
{
    /// <summary>The address to send to, such as 0225:534072194 or 0225:534072194_53407219400044 for one establishment.</summary>
    [JsonPropertyName("identifier")]
    public string Identifier { get; set; } = string.Empty;

    [JsonPropertyName("isActive")]
    public bool IsActive { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("address")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Address { get; set; }

    [JsonPropertyName("postCode")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PostCode { get; set; }

    [JsonPropertyName("city")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? City { get; set; }

    [JsonPropertyName("checkedAt")]
    public DateTime CheckedAt { get; set; }
}

/// <summary>One period of e-reporting handed to the platform.</summary>
public class FrenchReportSubmission
{
    [JsonPropertyName("kind")]
    public FrenchReportKind Kind { get; set; }

    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }

    [JsonPropertyName("sentAt")]
    public DateTime SentAt { get; set; }

    [JsonPropertyName("state")]
    public FrenchReportState State { get; set; }

    [JsonPropertyName("answeredAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? AnsweredAt { get; set; }

    [JsonPropertyName("platformId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlatformId { get; set; }

    /// <summary>What the tax administration said was wrong, for a period it rejected.</summary>
    [JsonPropertyName("rejection")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Rejection { get; set; }
}
