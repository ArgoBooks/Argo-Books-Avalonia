using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.German;

/// <summary>What the PDF-only choice means for one invoice under the transition rules.</summary>
public enum GermanPdfOnlyStatus
{
    /// <summary>The law never asks for an e-invoice here: a consumer, a customer abroad, a small amount or a § 19 small business.</summary>
    NotRequired,
    /// <summary>A German business customer, but the transition still allows a plain PDF on this date.</summary>
    AllowedUntil,
    /// <summary>A German business customer after the company's date, so the invoice has to be an e-invoice.</summary>
    NotAllowed
}

/// <summary>The PDF-only verdict for one invoice, with the date it turns on.</summary>
public sealed record GermanPdfOnlyRule(GermanPdfOnlyStatus Status, GermanPdfReason Reason, DateTime DutyFrom, bool OverThreshold)
{
    /// <summary>The last day a plain PDF is allowed for this customer.</summary>
    public DateTime LastAllowedDay => DutyFrom.AddDays(-1);
}

/// <summary>
/// When a German business has to issue e-invoices to German business customers: § 27 Abs. 38 UStG and the BMF letter of
/// 15 October 2024, Rn. 63 and 64 (from 1 January 2027 above EUR 800,000 turnover in 2026, from 1 January 2028 for everyone).
/// </summary>
public static class GermanDuty
{
    public const decimal TurnoverThreshold = 800_000m;

    /// <summary>The year whose total turnover decides whether 2027 already needs e-invoices.</summary>
    public const int TurnoverYear = 2026;

    public static readonly DateTime EarlyStart = new(2027, 1, 1);
    public static readonly DateTime LateStart = new(2028, 1, 1);

    /// <summary>The first day the company's invoices to German businesses have to be e-invoices.</summary>
    public static DateTime DutyFrom(CompanyData data) =>
        OverThreshold(data) ? EarlyStart : LateStart;

    /// <summary>Whether the company counts as over EUR 800,000: the owner's answer, else Argo's own figures.</summary>
    public static bool OverThreshold(CompanyData data) =>
        data.Settings.EInvoicing?.Germany?.TurnoverOverThreshold ?? TurnoverIn(data, TurnoverYear) > TurnoverThreshold;

    /// <summary>The year's turnover before VAT in euros, from the revenue Argo holds; an estimate the owner can correct.</summary>
    public static decimal TurnoverIn(CompanyData data, int year)
    {
        var total = 0m;
        foreach (var revenue in data.Revenues.Where(r => r.Date.Year == year))
        {
            if (string.Equals(revenue.OriginalCurrency, "EUR", StringComparison.OrdinalIgnoreCase))
                total += revenue.Total - revenue.TaxAmount;
            else
                total += DisplayCurrency.FromUSD(revenue.EffectiveSubtotalUSD, "EUR", revenue.Date);
        }
        return Math.Round(total, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Fills the turnover answer from Argo's figures when the owner hasn't given one; true when it was filled.</summary>
    public static bool FillTurnover(CompanyData data)
    {
        var settings = GermanFormats.Settings(data);
        if (settings.TurnoverOverThreshold != null)
            return false;
        settings.TurnoverOverThreshold = TurnoverIn(data, TurnoverYear) > TurnoverThreshold;
        return true;
    }

    /// <summary>True for a small business under § 19 UStG, which § 34a UStDV lets invoice without an e-invoice.</summary>
    public static bool IsSmallBusiness(CompanyData data) =>
        SalesTaxRegistrations.Of(data).Any(r => r.IsHome && !r.IsOss && r.FilingMethodId == "small-business");

    /// <summary>What choosing the PDF alone means for an invoice to this customer on this date.</summary>
    public static GermanPdfOnlyRule PdfOnly(CompanyData data, Customer? customer, DateTime issueDate, decimal total, string? currency)
    {
        var over = OverThreshold(data);
        var from = over ? EarlyStart : LateStart;
        var reason = GermanFormats.PdfReason(data, customer, total, currency);
        if (reason != GermanPdfReason.None || IsSmallBusiness(data))
            return new GermanPdfOnlyRule(GermanPdfOnlyStatus.NotRequired, reason, from, over);
        return new GermanPdfOnlyRule(issueDate.Date < from ? GermanPdfOnlyStatus.AllowedUntil : GermanPdfOnlyStatus.NotAllowed, reason, from, over);
    }

    /// <summary>True when the invoice window should warn that PDF only isn't allowed for this invoice.</summary>
    public static bool WarnsOnPdfOnly(CompanyData data, Customer? customer, DateTime issueDate, decimal total, string? currency, GermanEInvoiceFormat chosen) =>
        chosen == GermanEInvoiceFormat.PdfOnly && PdfOnly(data, customer, issueDate, total, currency).Status == GermanPdfOnlyStatus.NotAllowed;

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string AllowedUnderThresholdText = "Allowed for this customer until {0}, because your turnover in 2026 was not over EUR 800,000.";
    public const string AllowedTransitionText = "Allowed for this customer until {0}, while the change to e-invoices is phased in.";
    public const string NotAllowedText = "Not allowed for this customer since {0}: invoices to German businesses have to be e-invoices.";
    public const string ConsumerText = "Enough for a private customer, who doesn't need an e-invoice.";
    public const string AbroadText = "Enough for a customer outside Germany, who doesn't need a German e-invoice.";
    public const string SmallAmountText = "Enough for an invoice up to EUR 250 in all.";
    public const string SmallBusinessText = "Enough for a small business under § 19 UStG, which doesn't have to send e-invoices.";
    public const string WarningTitle = "This invoice has to be an e-invoice";
    public const string WarningText = "{0} is a German business, and since {1} your invoices to German businesses have to be e-invoices. Choose ZUGFeRD or XRechnung for this customer.";

    /// <summary>The line under the PDF-only choice, untranslated, with the date to put in it when it has one.</summary>
    public static (string Text, DateTime? Date) PdfOnlyLine(CompanyData data, GermanPdfOnlyRule rule) => rule.Status switch
    {
        GermanPdfOnlyStatus.NotAllowed => (NotAllowedText, rule.DutyFrom),
        GermanPdfOnlyStatus.AllowedUntil => (rule.OverThreshold ? AllowedTransitionText : AllowedUnderThresholdText, rule.LastAllowedDay),
        _ => rule.Reason switch
        {
            GermanPdfReason.Consumer => (ConsumerText, null),
            GermanPdfReason.Abroad => (AbroadText, null),
            GermanPdfReason.SmallAmount => (SmallAmountText, null),
            _ => IsSmallBusiness(data) ? (SmallBusinessText, null) : (ConsumerText, null)
        }
    };
}
