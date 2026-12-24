using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Everything one Shopify import created and claimed, so it undoes and redoes as one step and an undo can hand the claim back.</summary>
public class ShopifyImportCreation : IntegrationImportCreation
{
    public List<ShopifyPayoutRecord> Payouts { get; } = [];

    /// <summary>The custom tax codes the import made for tax lines no existing code pairs with.</summary>
    public List<TaxCode> TaxCodes { get; } = [];

    public List<string> ClaimedOrderIds { get; } = [];
    public List<string> ClaimedRefundIds { get; } = [];
    public List<string> ClaimedPayoutIds { get; } = [];

    /// <summary>The orders claimed with nothing made for them, because the books already had them or they sold only gift cards and carried no fee.</summary>
    public List<string> SkippedOrderIds { get; } = [];

    /// <summary>The server-side batch this import claimed, once the claim succeeded.</summary>
    public string? BatchId { get; set; }

    public bool AnyClaimed => ClaimedOrderIds.Count > 0 || ClaimedRefundIds.Count > 0 || ClaimedPayoutIds.Count > 0;

    /// <summary>True when the import made nothing for any order it claimed, as when the books already had them all.</summary>
    public bool EveryOrderWasInTheBooks => SkippedOrderIds.Count == ClaimedOrderIds.Count;

    public override bool AnyCreated => base.AnyCreated || Payouts.Count > 0 || TaxCodes.Count > 0;

    protected override void UndoIntegrationState(CompanyData data)
    {
        var shopify = data.Settings.Integrations.Shopify;
        foreach (var code in TaxCodes) data.TaxCodes.Remove(code);
        foreach (var payout in Payouts) shopify.ImportedPayouts.Remove(payout);
        if (BatchId != null) shopify.ImportedBatches.Remove(BatchId);
        shopify.LastSyncTime = PreviousSyncTime;
    }

    protected override void RedoIntegrationState(CompanyData data)
    {
        var shopify = data.Settings.Integrations.Shopify;
        foreach (var code in TaxCodes) if (!data.TaxCodes.Contains(code)) data.TaxCodes.Add(code);
        foreach (var payout in Payouts) if (!shopify.ImportedPayouts.Contains(payout)) shopify.ImportedPayouts.Add(payout);
        if (BatchId != null && !shopify.ImportedBatches.Contains(BatchId)) shopify.ImportedBatches.Add(BatchId);
        shopify.LastSyncTime = NewSyncTime;
    }
}
