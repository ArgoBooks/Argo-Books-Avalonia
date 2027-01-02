using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Services;

public static partial class HistoryFields
{
    /// <summary>An invoice template's settings. Its logo, signature and payment instructions are compared apart, by <see cref="Picture"/> and <see cref="ChangedOnly"/>.</summary>
    public static readonly HistoryFields<InvoiceTemplate> InvoiceTemplate = new HistoryFields<InvoiceTemplate>()
        .Text("Template name", t => t.Name)
        .Text("Base Template", t => Words(t.BaseTemplate))
        .YesNo("Set as default template", t => t.IsDefault)
        .Text("Primary Color", t => t.PrimaryColor)
        .Text("Secondary Color", t => t.SecondaryColor)
        .Text("Accent Color", t => t.AccentColor)
        .Text("Header Color", t => t.HeaderColor)
        .Text("Text Color", t => t.TextColor)
        .Text("Background", t => t.BackgroundColor)
        .Text("Font Family", t => t.FontFamily)
        .Number("Logo Width (px)", t => t.LogoWidth)
        .Text("Header Text", t => t.HeaderText)
        .Text("Footer Text", t => t.FooterText)
        .Text("Default Notes", t => t.DefaultNotes)
        .YesNo("Show logo on invoice", t => t.ShowLogo)
        .YesNo("Show company address", t => t.ShowCompanyAddress)
        .YesNo("Show company phone", t => t.ShowCompanyPhone)
        .YesNo("Show company city", t => t.ShowCompanyCity)
        .YesNo("Show company province / state", t => t.ShowCompanyProvinceState)
        .YesNo("Show company country", t => t.ShowCompanyCountry)
        .YesNo("Show tax breakdown", t => t.ShowTaxBreakdown)
        .YesNo("Show payment instructions", t => t.ShowPaymentInstructions)
        .Text("Copy label", t => Words(t.CopyLabel))
        .YesNo("Round the total to whole rupees", t => t.RoundToWholeRupees)
        .YesNo("Show UPI QR code", t => t.ShowUpiQr)
        .YesNo("Show QR Platba code", t => t.ShowQrPlatba)
        .YesNo("Print the invoice in Czech", t => t.PrintInCzech);

    public static readonly HistoryFields<RecurringInvoice> RecurringInvoice = new HistoryFields<RecurringInvoice>()
        .Text("Customer", s => Customer(s.CustomerId))
        .Text("Frequency", s => FrequencyName(s.Frequency))
        .Date("Start date", s => s.StartDate)
        .Date("End date", s => s.EndDate)
        .Date("Next Invoice", s => s.NextInvoiceDate)
        .Text("Status", s => Words(s.Status));

    /// <summary>A recurring expense or revenue schedule, with the amount, counterparty, product and tax code of the entries it makes.</summary>
    public static readonly HistoryFields<RecurringTransaction> RecurringSchedule = new HistoryFields<RecurringTransaction>(
            s => s.Template?.OriginalCurrency is { Length: > 0 } currency ? currency : CurrencyService.CurrentCurrencyCode)
        .Text("Product / Service", s => Product(s.Template?.LineItems.FirstOrDefault()?.ProductId))
        .Text("Supplier", s => s.Type == CategoryType.Revenue ? null : Supplier(s.ExpenseTemplate?.SupplierId))
        .Text("Customer", s => s.Type == CategoryType.Revenue ? Customer(s.RevenueTemplate?.CustomerId) : null)
        .Field("Amount", (s, c) => s.Template is { } template ? Money(template.Amount, c) : null)
        .Text("Tax code", s => TaxCode(s.Template?.TaxCodeId))
        .Text("Frequency", s => FrequencyName(s.Frequency))
        .Date("Starts", s => s.StartDate)
        .Date("Ends", s => s.EndDate)
        .Date("Next date", s => s.NextDate)
        .Text("Status", s => Words(s.Status))
        .Text("Skipped", s => string.Join(", ", s.SkippedDates.Order().Select(d => DateFormatService.Format(d))));

    /// <summary>A return as the Record Return window sets it, in its transaction's currency. Null is a return not recorded.</summary>
    public static readonly HistoryFields<Return?> ReturnRecord = new HistoryFields<Return?>(r => EntryCurrency(r?.OriginalTransactionId))
        .Text("Status", r => r == null ? string.Empty : Words(r.Status))
        .Date("Return Date", r => r?.ReturnDate)
        .Lines("Items", r => r?.Items ?? [], i => Product(i.ProductId), new HistoryFields<ReturnItem>()
            .Number("Qty", i => i.Quantity)
            .Text("Reason", i => i.Reason))
        .Field("Refund Amount", (r, c) => r == null ? null : Money(r.RefundAmount, c))
        .Field("Restocking fee", (r, c) => r == null ? null : Money(r.RestockingFee, c))
        .Text("Refund the shipping", r => r == null ? null : r.IncludesShipping ? "Yes" : "No")
        .Text("Refund the fee", r => r == null ? null : r.IncludesFee ? "Yes" : "No")
        .Text("Stock moved", r => r == null ? null : r.Restocked ? "Yes" : "No")
        .Text("Notes", r => r?.Notes);

    /// <summary>A lost or damaged record. Null is an item not marked lost or damaged.</summary>
    public static readonly HistoryFields<LostDamaged?> LossRecord = new HistoryFields<LostDamaged?>()
        .Text("Product", l => l == null ? null : Product(l.ProductId))
        .Number("Qty", l => l?.Quantity)
        .Text("Reason", l => l == null ? null : Words(l.Reason))
        .Date("Date discovered", l => l?.DateDiscovered)
        .Text("Insurance claim", l => l == null ? null : l.InsuranceClaim ? "Yes" : "No")
        .Text("Notes", l => l?.Notes);

    /// <summary>The changes of a step that marks items lost or damaged, or takes the marks off, one record at a time.</summary>
    public static Dictionary<string, FieldChange> Losses(IEnumerable<LostDamaged> records, bool added) =>
        ForEach(records.Select(l => (l.Id, added ? LossRecord.Changes((LostDamaged?)null, l) : LossRecord.Changes(l, (LostDamaged?)null))));

    private static string EntryCurrency(string? transactionId) =>
        Data?.Revenues.FirstOrDefault(r => r.Id == transactionId)?.OriginalCurrency
        ?? Data?.Expenses.FirstOrDefault(e => e.Id == transactionId)?.OriginalCurrency
        ?? Data?.Settings.Localization.Currency
        ?? "USD";

    /// <summary>Adds a picture, such as a logo or a photo, that was added, replaced or taken away. The history names it rather than holding it.</summary>
    public static void Picture(Dictionary<string, FieldChange> changes, string label, string? before, string? after)
    {
        if ((before ?? string.Empty) == (after ?? string.Empty))
            return;
        changes[label] = new FieldChange
        {
            OldValue = string.IsNullOrEmpty(before) ? string.Empty : label,
            NewValue = string.IsNullOrEmpty(after) ? string.Empty : $"New {label.ToLowerInvariant()}"
        };
    }

    public static void Picture(Dictionary<string, FieldChange> changes, string label, byte[]? before, byte[]? after) =>
        Picture(changes, label, before == null ? null : Convert.ToBase64String(before), after == null ? null : Convert.ToBase64String(after));

    private static string FrequencyName(Frequency frequency) => frequency switch
    {
        Frequency.Weekly => "Weekly",
        Frequency.BiWeekly => "Every two weeks",
        Frequency.Monthly => "Monthly",
        Frequency.Quarterly => "Quarterly",
        _ => "Annually"
    };
}
