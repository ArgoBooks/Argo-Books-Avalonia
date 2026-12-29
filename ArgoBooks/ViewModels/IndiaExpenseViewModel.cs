using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Localization;
using ArgoBooks.Core.Models.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A line of the reverse-charge card: what it is, and the amount or words beside it.</summary>
public sealed record ReverseChargeRow(string Label, string Value);

/// <summary>The India fields of the expense form: the supplier's invoice number, and the card for a purchase whose GST the business pays itself.</summary>
/// <param name="form">The purchase as the form now stands, with the GST details it was saved with.</param>
public partial class IndiaExpenseViewModel(Func<Expense> form) : ObservableObject
{
    private string _openedNumber = string.Empty;

    /// <summary>Whether the company is Indian, which is when the form asks for the supplier's invoice number.</summary>
    [ObservableProperty]
    private bool _isShown;

    [ObservableProperty]
    private string _supplierInvoiceNumber = string.Empty;

    /// <summary>Whether the purchase carries GST the business pays itself.</summary>
    [ObservableProperty]
    private bool _showCard;

    [ObservableProperty]
    private string _intro = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<ReverseChargeRow> _rows = [];

    /// <summary>Which return the tax is paid with, and whether it comes back as credit.</summary>
    [ObservableProperty]
    private string _payNote = string.Empty;

    /// <summary>The numbers of the self-invoice and payment voucher, or the ones they will take.</summary>
    [ObservableProperty]
    private string _documents = string.Empty;

    [ObservableProperty]
    private bool _showDocuments;

    [ObservableProperty]
    private bool _canViewSelfInvoice;

    [ObservableProperty]
    private bool _canViewPaymentVoucher;

    /// <summary>Whether the supplier's invoice number differs from how the form opened.</summary>
    public bool HasChanges => IsShown && SupplierInvoiceNumber.Trim() != _openedNumber;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>Fills the fields from the expense the form opened on, or empties them for a new one.</summary>
    public void Load(Expense? expense)
    {
        IsShown = IndiaCompany.Is(Data);
        _openedNumber = expense?.Gst?.SupplierInvoiceNumber ?? string.Empty;
        SupplierInvoiceNumber = _openedNumber;
        Refresh();
    }

    /// <summary>The GST details to save: <paramref name="current"/> with the supplier's invoice number as typed.</summary>
    public ExpenseGst? GstToSave(ExpenseGst? current)
    {
        if (!IsShown)
            return current;
        var number = SupplierInvoiceNumber.Trim();
        var gst = (current ?? new ExpenseGst()) with { SupplierInvoiceNumber = number.Length > 0 ? number : null };
        return gst.IsEmpty ? null : gst;
    }

    /// <summary>Works the card out again from the form as it stands.</summary>
    public void Refresh()
    {
        var data = Data;
        var registration = IsShown && data != null ? IndiaCompany.GstRegistration(data) : null;
        var expense = registration != null ? form() : null;
        var parts = expense != null ? ReverseChargePurchases.GstParts(expense) : [];
        ShowCard = parts.Count > 0;
        if (!ShowCard)
            return;

        var supplier = expense!.SupplierId is { } id ? data!.GetSupplier(id) : null;
        var currency = string.IsNullOrEmpty(expense.OriginalCurrency) ? "INR" : expense.OriginalCurrency;
        Intro = supplier is { Name.Length: > 0 }
            ? "You pay the GST on this purchase, not {0}.".TranslateFormat(supplier.Name)
            : "You pay the GST on this purchase, not the supplier.".Translate();

        var state = ReverseChargePurchases.HomeState(data!);
        var rows = new List<ReverseChargeRow>();
        if (supplier?.India?.ReverseCharge is { } supply)
            rows.Add(new ReverseChargeRow("What they supply".Translate(), SupplyText(supply)));
        rows.Add(new ReverseChargeRow("Taxable value".Translate(), MoneyFormat.Number(ReverseChargePurchases.Taxable(expense), currency)));
        rows.AddRange(parts.Select(p => new ReverseChargeRow(
            $"{ReverseChargePurchases.PartName(p, state)} {IndiaFieldText.Percent(p.Percent)}", MoneyFormat.Number(p.Amount, currency))));
        Rows = rows;
        PayNote = PayNoteFor(registration!, ReverseChargePurchases.TaxPoint(data!, expense));
        ShowDocumentNumbers(data!, expense);
    }

