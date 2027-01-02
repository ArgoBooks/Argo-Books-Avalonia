using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Invoices page in a country with official e-invoicing: the tax system's column, the banners for rejections and deadlines, and the Correct button on locked rows.</summary>
public partial class InvoicesPageViewModel
{
    [ObservableProperty]
    private bool _showsEInvoiceColumn;

    [ObservableProperty]
    private string _eInvoiceColumnTitle = string.Empty;

    [ObservableProperty]
    private bool _hasEInvoiceRejectionBanner;

    [ObservableProperty]
    private string _eInvoiceRejectionTitle = string.Empty;

    [ObservableProperty]
    private string _eInvoiceRejectionText = string.Empty;

    [ObservableProperty]
    private bool _hasEInvoiceDeadlineBanner;

    [ObservableProperty]
    private string _eInvoiceDeadlineTitle = string.Empty;

    [ObservableProperty]
    private string _eInvoiceDeadlineText = string.Empty;

    private EInvoiceDocumentRef? _rejectedToShow;
    private EInvoiceDocumentRef? _deadlineToShow;

    /// <summary>The time the deadline banner compares against, which tests fix.</summary>
    internal Func<DateTime> EInvoiceNow { get; set; } = () => DateTime.UtcNow;

    private void LoadEInvoicing(CompanyData? data)
    {
        LoadFrance(data);
        ShowsEInvoiceColumn = EInvoiceAttention.Shows(data);
        ColumnWidths.FitPesoAmounts(Core.Services.Colombia.ColombiaRelease.IsOn(data));
        ColumnWidths.FitFbrNumbers(Core.Services.Pakistan.PakistanRelease.IsOn(data));
        ColumnWidths.ShowEInvoiceColumn(ShowsEInvoiceColumn);
        if (!ShowsEInvoiceColumn || data == null || EInvoiceCountries.For(data) is not { } country)
        {
            HasEInvoiceRejectionBanner = false;
            HasEInvoiceDeadlineBanner = false;
            _rejectedToShow = _deadlineToShow = null;
            return;
        }

        var system = country == EInvoiceCountry.France && FranceModule.Settings(data) is { } france
            ? FrenchPlatforms.For(france.Platform).Name
            : EInvoiceCountries.SystemName(country);
        EInvoiceColumnTitle = system;

        var bySystem = EInvoiceAttention.RejectedBySystem(data);
        var byCustomer = EInvoiceAttention.RejectedByCustomer(data);
        _rejectedToShow = bySystem.FirstOrDefault() ?? byCustomer.FirstOrDefault();
        HasEInvoiceRejectionBanner = _rejectedToShow != null;
        if (bySystem.Count > 0)
        {
            EInvoiceRejectionTitle = bySystem.Count == 1
                ? "1 invoice was rejected by {0}".TranslateFormat(EInvoiceCountries.Authority(country))
                : "{0} invoices were rejected by {1}".TranslateFormat(bySystem.Count, EInvoiceCountries.Authority(country));
            // SUNAT never takes a number twice, so a Peruvian comprobante goes again under the next one.
            EInvoiceRejectionText = country == EInvoiceCountry.Peru
                ? "Open it to see what to fix. Argo sends it again under the next number of its series when you save.".Translate()
                : "Open it to see what to fix. Argo sends it again with the same number when you save.".Translate();
        }
        else if (byCustomer.Count > 0 && country == EInvoiceCountry.Chile)
        {
            EInvoiceRejectionTitle = byCustomer.Count == 1
                ? "1 factura was claimed by the buyer".Translate()
                : "{0} facturas were claimed by their buyers".TranslateFormat(byCustomer.Count);
            EInvoiceRejectionText = "Open it to see why. Cancel it with a nota de crédito that cites it.".Translate();
        }
        else if (byCustomer.Count > 0)
        {
            EInvoiceRejectionTitle = byCustomer.Count == 1
                ? "1 invoice was rejected by the customer".Translate()
                : "{0} invoices were rejected by customers".TranslateFormat(byCustomer.Count);
            EInvoiceRejectionText = "Open it to see why. Put it right with a corrective invoice.".Translate();
        }

        var due = EInvoiceAttention.DeadlinesDue(data, EInvoiceNow());
        _deadlineToShow = due.FirstOrDefault(d => d.Record.Status != EInvoiceStatus.Rejected) ?? due.FirstOrDefault();
        HasEInvoiceDeadlineBanner = _deadlineToShow != null;
        if (_deadlineToShow is { Record.Deadline: { } deadline } first)
        {
            var by = EInvoiceTexts.Stamp(deadline);
            EInvoiceDeadlineTitle = due.Count == 1
                ? "Invoice {0} has to reach {1} by {2}".TranslateFormat(first.Number, system, by)
                : "{0} invoices have to reach {1} soon, the first by {2}".TranslateFormat(due.Count, system, by);
            EInvoiceDeadlineText = deadline <= EInvoiceNow()
                ? "The time to send it has passed. Send it as soon as you can.".Translate()
                : first.Record.Status == EInvoiceStatus.Exported
                    ? "Upload the file to {0}, then mark it sent.".TranslateFormat(system)
                    : "Open it to send it, or fix what stopped it.".Translate();
        }
    }

