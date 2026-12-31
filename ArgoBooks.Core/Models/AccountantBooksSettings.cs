namespace ArgoBooks.Core.Models;

/// <summary>What a company file knows about accountant's copies: on the client's side the copy out with the accountant, and inside a copy where it came from and the work done in it.</summary>
public class AccountantBooksSettings
{
    /// <summary>On the client's side, the copy that is with the accountant now.</summary>
    [JsonPropertyName("copyOut")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OutstandingCopy? CopyOut { get; set; }

    /// <summary>On the client's side, copies that came back, were taken back or were replaced, so their changes files are refused.</summary>
    [JsonPropertyName("closed")]
    public List<ClosedCopy> Closed { get; set; } = [];

    /// <summary>Inside an accountant's copy, what the client made it from.</summary>
    [JsonPropertyName("copy")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CopyManifest? Copy { get; set; }

    /// <summary>Inside an accountant's copy, the notes the accountant left and whether the changes have gone back.</summary>
    [JsonPropertyName("work")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CopyWork? Work { get; set; }
}

/// <summary>The accountant a copy is for, as the client named them.</summary>
public class AccountantContact
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("firm")]
    public string? Firm { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }
}

/// <summary>The copy out with the accountant, which locks the records it holds up to its dividing date.</summary>
public class OutstandingCopy
{
    [JsonPropertyName("copyId")]
    public string CopyId { get; set; } = string.Empty;

    /// <summary>The last day the accountant may change.</summary>
    [JsonPropertyName("dividingDate")]
    public DateTime DividingDate { get; set; }

    [JsonPropertyName("sentAt")]
    public DateTime SentAt { get; set; }

    [JsonPropertyName("accountant")]
    public AccountantContact Accountant { get; set; } = new();

    /// <summary>The random key the copy's changes file is locked with, so the changes open without the client's file ever keeping the copy password.</summary>
    [JsonPropertyName("changesKey")]
    public string ChangesKey { get; set; } = string.Empty;

    /// <summary>The records the copy held that the accountant may change, each as collection/key.</summary>
    [JsonPropertyName("lockedRecords")]
    public List<string> LockedRecords { get; set; } = [];
}

/// <summary>How a copy stopped being the one out with the accountant.</summary>
public enum CopyClosedHow
{
    Accepted,
    TurnedDown,
    TakenBack,
    Replaced
}

/// <summary>A copy that is no longer out with the accountant.</summary>
public class ClosedCopy
{
    [JsonPropertyName("copyId")]
    public string CopyId { get; set; } = string.Empty;

    [JsonPropertyName("closedAt")]
    public DateTime ClosedAt { get; set; }

    [JsonPropertyName("how")]
    public CopyClosedHow How { get; set; }
}

/// <summary>Where an accountant's copy came from, written by the client's app when it makes the copy.</summary>
public class CopyManifest
{
    [JsonPropertyName("copyId")]
    public string CopyId { get; set; } = string.Empty;

    [JsonPropertyName("companyId")]
    public string CompanyId { get; set; } = string.Empty;

    [JsonPropertyName("companyName")]
    public string CompanyName { get; set; } = string.Empty;

    [JsonPropertyName("ownerName")]
    public string? OwnerName { get; set; }

    [JsonPropertyName("madeAt")]
    public DateTime MadeAt { get; set; }

    [JsonPropertyName("dividingDate")]
    public DateTime DividingDate { get; set; }

    [JsonPropertyName("accountant")]
    public AccountantContact Accountant { get; set; } = new();

    /// <summary>The client's signed plan pass, so an accountant's app can honour the client's plan without going online.</summary>
    [JsonPropertyName("planPass")]
    public string? PlanPass { get; set; }

    /// <summary>The key the accountant's app locks the changes file with, the same one the client's file keeps for the copy out.</summary>
    [JsonPropertyName("changesKey")]
    public string ChangesKey { get; set; } = string.Empty;

