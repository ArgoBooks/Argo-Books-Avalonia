using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Philippines;

/// <summary>A Philippine business's BIR registration and the record of Argo Books as its registered computerized accounting system (CAS).</summary>
public sealed partial class CompanyPhilippines
{
    /// <summary>The 9-digit TIN, without the branch code.</summary>
    [JsonPropertyName("tin")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Tin { get; set; }

    /// <summary>The 5-digit branch code, 00000 for the head office.</summary>
    [JsonPropertyName("branchCode")]
    public string BranchCode { get; set; } = "00000";

    /// <summary>The Revenue District Office the head office is registered with, such as 050.</summary>
    [JsonPropertyName("rdo")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Rdo { get; set; }

    [JsonPropertyName("rdoName")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RdoName { get; set; }

    /// <summary>True for a VAT-registered business, whose books and invoices print "VAT REG TIN".</summary>
    [JsonPropertyName("vatRegistered")]
    public bool VatRegistered { get; set; } = true;

    [JsonPropertyName("cas")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BirCasRegistration? Cas { get; set; }

    /// <summary>Each year's books registered through ORUS after the year closed.</summary>
    [JsonPropertyName("registeredBooks")]
    public List<BirBooksRegistration> RegisteredBooks { get; set; } = [];

    /// <summary>Customers that withhold creditable tax from what they pay, which their invoices show as "Less: Withholding Tax".</summary>
    [JsonPropertyName("withholdingCustomers")]
    public List<BirWithholdingCustomer> WithholdingCustomers { get; set; } = [];

    /// <summary>The 0619-E, 2307 and 1601-EQ the owner recorded as filed, by their due date's id.</summary>
    [JsonPropertyName("filedWithholding")]
    public List<BirFiledForm> FiledWithholding { get; set; } = [];
}

/// <summary>A withholding form the owner filed with the BIR or gave a payee, and the day they recorded it.</summary>
public sealed record BirFiledForm
{
    [JsonPropertyName("key")]
    public string Key { get; init; } = string.Empty;

    [JsonPropertyName("filedOn")]
    public DateTime FiledOn { get; init; }
}

/// <summary>Argo Books as the business's registered CAS: the Acknowledgement Certificate BIR issued and the invoice series it covers.</summary>
public sealed class BirCasRegistration
{
    /// <summary>The Acknowledgement Certificate Control Number, such as AC_050_012026_000087.</summary>
    [JsonPropertyName("acNumber")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AcNumber { get; set; }

    [JsonPropertyName("acIssuedOn")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? AcIssuedOn { get; set; }

    /// <summary>The Argo Books version the certificate was issued for, which every book and invoice prints.</summary>
    [JsonPropertyName("version")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Version { get; set; }

    /// <summary>The first and last serial numbers of the invoice series registered with the system.</summary>
    [JsonPropertyName("seriesFrom")]
    public string SeriesFrom { get; set; } = "SI-000001";

    [JsonPropertyName("seriesTo")]
    public string SeriesTo { get; set; } = "SI-999999";

    /// <summary>The application filed with the RDO, through ORUS or on paper, before the certificate came.</summary>
    [JsonPropertyName("appliedOn")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? AppliedOn { get; set; }

    /// <summary>The person who signs the Sworn Statement for the business, and their position.</summary>
    [JsonPropertyName("signatory")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Signatory { get; set; }

    [JsonPropertyName("signatoryPosition")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SignatoryPosition { get; set; }

    /// <summary>The people who use the books, as the system description lists them; each record and printout carries one of their names.</summary>
    [JsonPropertyName("users")]
    public List<BirUser> Users { get; set; } = [];

    /// <summary>Changes to the system BIR was told about in writing, such as the withholding tax line on invoices.</summary>
    [JsonPropertyName("changeNotices")]
    public List<BirSystemChange> ChangeNotices { get; set; } = [];
}

public sealed class BirUser
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    /// <summary>The person's password and sign-in record, or null for someone with no password yet.</summary>
    [JsonPropertyName("access")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BirUserAccess? Access { get; set; }
}

/// <summary>A year's books registered through ORUS, with the QR Code Stamp BIR gave.</summary>
public sealed class BirBooksRegistration
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("registeredOn")]
    public DateTime RegisteredOn { get; set; }

    [JsonPropertyName("reference")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; set; }
}

/// <summary>A change to the registered system that needs only a written notice to the RDO, not a new certificate.</summary>
public sealed class BirSystemChange
{
    [JsonPropertyName("what")]
    public string What { get; set; } = string.Empty;

    /// <summary>The last day BIR gives for the change, or null when it gives none.</summary>
    [JsonPropertyName("dueBy")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DueBy { get; set; }

    [JsonPropertyName("notifiedOn")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? NotifiedOn { get; set; }
}

/// <summary>A customer that withholds creditable tax at a rate, such as a top withholding agent's 2% on services.</summary>
public sealed partial class BirWithholdingCustomer
{
    [JsonPropertyName("customerId")]
    public string CustomerId { get; set; } = string.Empty;

    [JsonPropertyName("percent")]
    public decimal Percent { get; set; }
}
