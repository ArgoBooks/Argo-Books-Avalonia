using System.Text.Json.Serialization;

namespace ArgoBooks.Mobile.UI.Features.Capture.Model;

public enum ReadState { NotRead, Read, NotAReceipt }

/// <summary>Everything about one saved receipt that the engine's draft doesn't hold: the read, the edits so far, and where it came from.</summary>
public sealed class CaptureRecord
{
    public string DraftId { get; set; } = string.Empty;

    public string CompanyUid { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public ReadState ReadState { get; set; }

    public ReceiptRead? Read { get; set; }

    public EditorState? Edits { get; set; }

    /// <summary>SHA-256 of each file as it arrived, to spot the same file added twice.</summary>
    public List<string> FileHashes { get; set; } = [];

    /// <summary>True when the scan's short side is under 1000 pixels, which some phones produce for long receipts.</summary>
    public bool SmallScan { get; set; }

    /// <summary>The transaction this receipt goes onto, when it was scanned for one.</summary>
    public string? AttachTo { get; set; }

    public string? AttachKind { get; set; }

    /// <summary>Several receipts scanned in one go share a batch, so review can walk through them in order.</summary>
    public string? BatchId { get; set; }

    public int BatchIndex { get; set; }

    public int BatchCount { get; set; }
}

/// <summary>The form as the user left it, saved as they type.</summary>
public sealed class EditorState
{
    public string Kind { get; set; } = "expense";

    public decimal Total { get; set; }

    public DateOnly? Date { get; set; }

    public string? CounterpartyId { get; set; }

    public string? CounterpartyName { get; set; }

    public string? ProductId { get; set; }

    /// <summary>A category typed on the phone, kept when <see cref="ProductId"/> is null.</summary>
    public string? NewCategoryName { get; set; }

    public string? PaymentMethod { get; set; }

    public decimal Tax { get; set; }

    public List<ReadTaxLine> TaxLines { get; set; } = [];

    public string? TaxChoice { get; set; }

    public List<ReadLine> Lines { get; set; } = [];

    public string? Notes { get; set; }

    public string? Currency { get; set; }

    public string? ReceiptNumber { get; set; }

    public string? SupplierTaxNumber { get; set; }

    /// <summary>Fields the user set themselves, whose read marks no longer apply.</summary>
    public List<string> Touched { get; set; } = [];

    public bool DuplicateDismissed { get; set; }

    public bool AttachDismissed { get; set; }
}

/// <summary>A file added before, found by its SHA-256.</summary>
public sealed class SeenFile
{
    public string Hash { get; set; } = string.Empty;

    public string ItemId { get; set; } = string.Empty;

    public DateTime AddedAt { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CaptureRecord))]
[JsonSerializable(typeof(List<SeenFile>))]
internal sealed partial class CaptureJson : JsonSerializerContext;