    [JsonPropertyName("lockedRecords")]
    public List<string> LockedRecords { get; set; } = [];

    [JsonPropertyName("recordCount")]
    public int RecordCount { get; set; }

    [JsonPropertyName("receiptCount")]
    public int ReceiptCount { get; set; }

    [JsonPropertyName("includesReceipts")]
    public bool IncludesReceipts { get; set; } = true;

    [JsonPropertyName("appVersion")]
    public string AppVersion { get; set; } = string.Empty;
}

/// <summary>The accountant's work in a copy that is not a record: notes on changes and when the changes went back.</summary>
public class CopyWork
{
    /// <summary>The accountant's note on each changed record, keyed collection/key.</summary>
    [JsonPropertyName("notes")]
    public Dictionary<string, string> Notes { get; set; } = [];

    [JsonPropertyName("sentBackAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SentBackAt { get; set; }
}

/// <summary>What the footer of an accountant's copy says in the clear, so the open window can show who it is from before the password is typed.</summary>
public class CopyHeader
{
    [JsonPropertyName("copyId")]
    public string CopyId { get; set; } = string.Empty;

    [JsonPropertyName("companyId")]
    public string CompanyId { get; set; } = string.Empty;

    [JsonPropertyName("companyName")]
    public string CompanyName { get; set; } = string.Empty;

    [JsonPropertyName("ownerName")]
    public string? OwnerName { get; set; }

    [JsonPropertyName("madeAt")]
    public DateTime MadeAt { get; set; }

    [JsonPropertyName("dividingDate")]
    public DateTime DividingDate { get; set; }

    [JsonPropertyName("accountantName")]
    public string AccountantName { get; set; } = string.Empty;

    [JsonPropertyName("accountantFirm")]
    public string? AccountantFirm { get; set; }

    [JsonPropertyName("recordCount")]
    public int RecordCount { get; set; }

    [JsonPropertyName("receiptCount")]
    public int ReceiptCount { get; set; }

    /// <summary>The plan the copy's plan pass names, unchecked; the pass itself is checked once the copy is open.</summary>
    [JsonPropertyName("plan")]
    public string? Plan { get; set; }

    public static CopyHeader From(CopyManifest manifest, string? plan) => new()
    {
        CopyId = manifest.CopyId,
        CompanyId = manifest.CompanyId,
        CompanyName = manifest.CompanyName,
        OwnerName = manifest.OwnerName,
        MadeAt = manifest.MadeAt,
        DividingDate = manifest.DividingDate,
        AccountantName = manifest.Accountant.Name,
        AccountantFirm = manifest.Accountant.Firm,
        RecordCount = manifest.RecordCount,
        ReceiptCount = manifest.ReceiptCount,
        Plan = plan
    };
}

/// <summary>What the footer of a changes file says in the clear, so the client's app knows which company and copy it belongs to before opening it.</summary>
public class ChangesHeader
{
    [JsonPropertyName("copyId")]
    public string CopyId { get; set; } = string.Empty;

    [JsonPropertyName("companyId")]
    public string CompanyId { get; set; } = string.Empty;

    [JsonPropertyName("companyName")]
    public string CompanyName { get; set; } = string.Empty;

    [JsonPropertyName("dividingDate")]
    public DateTime DividingDate { get; set; }

    [JsonPropertyName("accountantName")]
    public string AccountantName { get; set; } = string.Empty;

    [JsonPropertyName("accountantFirm")]
    public string? AccountantFirm { get; set; }

    [JsonPropertyName("sentAt")]
    public DateTime SentAt { get; set; }

    [JsonPropertyName("added")]
    public int Added { get; set; }

    [JsonPropertyName("changed")]
    public int Changed { get; set; }

    [JsonPropertyName("removed")]
    public int Removed { get; set; }

    [JsonPropertyName("appVersion")]
    public string AppVersion { get; set; } = string.Empty;
}
