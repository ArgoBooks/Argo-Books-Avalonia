using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Singapore;

/// <summary>The submission types of IRAS's GST InvoiceNow Requirement: sales and purchases sent over InvoiceNow, and those made outside it.</summary>
public enum IrasDataKind
{
    /// <summary>Type 1A: a sales invoice sent over InvoiceNow, whose data the access point passes to IRAS as it delivers it.</summary>
    SaleOnNetwork,

    /// <summary>Type 1B: a supplier's InvoiceNow invoice the business accepted, with its purchase GST code and the input tax it claims.</summary>
    PurchaseOnNetwork,

    /// <summary>Type 2: a sale made outside InvoiceNow, such as a paper invoice or a day's till takings.</summary>
    SaleOffNetwork,

    /// <summary>Type 3: a purchase from outside InvoiceNow whose input tax the business claims.</summary>
    PurchaseOffNetwork
}

/// <summary>Where a submission stands with IRAS, in IRAS's own words.</summary>
public enum IrasDataStatus
{
    Waiting,
    Received,
    Processing,
    Successful,
    Rejected
}

/// <summary>One document's data passed to IRAS through the business's access point.</summary>
public class IrasDataSubmission
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public IrasDataKind Kind { get; set; }

    /// <summary>The invoice, revenue or expense ids the submission carries; a day's till takings carry several.</summary>
    [JsonPropertyName("recordIds")]
    public List<string> RecordIds { get; set; } = [];

    [JsonPropertyName("documentDate")]
    public DateTime DocumentDate { get; set; }

    [JsonPropertyName("documentNumber")]
    public string DocumentNumber { get; set; } = string.Empty;

    /// <summary>The customer or supplier, or "NA" for sales to people IRAS lets the business leave unnamed.</summary>
    [JsonPropertyName("party")]
    public string Party { get; set; } = string.Empty;

    /// <summary>The customer's or supplier's UEN, which a correction repeats.</summary>
    [JsonPropertyName("partyUen")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PartyUen { get; set; }

    /// <summary>The GST code IRAS files the data under, such as SR for a standard-rated sale or TX and BL for purchases.</summary>
    [JsonPropertyName("gstCode")]
    public string GstCode { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("gst")]
    public decimal Gst { get; set; }

    /// <summary>The UUID IRAS keeps the document's data under, which a corrected submission reuses.</summary>
    [JsonPropertyName("uuid")]
    public string Uuid { get; set; } = string.Empty;

    /// <summary>How many times the data went again under the same UUID, which keeps each version's idempotency key its own.</summary>
    [JsonPropertyName("revision")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Revision { get; set; }

    /// <summary>True for a supplier's invoice reported as a self-billed purchase, which unlike a reported received invoice can be corrected under its UUID.</summary>
    [JsonPropertyName("selfBilled")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SelfBilled { get; set; }

    [JsonPropertyName("status")]
    public IrasDataStatus Status { get; set; }

    [JsonPropertyName("submittedAt")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SubmittedAt { get; set; }

    /// <summary>The access point's id for the submission, which its answers name.</summary>
    [JsonPropertyName("accessPointId")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccessPointId { get; set; }

    /// <summary>IRAS's reason, in its own words, for a rejected submission.</summary>
    [JsonPropertyName("problem")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Problem { get; set; }
}

/// <summary>What a Singapore business has passed to IRAS for a GST period, as the GST F5 window and the InvoiceNow settings show it.</summary>
public sealed record IrasDataSummary(int InvoicesSent, int SalesDays, int OtherSales, int PurchasesOnNetwork, int PurchasesOffNetwork, int Waiting, int Rejected)
{
    public int Total => InvoicesSent + SalesDays + OtherSales + PurchasesOnNetwork + PurchasesOffNetwork;

    /// <summary>The period's submissions, or null when the business doesn't send data to IRAS.</summary>
    public static IrasDataSummary? For(CompanyData data, SalesTaxPeriods.Period period)
    {
        if (data.Settings.EInvoicing?.Singapore is not { SendToIras: true } || data.IrasData == null)
            return null;

        List<IrasDataSubmission> inPeriod = data.IrasData.Where(s => s.DocumentDate.Date >= period.Start && s.DocumentDate.Date <= period.End).ToList();
        int Count(IrasDataKind kind, Func<IrasDataSubmission, bool>? also = null) => inPeriod.Count(s => s.Kind == kind && (also?.Invoke(s) ?? true));
        return new IrasDataSummary(
            Count(IrasDataKind.SaleOnNetwork),
            Count(IrasDataKind.SaleOffNetwork, s => s.RecordIds.Count > 1 || s.Party == SingaporeIds.Unnamed),
            Count(IrasDataKind.SaleOffNetwork, s => s.RecordIds.Count <= 1 && s.Party != SingaporeIds.Unnamed),
            Count(IrasDataKind.PurchaseOnNetwork),
            Count(IrasDataKind.PurchaseOffNetwork),
            inPeriod.Count(s => s.Status is IrasDataStatus.Waiting or IrasDataStatus.Received or IrasDataStatus.Processing),
            inPeriod.Count(s => s.Status == IrasDataStatus.Rejected));
    }
}