    private void ShowDocumentNumbers(CompanyData data, Expense expense)
    {
        var selfInvoice = ReverseChargePurchases.NeedsSelfInvoice(data, expense)
            ? ReverseChargePurchases.NumberFor(data, expense, IndiaDocumentKind.SelfInvoice, expense.Date.Date)
            : null;
        var voucher = ReverseChargePurchases.NeedsPaymentVoucher(data, expense)
            ? ReverseChargePurchases.NumberFor(data, expense, IndiaDocumentKind.PaymentVoucher, ReverseChargePurchases.PaidOn(expense))
            : null;
        // An unpaid bill gets its payment voucher on the day it is paid.
        var voucherLater = voucher == null && !expense.IsPaid && ReverseChargePurchases.MakesDocuments(data, expense)
            && DocumentNumbering.For(data) != null;

        CanViewSelfInvoice = selfInvoice != null;
        CanViewPaymentVoucher = voucher != null;
        Documents = (selfInvoice, voucher) switch
        {
            ({ } si, { } pv) => "Self-invoice {0} · Payment voucher {1}".TranslateFormat(si, pv),
            ({ } si, null) when voucherLater => "Self-invoice {0} · Payment voucher when you pay".TranslateFormat(si),
            ({ } si, null) => "Self-invoice {0}".TranslateFormat(si),
            (null, { } pv) => "Payment voucher {0}".TranslateFormat(pv),
            _ when voucherLater => "Payment voucher when you pay".Translate(),
            _ => string.Empty
        };
        ShowDocuments = Documents.Length > 0;
    }

    /// <summary>What the supplier supplies, with the SAC heading it falls under when there is one.</summary>
    private static string SupplyText(ReverseChargeSupply supply)
    {
        var label = supply switch
        {
            ReverseChargeSupply.ShopRent => "Rent of a shop or office".Translate(),
            ReverseChargeSupply.LegalServices => "Legal services from an advocate".Translate(),
            ReverseChargeSupply.GoodsTransport => "Goods transport (GTA)".Translate(),
            ReverseChargeSupply.SecurityServices => "Security services".Translate(),
            ReverseChargeSupply.DirectorServices => "Services from a director".Translate(),
            _ => "Other reverse-charge services".Translate()
        };
        return ReverseChargePurchases.SacFor(supply) is { } sac ? "{0} · SAC {1}".TranslateFormat(label, sac) : label;
    }

    /// <summary>The return the tax due on <paramref name="due"/> is paid with: a composition dealer's CMP-08, or the GSTR-3B for the month or quarter.</summary>
    private static string PayNoteFor(TaxRegistration registration, DateTime due)
    {
        var culture = CultureInfo.CurrentCulture;
        var quarterStart = new DateTime(due.Year, (due.Month - 1) / 3 * 3 + 1, 1);
        var quarter = "{0} to {1}".TranslateFormat(quarterStart.ToString("MMMM", culture), quarterStart.AddMonths(2).ToString("MMMM yyyy", culture));
        if (IndiaCompany.IsComposition(registration))
            return "You pay this in cash with CMP-08 for {0}. Under composition you can't claim it back as credit.".TranslateFormat(quarter);
        return registration.Frequency == SalesTaxFrequency.Quarterly
            ? "You pay this in cash with the GSTR-3B for {0}, and claim it back as credit in the same return.".TranslateFormat(quarter)
            : "You pay this in cash with {0}'s GSTR-3B, and claim it back as credit in the same return.".TranslateFormat(due.ToString("MMMM", culture));
    }

    [RelayCommand]
    private Task ViewSelfInvoiceAsync() => ViewAsync(IndiaDocumentKind.SelfInvoice);

    [RelayCommand]
    private Task ViewPaymentVoucherAsync() => ViewAsync(IndiaDocumentKind.PaymentVoucher);

    /// <summary>Opens the self-invoice or payment voucher in the browser, numbered as it is or will be once saved.</summary>
    private async Task ViewAsync(IndiaDocumentKind kind)
    {
        try
        {
            if (Data is not { } data)
                return;
            var expense = form();
            var date = kind == IndiaDocumentKind.SelfInvoice ? expense.Date.Date : ReverseChargePurchases.PaidOn(expense);
            if (ReverseChargePurchases.NumberFor(data, expense, kind, date) is not { } number
                || ReverseChargePurchases.DocumentHtml(data, expense, kind, number, date) is not { } html)
                return;
            await InvoicePreviewService.PreviewInBrowserAsync(html, number.Replace('/', '-'));
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.UI, "IndiaExpense.View");
        }
    }
}
