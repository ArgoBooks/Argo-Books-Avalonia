namespace ArgoBooks.Core.Models.Nonprofit;

/// <summary>A nonprofit's registration, how its receipts are numbered and signed, and how its expense categories split by function.</summary>
public sealed class NonprofitSetup
{
    /// <summary>The CRA charity registration number (123456789 RR 0001), or the Charity Commission number for a UK charity.</summary>
    [JsonPropertyName("registrationNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegistrationNumber { get; set; }

    /// <summary>A US organization's EIN, which its acknowledgments print.</summary>
    [JsonPropertyName("ein")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ein { get; set; }

    /// <summary>Registration details a country asks for beyond the registration number and EIN, by the key its setup fields give them.</summary>
    [JsonPropertyName("registration")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Registration { get; set; }

    /// <summary>The language receipts print in, such as "fr", where the country offers a choice; null for its default.</summary>
    [JsonPropertyName("receiptLanguage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceiptLanguage { get; set; }

    /// <summary>The name as on file with the tax authority, when it differs from the company name.</summary>
    [JsonPropertyName("nameOnFile")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NameOnFile { get; set; }

    /// <summary>The address as on file with the tax authority, when it differs from the company address.</summary>
    [JsonPropertyName("addressOnFile")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AddressOnFile { get; set; }

    /// <summary>The city or town a Canadian receipt says it was issued in.</summary>
    [JsonPropertyName("receiptLocality")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceiptLocality { get; set; }

    [JsonPropertyName("signatoryName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SignatoryName { get; set; }

    [JsonPropertyName("signatoryTitle")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SignatoryTitle { get; set; }

    /// <summary>The signature picture printed on receipts, kept with the company file.</summary>
    [JsonPropertyName("signatureFileName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SignatureFileName { get; set; }

    /// <summary>The text before each receipt's running number, such as "2026-".</summary>
    [JsonPropertyName("receiptPrefix")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReceiptPrefix { get; set; }

    [JsonPropertyName("nextReceiptNumber")]
    public int NextReceiptNumber { get; set; } = 1;

    /// <summary>Gifts below this in a year get a thank-you but no receipt, or null to receipt every gift.</summary>
    [JsonPropertyName("minimumToReceipt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? MinimumToReceipt { get; set; }

    [JsonPropertyName("emailSubject")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EmailSubject { get; set; }

    [JsonPropertyName("emailMessage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EmailMessage { get; set; }

    [JsonPropertyName("functions")]
    public List<ExpenseFunctionSplit> Functions { get; set; } = [];

    /// <summary>A registration detail by the key a country's setup field gives it.</summary>
    public string? Field(string key) => key switch
    {
        "registrationNumber" => RegistrationNumber,
        "ein" => Ein,
        _ => Registration?.GetValueOrDefault(key)
    };

    public void SetField(string key, string? value)
    {
        switch (key)
        {
            case "registrationNumber":
                RegistrationNumber = value;
                break;
            case "ein":
                Ein = value;
                break;
            default:
                if (value == null)
                    Registration?.Remove(key);
                else
                    (Registration ??= [])[key] = value;
                if (Registration is { Count: 0 })
                    Registration = null;
                break;
        }
    }
}

/// <summary>How one expense category's spending splits between programs, management and fundraising.</summary>
public sealed class ExpenseFunctionSplit
{
    [JsonPropertyName("categoryId")]
    public string CategoryId { get; set; } = string.Empty;

    [JsonPropertyName("program")]
    public decimal ProgramPercent { get; set; } = 100;

    [JsonPropertyName("management")]
    public decimal ManagementPercent { get; set; }

    [JsonPropertyName("fundraising")]
    public decimal FundraisingPercent { get; set; }

    /// <summary>True for the cost of what event guests receive, such as their dinner, which a US statement takes off the event's revenue.</summary>
    [JsonPropertyName("isEventDirectCost")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsEventDirectCost { get; set; }
}

/// <summary>A gift's receipt details on the revenue record it arrived as.</summary>
public sealed class DonationGift
{
    /// <summary>False for money that is not a gift, such as a grant or a fee, which gets no receipt.</summary>
    [JsonPropertyName("receipted")]
    public bool Receipted { get; set; } = true;

    /// <summary>What the donor received in return, such as a dinner, at its fair market value.</summary>
    [JsonPropertyName("advantageAmount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal AdvantageAmount { get; set; }

    [JsonPropertyName("advantageDescription")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AdvantageDescription { get; set; }

    [JsonPropertyName("isNonCash")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsNonCash { get; set; }

    [JsonPropertyName("propertyDescription")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PropertyDescription { get; set; }

    [JsonPropertyName("appraiserName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AppraiserName { get; set; }

    [JsonPropertyName("appraiserAddress")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AppraiserAddress { get; set; }
}

/// <summary>A nonprofit's funds, grants, receipts and Gift Aid declarations, saved with the company file.</summary>
public sealed class NonprofitBooks
{
    [JsonPropertyName("funds")]
    public List<Fund> Funds { get; set; } = [];

    [JsonPropertyName("grants")]
    public List<Grant> Grants { get; set; } = [];

    [JsonPropertyName("receipts")]
    public List<DonationReceipt> Receipts { get; set; } = [];

    [JsonPropertyName("giftAidDeclarations")]
    public List<GiftAidDeclaration> GiftAidDeclarations { get; set; } = [];

    [JsonPropertyName("transfers")]
    public List<FundTransfer> Transfers { get; set; } = [];

    [JsonPropertyName("giftAidClaims")]
    public List<GiftAidClaim> GiftAidClaims { get; set; } = [];
}
