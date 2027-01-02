using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Spain;

/// <summary>How a Spanish business pays its income tax, which decides the income tax returns it files.</summary>
public enum SpainIncomeTax
{
    /// <summary>An autónomo in estimación directa simplificada, who pays IRPF on account with Modelo 130.</summary>
    DirectSimplified,
    /// <summary>An autónomo in estimación directa normal, who also pays on account with Modelo 130.</summary>
    DirectNormal,
    /// <summary>A company (SL or SA), which pays Impuesto sobre Sociedades.</summary>
    Company
}

/// <summary>A Spanish business's facts the IRPF withholding and the returns depend on, from Edit Company's Spain section. Its NIF is its tax registration's number.</summary>
public sealed record CompanySpain
{
    [JsonPropertyName("incomeTax")]
    public SpainIncomeTax IncomeTax { get; set; } = SpainIncomeTax.DirectSimplified;

    /// <summary>True when the business's activity is professional (IAE sections two and three), which is when business customers withhold IRPF from its invoices.</summary>
    [JsonPropertyName("professional")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Professional { get; set; }

    /// <summary>When the business started its activity, which decides the 7% rate for a new professional.</summary>
    [JsonPropertyName("activityStart")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ActivityStart { get; set; }

    /// <summary>True when the professional signed the notice that lets customers withhold 7% in the start year and the two after it.</summary>
    [JsonPropertyName("newProfessional")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NewProfessional { get; set; }

    /// <summary>True when customers withheld IRPF from 70% or more of last year's income, which frees an autónomo from Modelo 130.</summary>
    [JsonPropertyName("mostlyWithheld")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MostlyWithheld { get; set; }

    /// <summary>Last year's net income from the activity, which sets the Modelo 130 reduction (box 13) for low earners.</summary>
    [JsonPropertyName("lastYearNetIncome")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? LastYearNetIncome { get; set; }

    /// <summary>The activity key Modelo 390 asks for: A03 for a business, A05 for a professional.</summary>
    [JsonPropertyName("activityKey")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActivityKey { get; set; }

    /// <summary>The IAE heading the business is registered under, which Modelo 390 names beside the key.</summary>
    [JsonPropertyName("iaeHeading")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IaeHeading { get; set; }

    /// <summary>The IBAN the AEAT debits Modelo 303 and 130 payments from, when the owner pays by direct debit.</summary>
    [JsonPropertyName("debitIban")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DebitIban { get; set; }
}

/// <summary>Whether a Spanish company's customer withholds IRPF from its invoices: businesses and professionals do, consumers don't.</summary>
public sealed record CustomerSpain
{
    [JsonPropertyName("withholdsIrpf")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool WithholdsIrpf { get; set; }
}

/// <summary>The IRPF a Spanish professional's customer withholds from an invoice, which the customer pays to the AEAT and the professional counts as tax already paid.</summary>
public sealed record InvoiceSpain
{
    /// <summary>The withholding rate: 15, or 7 for a new professional.</summary>
    [JsonPropertyName("irpfRate")]
    public decimal IrpfRate { get; set; }

    /// <summary>The amount the rate is taken on: the invoice's base before IVA.</summary>
    [JsonPropertyName("irpfBase")]
    public decimal IrpfBase { get; set; }

    [JsonPropertyName("irpfAmount")]
    public decimal IrpfAmount { get; set; }

    /// <summary>How much the issued facturas rectificativas have moved the withholding, below zero when they took some off.</summary>
    [JsonPropertyName("irpfCorrected")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal IrpfCorrected { get; set; }

    /// <summary>The IRPF the customer withholds now, after the rectificativas.</summary>
    [JsonIgnore]
    public decimal Withheld => IrpfAmount + IrpfCorrected;

    /// <summary>The cancellation record (RegistroAnulacion) sent when the invoice was issued by mistake, which follows its own record in the chain.</summary>
    [JsonPropertyName("cancellation")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EInvoicing.Records.EInvoiceRecord? Cancellation { get; set; }
}

/// <summary>What a Spanish business withholds from a bill it pays.</summary>
public enum SpainWithholdingKind
{
    /// <summary>A professional's fee, declared on Modelo 111.</summary>
    Professional,
    /// <summary>Rent of business premises, declared on Modelo 115.</summary>
    Rent
}

/// <summary>The IRPF a Spanish business withheld from a bill it paid, which it pays to the AEAT on Modelo 111 or 115.</summary>
public sealed record ExpenseSpain
{
    [JsonPropertyName("kind")]
    public SpainWithholdingKind Kind { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("base")]
    public decimal Base { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The premises' cadastral reference, which Modelo 180 lists for rent.</summary>
    [JsonPropertyName("cadastralReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CadastralReference { get; set; }
}

/// <summary>A Spanish return the business filed in the AEAT's Sede electrónica, with the result it filed.</summary>
public sealed class SpainFiledReturn
{
    /// <summary>The model's number, such as 303 or 130.</summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("year")]
    public int Year { get; set; }

    /// <summary>The quarter from 1 to 4, or 0 for an annual return.</summary>
    [JsonPropertyName("quarter")]
    public int Quarter { get; set; }

    [JsonPropertyName("filedOn")]
    public DateTime FiledOn { get; set; }

    /// <summary>The result filed: positive to pay, negative to carry forward or have refunded.</summary>
    [JsonPropertyName("result")]
    public decimal Result { get; set; }

    /// <summary>The justificante number the AEAT gave the filing.</summary>
    [JsonPropertyName("receipt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Receipt { get; set; }
}
