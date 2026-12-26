using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>
/// Records everything one Stripe sync created (revenues, fee/refund expenses, auto-created
/// customers/products/categories, returns, remembered payouts) plus the cursor/time/counter
/// state before and after, mirroring the bank-statement import. Import only appends to the
/// collections, so the created items are captured as the tail of each one.
/// </summary>
public class StripeImportCreation : IntegrationImportCreation
{
    public List<StripePayoutRecord> Payouts { get; } = [];

    /// <summary>The "No tax" code made for a company whose home country has no rules.</summary>
    public List<TaxCode> TaxCodes { get; } = [];

    public string? PreviousCursor { get; set; }
    public string? NewCursor { get; set; }

    public string? PreviousRefundCursor { get; set; }
    public string? NewRefundCursor { get; set; }

    public List<string> PreviousPendingChargeIds { get; set; } = [];
    public List<string> NewPendingChargeIds { get; set; } = [];

    /// <summary>True when the sync actually created or remembered anything (so an undo is worth recording).</summary>
    public override bool AnyCreated => base.AnyCreated || Payouts.Count > 0 || TaxCodes.Count > 0;

    protected override void UndoIntegrationState(CompanyData data)
    {
        var stripe = data.Settings.Integrations.Stripe;
        foreach (var po in Payouts) stripe.ImportedPayouts.Remove(po);
        IntegrationTaxCodes.RemoveUnused(data, TaxCodes);
        stripe.LastSyncCursor = PreviousCursor;
        stripe.LastRefundCursor = PreviousRefundCursor;
        stripe.PendingChargeIds = [.. PreviousPendingChargeIds];
        stripe.LastSyncTime = PreviousSyncTime;
    }

    protected override void RedoIntegrationState(CompanyData data)
    {
        var stripe = data.Settings.Integrations.Stripe;
        foreach (var po in Payouts) if (!stripe.ImportedPayouts.Contains(po)) stripe.ImportedPayouts.Add(po);
        foreach (var code in TaxCodes) if (!data.TaxCodes.Contains(code)) data.TaxCodes.Add(code);
        stripe.LastSyncCursor = NewCursor;
        stripe.LastRefundCursor = NewRefundCursor;
        stripe.PendingChargeIds = [.. NewPendingChargeIds];
        stripe.LastSyncTime = NewSyncTime;
    }
}