    /// <summary>The row's e-invoicing cell, or null when the invoice never went through e-invoicing.</summary>
    private EInvoiceCell? EInvoiceCellFor(Invoice invoice, Customer? customer) =>
        ShowsEInvoiceColumn && invoice.EInvoice is { } record ? EInvoiceCell.For(record, customer) : null;

    [RelayCommand]
    private void ShowRejectedEInvoice() => OpenEInvoiceDocument(_rejectedToShow);

    [RelayCommand]
    private void ShowEInvoiceDeadline() => OpenEInvoiceDocument(_deadlineToShow);

    private void OpenEInvoiceDocument(EInvoiceDocumentRef? document)
    {
        if (document == null || App.CompanyManager?.CompanyData is not { } data || App.EInvoiceDetailsModalViewModel is not { } details)
            return;
        if (document.Kind == EInvoiceDocumentKind.Invoice && data.GetInvoice(document.DocumentId) is { } invoice)
            details.Open(invoice);
        else if (Core.Services.CorrectionNotes.All(data).FirstOrDefault(n => n.Id == document.DocumentId) is { } note)
            details.Open(note);
    }

    /// <summary>Opens what the tax system said about the invoice.</summary>
    [RelayCommand]
    private void OpenEInvoiceDetails(InvoiceDisplayItem? item)
    {
        if (item?.EInvoice != null && App.CompanyManager?.CompanyData?.GetInvoice(item.Id) is { } invoice)
            App.EInvoiceDetailsModalViewModel?.Open(invoice);
    }

    /// <summary>Opens the corrective window for an invoice the tax system holds, which can't be edited or deleted.</summary>
    [RelayCommand]
    private async Task CorrectInvoice(InvoiceDisplayItem? item)
    {
        if (item == null || IsSampleCompany || App.CompanyManager?.CompanyData?.GetInvoice(item.Id) is not { } invoice
            || !EInvoiceCorrections.CanCorrect(invoice))
            return;
        await App.OpenCorrectiveWindowAsync(invoice);
    }
}

/// <summary>What an invoice row shows in the tax system's column.</summary>
public sealed class EInvoiceCell
{
    public string StatusText { get; init; } = string.Empty;

    /// <summary>The tax system's number, or the code and meaning of what went wrong.</summary>
    public string? Line { get; init; }

    public EInvoiceChip Chip { get; init; }

    /// <summary>True when the tax system holds the invoice, so the row offers Correct instead of Delete.</summary>
    public bool IsLocked { get; init; }

    public bool HasLine => !string.IsNullOrWhiteSpace(Line);
    public bool IsOk => Chip == EInvoiceChip.Ok;
    public bool IsWaiting => Chip == EInvoiceChip.Waiting;
    public bool IsFailed => Chip == EInvoiceChip.Failed;
    public bool IsNeutral => Chip == EInvoiceChip.Neutral;

    public static EInvoiceCell For(EInvoiceRecord record, Customer? customer) => new()
    {
        StatusText = EInvoiceTexts.ListStatus(record, customer),
        Line = EInvoiceTexts.ListLine(record),
        Chip = EInvoiceTexts.ChipFor(record),
        IsLocked = record.IsLocked
    };
}
