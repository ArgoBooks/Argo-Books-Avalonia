namespace ArgoBooks.Core.Models.Nonprofit;

public enum DonationReceiptKind
{
    /// <summary>Every cash gift a donor made in a year, on one receipt.</summary>
    Annual,

    /// <summary>One cash gift, such as a gala ticket or a bequest.</summary>
    Single,

    /// <summary>A gift of property, receipted at its fair market value.</summary>
    NonCash
}

public enum ReceiptDelivery
{
    Email,
    Mail
}

/// <summary>A receipt or acknowledgment the organization gave a donor. Its number is never used again, even when it is cancelled.</summary>
public sealed class DonationReceipt
{
    [JsonPropertyName("number")]
    public string Number { get; set; } = string.Empty;

    [JsonPropertyName("donorId")]
    public string DonorId { get; set; } = string.Empty;

    /// <summary>The donor's name when the receipt was issued, which the page shows if the donor is later deleted.</summary>
    [JsonPropertyName("donorName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DonorName { get; set; }

    [JsonPropertyName("kind")]
    public DonationReceiptKind Kind { get; set; }

    [JsonPropertyName("giftYear")]
    public int GiftYear { get; set; }

    /// <summary>The day of the gift, printed for a single or non-cash gift; an annual receipt prints only the year.</summary>
    [JsonPropertyName("giftDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? GiftDate { get; set; }

    [JsonPropertyName("issuedOn")]
    public DateTime IssuedOn { get; set; }

    [JsonPropertyName("giftAmount")]
    public decimal GiftAmount { get; set; }

    [JsonPropertyName("advantageAmount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal AdvantageAmount { get; set; }

    [JsonPropertyName("advantageDescription")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AdvantageDescription { get; set; }

    [JsonPropertyName("eligibleAmount")]
    public decimal EligibleAmount { get; set; }

    [JsonPropertyName("propertyDescription")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PropertyDescription { get; set; }

    [JsonPropertyName("appraiserName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AppraiserName { get; set; }

    [JsonPropertyName("appraiserAddress")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AppraiserAddress { get; set; }

    /// <summary>The revenue records the receipt covers.</summary>
    [JsonPropertyName("revenueIds")]
    public List<string> RevenueIds { get; set; } = [];

    [JsonPropertyName("delivery")]
    public ReceiptDelivery Delivery { get; set; }

    [JsonPropertyName("sentOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SentOn { get; set; }

    [JsonPropertyName("cancelledOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CancelledOn { get; set; }

    /// <summary>The number of the receipt this one replaces, printed on it.</summary>
    [JsonPropertyName("replacesNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReplacesNumber { get; set; }
}

/// <summary>A UK donor's Gift Aid declaration, which lets the charity claim 25p from HMRC for every £1 the donor gives.</summary>
public sealed class GiftAidDeclaration
{
    [JsonPropertyName("donorId")]
    public string DonorId { get; set; } = string.Empty;

    [JsonPropertyName("madeOn")]
    public DateTime MadeOn { get; set; }

    /// <summary>True when it covers the past four years and every future gift; false for one gift.</summary>
    [JsonPropertyName("coversAll")]
    public bool CoversAll { get; set; } = true;

    /// <summary>The one gift a declaration that doesn't cover all of them is for.</summary>
    [JsonPropertyName("revenueId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RevenueId { get; set; }

    /// <summary>True when the donor declared by phone or in person, so a written confirmation must follow.</summary>
    [JsonPropertyName("isOral")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsOral { get; set; }

    [JsonPropertyName("confirmationSentOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ConfirmationSentOn { get; set; }

    [JsonPropertyName("cancelledOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CancelledOn { get; set; }
}

/// <summary>A Gift Aid claim made to HMRC: the gifts its schedule listed, so none is claimed twice.</summary>
public sealed class GiftAidClaim
{
    [JsonPropertyName("madeOn")]
    public DateTime MadeOn { get; set; }

    [JsonPropertyName("revenueIds")]
    public List<string> RevenueIds { get; set; } = [];

    /// <summary>The gifts' total; the tax reclaimed is a quarter of it.</summary>
    [JsonPropertyName("donations")]
    public decimal Donations { get; set; }
}
