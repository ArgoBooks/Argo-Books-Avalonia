using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Brazil;

/// <summary>The Simples Nacional annex a company's services are taxed under, which sets its rate table (LC 123/2006, art. 18).</summary>
public enum SimplesAnnex
{
    /// <summary>Anexo III: most services, and Fator R services whose payroll is at least 28% of revenue.</summary>
    III,
    /// <summary>Anexo V: Fator R services whose payroll is below 28% of revenue.</summary>
    V
}

/// <summary>A Brazilian company's Simples Nacional facts, from the Simples Nacional page. Its CNPJ is its tax registration's number.</summary>
public sealed record CompanyBrazil
{
    /// <summary>The day the company's Simples Nacional option took effect.</summary>
    [JsonPropertyName("simplesSince")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SimplesSince { get; set; }

    /// <summary>The main activity's CNAE code, such as 7311-4/00 for an advertising agency.</summary>
    [JsonPropertyName("cnae")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Cnae { get; set; }

    /// <summary>True when the activity moves between Anexo III and Anexo V by the Fator R (LC 123/2006, art. 18, § 5-J and § 5-M).</summary>
    [JsonPropertyName("fatorR")]
    public bool FatorR { get; set; } = true;

    /// <summary>The expense categories whose amounts are payroll (folha de salários) for the Fator R: salaries, pró-labore and FGTS.</summary>
    [JsonPropertyName("payrollCategories")]
    public List<string> PayrollCategories { get; set; } = [];

    /// <summary>The gross revenue of the twelve months before the books in Argo start, which fills the twelve months behind a DAS until the books cover them.</summary>
    [JsonPropertyName("revenueBeforeArgo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? RevenueBeforeArgo { get; set; }

    /// <summary>The payroll of the same twelve months, for the Fator R.</summary>
    [JsonPropertyName("payrollBeforeArgo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? PayrollBeforeArgo { get; set; }

    /// <summary>Each DAS the owner marked as paid.</summary>
    [JsonPropertyName("dasPayments")]
    public List<DasPayment> DasPayments { get; set; } = [];
}

/// <summary>A month's DAS as the owner paid it.</summary>
public sealed record DasPayment
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("month")]
    public int Month { get; set; }

    [JsonPropertyName("paidOn")]
    public DateTime PaidOn { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

/// <summary>A Brazilian company's customer: the city it is in and whether it withholds ISS where the law makes it.</summary>
public sealed record CustomerBrazil
{
    /// <summary>The customer's registration with its city (inscrição municipal), printed on the NFS-e.</summary>
    [JsonPropertyName("municipalRegistration")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MunicipalRegistration { get; set; }

    /// <summary>The IBGE code of the customer's city, which the DPS and the IBS place of supply use.</summary>
    [JsonPropertyName("municipalityCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MunicipalityCode { get; set; }

    /// <summary>True when the customer withholds ISS on the services LC 116/2003 art. 6 makes a company customer withhold.</summary>
    [JsonPropertyName("withholdsIss")]
    public bool WithholdsIss { get; set; } = true;

    /// <summary>True when the customer buys for its own use rather than to resell or use in its own taxed supplies (indFinal).</summary>
    [JsonPropertyName("finalConsumer")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FinalConsumer { get; set; }
}

/// <summary>The NFS-e facts of a Brazilian invoice: its service, where the service happened, where ISS is due and what the customer withholds.</summary>
public sealed record InvoiceBrazil
{
    /// <summary>The national service code (cTribNac), six digits built on the LC 116/2003 list.</summary>
    [JsonPropertyName("serviceCode")]
    public string ServiceCode { get; set; } = string.Empty;

    /// <summary>The NBS 2.0 code of the service (cNBS), nine digits.</summary>
    [JsonPropertyName("nbs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Nbs { get; set; }

    /// <summary>The IBGE code of the city the service was provided in (cLocPrestacao).</summary>
    [JsonPropertyName("placeCode")]
    public string PlaceCode { get; set; } = string.Empty;

    /// <summary>The IBGE code of the city ISS is due to, which LC 116/2003 art. 3 decides from the service and its place.</summary>
    [JsonPropertyName("issCityCode")]
    public string IssCityCode { get; set; } = string.Empty;

    /// <summary>True when the customer withholds the ISS and pays it to the city itself (tpRetISSQN 2).</summary>
    [JsonPropertyName("issWithheld")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IssWithheld { get; set; }

    /// <summary>The ISS rate the NFS-e states: for a Simples company, its effective ISS rate of the month before.</summary>
    [JsonPropertyName("issRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? IssRate { get; set; }

    [JsonPropertyName("issAmount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal IssAmount { get; set; }

    /// <summary>The IBS and CBS situation code (CST), 000 for full taxation.</summary>
    [JsonPropertyName("cst")]
    public string Cst { get; set; } = "000";

    /// <summary>The IBS and CBS classification code (cClassTrib).</summary>
    [JsonPropertyName("classTrib")]
    public string ClassTrib { get; set; } = "000001";

    /// <summary>The operation indicator of LC 214/2025 art. 11 (cIndOp), which says where IBS and CBS are due.</summary>
    [JsonPropertyName("operationIndicator")]
    public string OperationIndicator { get; set; } = "100301";

    /// <summary>The month the service belongs to (dCompet), which is the invoice's month unless the owner changes it.</summary>
    [JsonPropertyName("competence")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Competence { get; set; }
}
