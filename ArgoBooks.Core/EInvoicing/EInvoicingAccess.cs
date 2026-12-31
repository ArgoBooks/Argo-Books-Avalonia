using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing;

/// <summary>The e-invoicing extras Premium adds; everything the law requires works on every plan.</summary>
public enum EInvoicingPremiumFeature
{
    /// <summary>Turning a supplier's e-invoice into an expense, with the supplier matched.</summary>
    IncomingToExpense,
    /// <summary>The KSeF number of a supplier's invoice carried onto its payment.</summary>
    KsefNumberOnPayments,
    /// <summary>Greek expense classifications sent to myDATA.</summary>
    GreekExpenseClassification,
    /// <summary>The mailbox Argo watches for German e-invoices.</summary>
    GermanMailbox
}

/// <summary>Decides what a plan unlocks in e-invoicing, the way PayrollAccess does for payroll.</summary>
public static class EInvoicingAccess
{
    /// <summary>The upgrade window's source for a free company that reaches a Premium extra.</summary>
    public const string UpgradeSource = "einvoicing-incoming";

    /// <summary>True when the plan, or a running trial, unlocks the Premium extra.</summary>
    public static bool Allows(PlanTier tier, bool trialActive, EInvoicingPremiumFeature feature) => feature switch
    {
        EInvoicingPremiumFeature.IncomingToExpense or EInvoicingPremiumFeature.KsefNumberOnPayments
            or EInvoicingPremiumFeature.GreekExpenseClassification or EInvoicingPremiumFeature.GermanMailbox => trialActive || tier != PlanTier.Free,
        _ => false
    };

    /// <summary>False for a corrective document or credit note, which the free plan's monthly invoices leave out so a business can always correct what it issued.</summary>
    public static bool CountsTowardFreePlan(Invoice invoice) =>
        invoice.EInvoiceDetails is not { } details
        || (details.TypeCode is not ("381" or "383" or "384") && details.PrecedingInvoiceId == null);
}
