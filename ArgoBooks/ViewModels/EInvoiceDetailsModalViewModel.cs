using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A footer button of the e-invoice details window; <see cref="Key"/> says what it does.</summary>
public sealed record EInvoiceAction(string Key, string Text, bool IsPrimary);

/// <summary>A line of the invoice summary on the left of the details window.</summary>
public sealed record EInvoiceLineRow(string Item, string Quantity, string Price, string Total);

/// <summary>A step in what happened between the document and the tax system.</summary>
public sealed record EInvoiceHistoryRow(string Time, string Text, EInvoiceHistoryState State)
{
    public bool IsDone => State == EInvoiceHistoryState.Done;
    public bool IsWaiting => State == EInvoiceHistoryState.Waiting;
    public bool IsFailed => State == EInvoiceHistoryState.Failed;
}

/// <summary>One thing the tax system, the customer or Argo's checks found wrong, with what to do about it.</summary>
public sealed class EInvoiceProblemRow
{
    public string Meaning { get; init; } = string.Empty;
    public string Code { get; init; } = string.Empty;
    public string? SystemText { get; init; }
    public List<string> WhatToDo { get; init; } = [];
    public string? FixText { get; init; }
    public EInvoiceFieldRef? Field { get; init; }

    public bool HasCode => !string.IsNullOrWhiteSpace(Code);
    public bool HasSystemText => !string.IsNullOrWhiteSpace(SystemText);
    public bool HasWhatToDo => WhatToDo.Count > 0;
    public bool HasFix => FixText != null;
}

/// <summary>A reason NAV accepts for a technical annulment.</summary>
public sealed record EInvoiceAnnulCode(string Code, string Text)
{
    public override string ToString() => Text;
}

/// <summary>What SdI's receipt said, as the owner picks it when typing the receipt in.</summary>
public sealed record SdiOutcomeChoice(SdiTypedOutcome Outcome, string Text)
{
    public override string ToString() => Text;
}

/// <summary>The e-invoice details window: the document on the left, and on the right where it stands with the tax system, its identifiers, QR code, history and any rejection, with the actions its state allows.</summary>
public partial class EInvoiceDetailsModalViewModel : ViewModelBase
{
    public const string OpenNotice = "OpenNotice";
    public const string FixTarget = "FixTarget";
    public const string FixAndSend = "FixAndSend";
    public const string SendAgain = "SendAgain";
    public const string Correct = "Correct";
    public const string DownloadFile = "DownloadFile";
    public const string DownloadUpo = "DownloadUpo";
    public const string DownloadAcuse = "DownloadAcuse";
    public const string PrintAgain = "PrintAgain";
    public const string RefundCreditNote = "RefundCreditNote";
    public const string Annul = "Annul";
    public const string CheckAnnulment = "CheckAnnulment";
    public const string CheckMailbox = "CheckMailbox";
    public const string AddReceipt = "AddReceipt";
    public const string MarkSent = "MarkSent";
    public const string GermanFile = "GermanFile";
    public const string UaeSend = "UaeSend";
    public const string SavePdf = "SavePdf";
    public const string Close = "Close";

    private readonly Func<DateTime> _now;
    private CompanyData? _data;
    private Invoice? _invoice;
    private CorrectionNote? _note;
    private Customer? _customer;

    public EInvoiceDetailsModalViewModel() : this(() => DateTime.UtcNow)
    {
    }

    /// <param name="now">The time the window stamps receipts and annulments with, which tests fix.</param>
    public EInvoiceDetailsModalViewModel(Func<DateTime> now)
    {
        _now = now;
    }

    /// <summary>Saves a file the owner downloads; returns false when they cancel.</summary>
    internal Func<string, byte[], Task<bool>> SaveFile { get; set; } = SaveWithPickerAsync;

    /// <summary>Opens a file the tax system sent in the app the computer uses for it.</summary>
    internal Func<string, byte[], Task> OpenFile { get; set; } = OpenWithSystemAsync;

    /// <summary>Asks the owner for a receipt file; null when they cancel.</summary>
    internal Func<Task<(string Name, byte[] Content)?>> PickReceipt { get; set; } = PickWithPickerAsync;

    internal Func<string, Task<bool>> CopyText { get; set; } = App.CopyToClipboardAsync;

    /// <summary>Prints a page to a PDF; null where this computer can't.</summary>
    internal Func<string, Task<byte[]?>> PrintPdf { get; set; } = InvoicePdfService.PdfAsync;

    /// <summary>Sends what was queued; tests replace it so nothing leaves the machine.</summary>
    internal Func<Task> RunOutbox { get; set; } = () => App.RunEInvoiceOutboxAsync();

    internal Func<CompanyData, Task<EInvoiceOutboxPass>> CheckMailboxNow { get; set; } =
        data => ItalyPecRoute.CheckMailboxNowAsync(data, App.EInvoiceOutbox);

    internal Func<CompanyData, EInvoiceRecord, string, string, string, Task<NavAnnulmentResult>> RequestAnnulment { get; set; } =
        (data, record, number, code, reason) => NavRoute.For(data).RequestAnnulmentAsync(record, number, code, reason, CancellationToken.None);

    internal Func<CompanyData, EInvoiceRecord, DateTime, Task<NavAnnulmentResult>> CheckAnnulmentNow { get; set; } =
        (data, record, issuedOn) => NavRoute.For(data).CheckAnnulmentAsync(record, issuedOn, CancellationToken.None);

    internal Func<string, Bitmap?> RenderQr { get; set; } = payload =>
    {
        try
        {
            return new QrImageService().RenderBitmap(payload);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    };

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    public ObservableCollection<EInvoiceField> SummaryFields { get; } = [];
    public ObservableCollection<EInvoiceLineRow> Lines { get; } = [];
    public ObservableCollection<EInvoiceField> Totals { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLockLine))]
    private string? _lockLine;

    public bool HasLockLine => !string.IsNullOrEmpty(LockLine);

    [ObservableProperty]
    private string _systemTitle = string.Empty;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOk), nameof(IsWaiting), nameof(IsFailed))]
    private EInvoiceChip _chip;

    public bool IsOk => Chip == EInvoiceChip.Ok;
    public bool IsWaiting => Chip == EInvoiceChip.Waiting;
    public bool IsFailed => Chip == EInvoiceChip.Failed;

    [ObservableProperty]
    private string _sentence = string.Empty;

    public ObservableCollection<EInvoiceField> Identifiers { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQr))]
    private string? _qrPayload;

    public bool HasQr => !string.IsNullOrEmpty(QrPayload);

    [ObservableProperty]
    private Bitmap? _qrImage;

    [ObservableProperty]
    private string _qrCaption = string.Empty;

    public ObservableCollection<EInvoiceHistoryRow> History { get; } = [];

    public ObservableCollection<EInvoiceProblemRow> Problems { get; } = [];

    [ObservableProperty]
    private bool _hasProblems;

    [ObservableProperty]
    private string _problemsHeading = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDeadlineLine))]
    private string? _deadlineLine;

    public bool HasDeadlineLine => !string.IsNullOrEmpty(DeadlineLine);

    public ObservableCollection<EInvoiceAction> Actions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    public bool HasMessage => !string.IsNullOrEmpty(Message);

    [ObservableProperty]
    private bool _isAnnulPanelOpen;

    public IReadOnlyList<EInvoiceAnnulCode> AnnulCodes { get; } =
    [
        new("ERRATIC_DATA", "The invoice's data was wrong".Translate()),
        new("ERRATIC_INVOICE_NUMBER", "The invoice number was wrong".Translate()),
        new("ERRATIC_INVOICE_ISSUE_DATE", "The issue date was wrong".Translate()),
        new("ERRATIC_ELECTRONIC_HASH_VALUE", "The electronic invoice's check value was wrong".Translate())
    ];

    [ObservableProperty]
    private EInvoiceAnnulCode? _selectedAnnulCode;

    [ObservableProperty]
    private string _annulReason = string.Empty;

    [ObservableProperty]
    private bool _isReceiptPanelOpen;

    public IReadOnlyList<SdiOutcomeChoice> ReceiptOutcomes { get; } =
    [
        new(SdiTypedOutcome.Delivered, "Delivered to the customer (RC)".Translate()),
        new(SdiTypedOutcome.NotDelivered, "Accepted, not delivered (MC)".Translate()),
        new(SdiTypedOutcome.Rejected, "Rejected (NS)".Translate())
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReceiptIsRejection))]
    private SdiOutcomeChoice? _selectedReceiptOutcome;

    public bool ReceiptIsRejection => SelectedReceiptOutcome?.Outcome == SdiTypedOutcome.Rejected;

    [ObservableProperty]
    private string _receiptSdiId = string.Empty;

    [ObservableProperty]
    private string _receiptErrorCodes = string.Empty;

    public EInvoiceRecord? Record => _note?.EInvoice ?? _invoice?.EInvoice;

    /// <summary>Opens the window on an invoice of the open company.</summary>
    public void Open(Invoice invoice)
    {
        if (App.CompanyManager?.CompanyData is { } data)
            Open(data, invoice);
    }

    public void Open(CompanyData data, Invoice invoice)
    {
        if (invoice.EInvoice == null)
            return;
        _data = data;
        _invoice = invoice;
        _note = null;
        Show();
    }

    /// <summary>Opens the window on a corrective document of the open company.</summary>
    public void Open(CorrectionNote note)
    {
        if (App.CompanyManager?.CompanyData is { } data)
            Open(data, note);
    }

    public void Open(CompanyData data, CorrectionNote note)
    {
        if (note.EInvoice == null)
            return;
        _data = data;
        _note = note;
        _invoice = data.GetInvoice(note.InvoiceId);
        Show();
    }

    private void Show()
    {
        Message = null;
        IsAnnulPanelOpen = false;
        IsBajaPanelOpen = false;
        IsReceiptPanelOpen = false;
        IsUploadIndexPanelOpen = false;
        IsFbrNumberPanelOpen = false;
        Refresh();
        if (!IsOpen)
            App.EInvoiceOutboxRan += OnOutboxRan;
        IsOpen = true;
    }

    private void OnOutboxRan(object? sender, EInvoiceOutboxPass pass)
    {
        if (IsOpen)
            Refresh();
    }

    [RelayCommand]
    private void CloseWindow()
    {
        App.EInvoiceOutboxRan -= OnOutboxRan;
        IsOpen = false;
        IsAnnulPanelOpen = false;
        IsBajaPanelOpen = false;
        IsReceiptPanelOpen = false;
        IsUploadIndexPanelOpen = false;
        IsFbrNumberPanelOpen = false;
    }

    /// <summary>Reads the document and its record again, after something changed it.</summary>
    public void Refresh()
    {
        if (_data == null || Record is not { } record)
            return;

        _customer = _data.GetCustomer(_note?.CustomerId ?? _invoice?.CustomerId ?? string.Empty);
        var country = record.Country;
        var currency = _invoice?.OriginalCurrency ?? "EUR";

        FillHeading(record, currency);
        FillSummary(record);
        FillLines(currency);
        FillTotals(country, currency);

        LockLine = EInvoiceTexts.LockLine(record, _customer);
        SystemTitle = EInvoiceTexts.SystemTitle(record, _customer);
        StatusText = EInvoiceTexts.Status(record, _customer);
        Chip = EInvoiceTexts.Chip(record);
        Sentence = EInvoiceTexts.Sentence(record, _customer);
        if (_note != null && country == EInvoiceCountry.Pakistan)
            FillPakistanNoteTexts(record);

        Identifiers.Clear();
        foreach (var field in EInvoiceTexts.Identifiers(record))
            Identifiers.Add(field);

        var payload = record.Ids.QrUrl ?? (record.Status == EInvoiceStatus.Accepted ? record.Ids.DianQrText : null)
            ?? (record.Country == EInvoiceCountry.Pakistan ? record.Ids.FbrInvoiceNumber : null);
        if (payload != QrPayload)
        {
            QrPayload = payload;
            QrImage = string.IsNullOrEmpty(payload) ? null : RenderQr(payload);
        }
        QrCaption = HasQr ? EInvoiceTexts.QrCaption(record) : string.Empty;

        FillHistory(record);
        FillPeruChile(record);
        FillProblems(record);
        FillActions(record);
        FillFrance(record);
    }

    private void FillHeading(EInvoiceRecord record, string currency)
    {
        if (_note != null)
        {
            var name = CorrectionDocuments.For(record.Country, _note.Correction ?? CorrectionKind.CreditPart).Name.Translate();
            Title = "{0} {1}".TranslateFormat(name, _note.Number);
            Subtitle = "{0} · {1}".TranslateFormat(CustomerShownName ?? string.Empty, CurrencyInfo.FormatAmount(_note.Total, currency));
            return;
        }

        var invoice = _invoice!;
        Title = record.Country != EInvoiceCountry.Brazil ? EInvoiceTexts.InvoiceWord(record) + " " + invoice.InvoiceNumber
            : record.Ids.NfseNumber is { } nfse ? "Invoice {0} Â· NFS-e nÂº {1}".TranslateFormat(invoice.InvoiceNumber, nfse)
            : "Invoice {0}".TranslateFormat(invoice.InvoiceNumber);
        var total = CurrencyInfo.FormatAmount(invoice.Total, currency);
        if (EInvoiceTexts.IsFiscalisedReceipt(record, _customer))
        {
            var paid = PaymentWords(invoice.EInvoiceDetails?.CroatiaPaymentMethod);
            Subtitle = paid == null
                ? "Consumer · {0}".TranslateFormat(total)
                : "Consumer · {0} · {1}".TranslateFormat(paid, total);
        }
        else
        {
            Subtitle = "{0} · {1}".TranslateFormat(CustomerShownName ?? "Unknown Customer".Translate(), total);
        }
    }

    private static string? PaymentWords(string? method) => method switch
    {
        "G" => "paid in cash".Translate(),
        "K" => "paid by card".Translate(),
        "T" => "paid by transfer".Translate(),
        "O" => "paid another way".Translate(),
        _ => null
    };

    private void FillSummary(EInvoiceRecord record)
    {
        SummaryFields.Clear();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                SummaryFields.Add(new EInvoiceField(label, value));
        }

        if (_note != null)
        {
            Add("Customer".Translate(), CustomerShownName);
            Add("Corrects".Translate(), _invoice?.InvoiceNumber);
            Add("Issue date".Translate(), DateFormatService.Format(_note.Date));
            if (record.Country == EInvoiceCountry.Pakistan)
                FillPakistanNoteSummary(Add);
            else
                Add("Reason".Translate(), _note.ReasonText);
            return;
        }

        var invoice = _invoice!;
        var details = invoice.EInvoiceDetails;
        if (EInvoiceTexts.IsFiscalisedReceipt(record, _customer))
        {
            var time = details?.IssueTime is { } t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : null;
            Add("Issued".Translate(), time == null
                ? DateFormatService.Format(invoice.IssueDate)
                : "{0} at {1}".TranslateFormat(DateFormatService.Format(invoice.IssueDate), time));
            if (details?.CroatiaOperatorOib is { Length: > 0 } oib)
            {
                var name = _data?.Settings.EInvoicing?.Croatia?.Operators.FirstOrDefault(o => o.Oib == oib)?.Name;
                Add("Operator".Translate(), name == null ? "OIB " + oib : "{0}, OIB {1}".TranslateFormat(name, oib));
            }
            if (details?.CroatiaPremises is { Length: > 0 } premises)
                Add("Premises and device".Translate(), "{0}, device {1}".TranslateFormat(premises, details.CroatiaDevice ?? "1"));
            Add("Payment".Translate(), details?.CroatiaPaymentMethod switch
            {
                "G" => "Cash".Translate(),
                "K" => "Card".Translate(),
                "T" => "Bank transfer".Translate(),
                "O" => "Other".Translate(),
                _ => null
            });
            return;
        }

        Add("Customer".Translate(), CustomerShownName);
        Add(record.Country == EInvoiceCountry.Pakistan ? PakistanTaxIdLabel(invoice) : EInvoiceTexts.TaxIdLabel(record.Country),
            record.Country == EInvoiceCountry.Colombia ? DianIds.Format(_customer?.TaxNumber) : _customer?.TaxNumber);
        Add("Issue date".Translate(), DateFormatService.Format(invoice.IssueDate));
        Add("Due date".Translate(), DateFormatService.Format(invoice.DueDate));
        if (record.Country == EInvoiceCountry.Italy)
        {
            var routing = _customer?.EInvoicing;
            if (!string.IsNullOrWhiteSpace(routing?.CodiceDestinatario))
                Add("Codice destinatario", routing.CodiceDestinatario);
            else
                Add("PEC", routing?.Pec);
        }
        if (record.Country == EInvoiceCountry.Brazil && invoice.Brazil is { } brazil)
        {
            var service = BrazilServices.Find(brazil.ServiceCode);
            Add("Service (cTribNac)".Translate(), service?.Label ?? brazil.ServiceCode);
            Add("Place of service".Translate(), BrazilCities.NameOf(brazil.PlaceCode));
            Add("ISS due in".Translate(), brazil.IssWithheld
                ? "{0}, withheld by the customer".TranslateFormat(BrazilCities.NameOf(brazil.IssCityCode))
                : BrazilCities.NameOf(brazil.IssCityCode));
        }
        if (record.Country == EInvoiceCountry.Mexico)
        {
            Add("Use of the CFDI (uso CFDI)".Translate(), Coded(details?.MexicoUsoCfdi, SatCatalogs.UseName));
            Add("Payment method (método de pago)".Translate(), Coded(details?.MexicoMetodoPago, SatCatalogs.PaymentMethodName));
            Add("Payment form (forma de pago)".Translate(), Coded(details?.MexicoFormaPago, SatCatalogs.PaymentFormName));
        }
        if (record.Country == EInvoiceCountry.Pakistan)
            FillPakistanSummary(record, invoice, Add);
        if (record.Country == EInvoiceCountry.Colombia)
        {
            var credit = invoice.DueDate.Date > invoice.IssueDate.Date;
            Add("Payment form (forma de pago)".Translate(), credit
                ? "Credit, {0} days".TranslateFormat((invoice.DueDate.Date - invoice.IssueDate.Date).Days)
                : "Cash (contado)".Translate());
            Add("Payment means (medio de pago)".Translate(), DianCodes.Named(DianCodes.PaymentMeans, details?.PaymentMeansCode ?? (credit ? "47" : "10")));
        }
    }

    private static string? Coded(string? code, Func<string?, string?> name) =>
        code == null ? null : name(code) is { } named ? $"{code} · {named}" : code;

    private void FillLines(string currency)
    {
        Lines.Clear();
        if (_note != null)
        {
            foreach (var line in _note.Lines)
                Lines.Add(new EInvoiceLineRow(line.Description, Number(line.Quantity), string.Empty, CurrencyInfo.FormatAmount(line.Taxable, currency)));
            return;
        }
        foreach (var line in _invoice!.LineItems.Where(l => !ItalyStampDuty.IsStampLine(l.Description)))
        {
            Lines.Add(new EInvoiceLineRow(line.Description, Number(line.Quantity),
                CurrencyInfo.FormatAmount(line.UnitPrice, currency), CurrencyInfo.FormatAmount(line.Subtotal, currency)));
        }
    }

    private static string Number(decimal value) => value.ToString("0.###", CultureInfo.CurrentCulture);

    private void FillTotals(EInvoiceCountry country, string currency)
    {
        Totals.Clear();
        var (netWord, vatWord, totalWord) = EInvoiceTexts.TotalWords(country);
        if (_note != null)
        {
            Totals.Add(new EInvoiceField(netWord, CurrencyInfo.FormatAmount(_note.Taxable, currency)));
            Totals.Add(new EInvoiceField(vatWord, CurrencyInfo.FormatAmount(_note.Tax, currency)));
            Totals.Add(new EInvoiceField(totalWord, CurrencyInfo.FormatAmount(_note.Total, currency)));
            if (_note.IrpfChange != 0 && _invoice?.Spain is { } corrected)
            {
                var change = Math.Abs(_note.IrpfChange);
                Totals.Add(new EInvoiceField($"Retención IRPF {corrected.IrpfRate.ToString("0.##", CultureInfo.CurrentCulture)}%", CurrencyInfo.FormatAmount(-change, currency)));
                Totals.Add(new EInvoiceField("Total a pagar", CurrencyInfo.FormatAmount(_note.Total - change, currency)));
            }
            return;
        }

        var invoice = _invoice!;
        if (country == EInvoiceCountry.Pakistan)
        {
            FillPakistanTotals(invoice, currency);
            return;
        }

        if (country == EInvoiceCountry.Brazil)
        {
            var withheld = invoice.Brazil is { IssWithheld: true } brazil ? brazil.IssAmount : 0m;
            Totals.Add(new EInvoiceField(netWord, CurrencyInfo.FormatAmount(invoice.Subtotal, currency)));
            if (withheld != 0)
            {
                var issRate = invoice.Brazil!.IssRate?.ToString("0.00", CultureInfo.CurrentCulture);
                Totals.Add(new EInvoiceField(issRate == null ? vatWord : $"{vatWord} {issRate}%", "−" + CurrencyInfo.FormatAmount(withheld, currency)));
            }
            Totals.Add(new EInvoiceField(totalWord, CurrencyInfo.FormatAmount(invoice.Subtotal - withheld, currency)));
            return;
        }
        var stamp = invoice.LineItems.Where(l => ItalyStampDuty.IsStampLine(l.Description)).Sum(l => l.Subtotal);
        var gross = invoice.Total - Math.Max(0m, invoice.SecurityDeposit);
        var rates = invoice.TaxParts.Select(p => p.Percent).Distinct().ToList();
        var rate = rates.Count == 1 ? rates[0] : rates.Count == 0 && invoice.TaxRate > 0 ? invoice.TaxRate : (decimal?)null;
        Totals.Add(new EInvoiceField(netWord, CurrencyInfo.FormatAmount(gross - invoice.TaxAmount - stamp, currency)));
        Totals.Add(new EInvoiceField(rate is { } r ? $"{vatWord} {r.ToString("0.##", CultureInfo.CurrentCulture)}%" : vatWord,
            CurrencyInfo.FormatAmount(invoice.TaxAmount, currency)));
        if (stamp != 0)
            Totals.Add(new EInvoiceField("Bollo", CurrencyInfo.FormatAmount(stamp, currency)));
        Totals.Add(new EInvoiceField(totalWord, CurrencyInfo.FormatAmount(gross, currency)));
        if (invoice.Spain is { IrpfAmount: > 0 } irpf)
        {
            Totals.Add(new EInvoiceField($"Retención IRPF {irpf.IrpfRate.ToString("0.##", CultureInfo.CurrentCulture)}%", CurrencyInfo.FormatAmount(-irpf.IrpfAmount, currency)));
            Totals.Add(new EInvoiceField("Total a pagar", CurrencyInfo.FormatAmount(gross - irpf.IrpfAmount, currency)));
        }
    }

    private void FillHistory(EInvoiceRecord record)
    {
        History.Clear();
        var entries = record.History.OrderBy(h => h.At).ToList();
        var stillWaiting = record.Status is EInvoiceStatus.Sending or EInvoiceStatus.WaitingToSend;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var now = stillWaiting && i == entries.Count - 1 && entry.State == EInvoiceHistoryState.Waiting;
            History.Add(new EInvoiceHistoryRow(now ? EInvoiceTexts.WaitingTime(record) : EInvoiceTexts.HistoryTime(entry.At),
                entry.Values is { Length: > 0 } values ? entry.Text.TranslateFormat(values) : entry.Text.Translate(), entry.State));
        }
    }

    private void FillProblems(EInvoiceRecord record)
    {
        Problems.Clear();
        var shows = record.Status is EInvoiceStatus.Rejected or EInvoiceStatus.RejectedByCustomer
            || record.Problems.Count > 0 && (!record.IsLocked || record.Country == EInvoiceCountry.Spain);
        if (shows)
        {
            foreach (var problem in record.Problems)
            {
                Problems.Add(new EInvoiceProblemRow
                {
                    Meaning = EInvoiceTexts.MeaningOf(problem),
                    Code = problem.Code,
                    SystemText = problem.SystemText,
                    WhatToDo = EInvoiceTexts.StepsOf(problem),
                    FixText = problem.Field is { } field && FixTextFor(field.Target) is { } text && record.Problems.Count > 1 ? text : null,
                    Field = problem.Field
                });
            }
        }
        HasProblems = Problems.Count > 0;
        ProblemsHeading = record.Status == EInvoiceStatus.RejectedByCustomer
            ? record.Chile?.IsClaimed == true ? "Why the buyer claimed it".Translate() : "Why the customer rejected it".Translate()
            : record.Status == EInvoiceStatus.Accepted ? record.Country switch
            {
                EInvoiceCountry.Spain => "What the AEAT found".Translate(),
                EInvoiceCountry.UnitedArabEmirates => "What the FTA found".Translate(),
                EInvoiceCountry.SaudiArabia => "What ZATCA found".Translate(),
                _ => "What {0} found".TranslateFormat(EInvoiceCountries.Authority(record.Country))
            }
            : EInvoiceAttention.StoppedByChecks(record) ? "What to fix".Translate() : "Why {0} rejected it".TranslateFormat(EInvoiceCountries.Authority(record.Country));

        DeadlineLine = null;
        if (record.Deadline is { } deadline && record.Status is EInvoiceStatus.Rejected or EInvoiceStatus.WaitingToSend or EInvoiceStatus.Exported)
        {
            var by = DateFormatService.Format(deadline.Kind == DateTimeKind.Utc ? deadline.ToLocalTime() : deadline);
            if (record.Status == EInvoiceStatus.Rejected && record.DecidedAt is { } decided && (deadline.Date - decided.Date).Days is var days and > 0)
                DeadlineLine = days == 1
                    ? "Send it again by {0}, 1 day after the rejection.".TranslateFormat(by)
                    : "Send it again by {0}, {1} days after the rejection.".TranslateFormat(by, days);
            else if (record.Status == EInvoiceStatus.Rejected)
                DeadlineLine = "Send it again by {0}.".TranslateFormat(by);
            else
                DeadlineLine = "It has to reach {0} by {1}.".TranslateFormat(EInvoiceCountries.SystemName(record.Country), by);
        }
    }

    /// <summary>The button that opens the window where a problem's field is put right, or null for a field on the document itself.</summary>
    private static string? FixTextFor(EInvoiceFieldTarget target) => target switch
    {
        EInvoiceFieldTarget.Customer => "Edit the customer".Translate(),
        EInvoiceFieldTarget.Company => "Edit company details".Translate(),
        EInvoiceFieldTarget.TaxCode => "Edit the tax code".Translate(),
        EInvoiceFieldTarget.Product => "Edit the product".Translate(),
        EInvoiceFieldTarget.Settings => "Open e-invoicing settings".Translate(),
        _ => null
    };

    private void FillActions(EInvoiceRecord record)
    {
        Actions.Clear();
        if (FillPeruChileActions(record))
            return;
        var system = EInvoiceCountries.SystemName(record.Country);
        var italy = record.Country == EInvoiceCountry.Italy;
        void Add(string key, string text, bool primary = false) => Actions.Add(new EInvoiceAction(key, text, primary));

        if (_invoice != null && record.Status is not (EInvoiceStatus.Rejected or EInvoiceStatus.NotNeeded)
            && (_note != null || Core.EInvoicing.Printing.GulfPdfFiles.Covers(record)))
            Add(SavePdf, "Save as PDF".Translate());

        switch (record.Status)
        {
            case EInvoiceStatus.Rejected:
                if (NoticeReceipt(record) != null)
                    Add(OpenNotice, "Open {0}'s notice".TranslateFormat(system));
                if (record.Problems.FirstOrDefault(p => p.Field != null && FixTextFor(p.Field.Target) != null) is { Field: { } field })
                    Add(FixTarget, FixTextFor(field.Target)!);
                if (_note != null)
                    Add(SendAgain, "Send again".Translate(), primary: true);
                else if (EInvoiceLock.ReopensForEditing(_invoice))
                    Add(FixAndSend, EInvoiceAttention.StoppedByChecks(record) ? "Fix it".Translate() : "Fix and send again".Translate(), primary: true);
                break;

            case EInvoiceStatus.RejectedByCustomer:
                if (DownloadOf(record) != null)
                    Add(DownloadFile, DownloadText(record));
                if (_note == null)
                    Add(Correct, CorrectText(record), primary: true);
                break;

            case EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered when _note == null && EInvoiceTexts.IsFiscalisedReceipt(record, _customer):
                Add(PrintAgain, "Print again".Translate());
                Add(RefundCreditNote, "Refund with a credit note".Translate(), primary: true);
                break;

            case EInvoiceStatus.Sending when record is { Country: EInvoiceCountry.Pakistan, AwaitsOwner: true }:
                AddPakistanNoAnswerActions(record, Add);
                break;

            case EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Pakistan:
                AddPakistanActions(record, Add);
                break;

            case EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Brazil:
                Add(PrintAgain, "Print DANFSe".Translate());
                if (DownloadOf(record) != null)
                    Add(DownloadFile, DownloadText(record));
                if (record.Ids.NfseCancelledAt == null && record.Ids.NfseReplacedBy == null)
                    Add(Correct, "Cancel or replace".Translate(), primary: true);
                break;

            case EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Mexico:
                if (record.Receipts.Any(r => r.Kind == CfdiCancellation.AcuseKind))
                    Add(DownloadAcuse, "Download acuse".Translate());
                if (DownloadOf(record) != null)
                    Add(DownloadFile, DownloadText(record));
                if (_note == null && CfdiCancellation.CancelledOn(record) == null)
                    Add(Correct, "Cancel or correct".Translate(), primary: true);
                break;

            case EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Colombia:
                if (DownloadOf(record) != null)
                    Add(DownloadFile, DownloadText(record));
                if (_note == null)
                    Add(Correct, "Issue a credit or debit note".Translate(), primary: true);
                break;

            case EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Spain:
                AddSpainActions(record, Add);
                break;

            case EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered:
                if (record.Receipts.Any(r => r.Kind == "UPO"))
                    Add(DownloadUpo, "Download UPO".Translate());
                if (DownloadOf(record) != null)
                    Add(DownloadFile, DownloadText(record));
                if (record.Country == EInvoiceCountry.Hungary && record.Status == EInvoiceStatus.Accepted)
                {
                    if (record.Ids.NavAnnulmentTransactionId != null)
                        Add(CheckAnnulment, "Check the annulment".Translate());
                    else
                        Add(Annul, "Annul in NAV".Translate());
                }
                if (_note == null)
                    Add(Correct, CorrectText(record), primary: true);
                break;

            case EInvoiceStatus.Sending:
                if (DownloadOf(record) != null)
                    Add(DownloadFile, DownloadText(record));
                if (italy && record.Route == EInvoiceRouteKind.Mailbox)
                    Add(CheckMailbox, "Check mailbox now".Translate());
                if (ItalyReceipts.CanAddReceipt(record) && record.Route == EInvoiceRouteKind.FileExport)
                    Add(AddReceipt, "Add SdI's receipt".Translate(), primary: true);
                break;

            case EInvoiceStatus.Exported:
                if (DownloadOf(record) != null)
                    Add(DownloadFile, DownloadText(record));
                if (ItalyReceipts.CanAddReceipt(record))
                    Add(AddReceipt, "Add SdI's receipt".Translate());
                if (ItalyReceipts.CanMarkSent(record))
                    Add(MarkSent, "Mark sent".Translate(), primary: true);
                break;

            case EInvoiceStatus.WaitingToSend:
                if (DownloadOf(record) != null)
                    Add(DownloadFile, DownloadText(record));
                if (record.Country == EInvoiceCountry.UnitedArabEmirates && _note == null && _invoice != null)
                    Add(UaeSend, "Check and send".Translate(), primary: true);
                break;
        }

        if (record.Country == EInvoiceCountry.Germany && _note == null && _invoice != null
            && record.Status is EInvoiceStatus.Accepted or EInvoiceStatus.NotNeeded)
            Add(GermanFile, "Save as e-invoice".Translate());

        AddRomaniaActions(record, Add);

        if (!Actions.Any(a => a.IsPrimary))
            Add(Close, "Close".Translate(), primary: true);
    }

    private static string CorrectText(EInvoiceRecord record) => record.Country switch
    {
        EInvoiceCountry.SaudiArabia => "Issue a credit or debit note".Translate(),
        EInvoiceCountry.UnitedArabEmirates => "Issue a credit note".Translate(),
        _ => "Make a corrective invoice".Translate()
    };

    private static string DownloadText(EInvoiceRecord record)
    {
        var extension = Path.GetExtension(DownloadOf(record)?.Name ?? string.Empty).TrimStart('.').ToUpperInvariant();
        return extension switch
        {
            "XML" or "JSON" or "PDF" => "Download {0}".TranslateFormat(extension),
            _ => "Download the file".Translate()
        };
    }

    // The receipt that carries the tax system's rejection, such as SdI's NS notice.
    private static EInvoiceReceipt? NoticeReceipt(EInvoiceRecord record) =>
        record.Receipts.Where(r => r.Content.Length > 0).OrderBy(r => r.At)
            .LastOrDefault(r => r.Kind == "NS" || record.Country != EInvoiceCountry.Italy);

    [RelayCommand]
    private async Task Run(EInvoiceAction? action)
    {
        if (action == null || _data == null || Record is not { } record)
            return;

        switch (action.Key)
        {
            case Close:
                CloseWindow();
                break;
            case DownloadFile when DownloadOf(record) != null:
                await SaveFileAsync(record);
                break;
            case DownloadUpo when record.Receipts.LastOrDefault(r => r.Kind == "UPO") is { } upo:
                await SaveFile(upo.FileName, upo.Content);
                break;
            case DownloadAcuse when record.Receipts.LastOrDefault(r => r.Kind == CfdiCancellation.AcuseKind) is { } acuse:
                await SaveFile(acuse.FileName, acuse.Content);
                break;
            case OpenNotice when NoticeReceipt(record) is { } notice:
                await OpenFile(notice.FileName, notice.Content);
                break;
            case FixTarget when record.Problems.FirstOrDefault(p => p.Field != null && FixTextFor(p.Field.Target) != null)?.Field is { } field:
                OpenFix(field);
                break;
            case FixAndSend when _invoice != null:
                CloseWindow();
                App.InvoiceModalsViewModel?.ContinueDraftInvoice(new InvoiceDisplayItem { Id = _invoice.Id });
                break;
            case SendAgain when _note != null && _invoice != null:
                await SendNoteAgainAsync(_data, _invoice, _note);
                break;
            case Correct or RefundCreditNote when _invoice != null:
                CloseWindow();
                await App.OpenCorrectiveWindowAsync(_invoice);
                break;
            case PrintAgain when _invoice != null:
                CloseWindow();
                App.InvoiceModalsViewModel?.OpenViewInvoice(_invoice.Id);
                break;
            case CheckMailbox:
                await CheckMailboxAsync();
                break;
            case MarkSent:
                if (ItalyReceipts.MarkSent(_data, record, _now()))
                    Changed("Marked sent. Add SdI's receipt when it arrives.".Translate());
                break;
            case AddReceipt:
                SelectedReceiptOutcome = ReceiptOutcomes[0];
                ReceiptSdiId = string.Empty;
                ReceiptErrorCodes = string.Empty;
                IsReceiptPanelOpen = true;
                break;
            case Annul:
                SelectedAnnulCode = AnnulCodes[0];
                AnnulReason = string.Empty;
                IsAnnulPanelOpen = true;
                break;
            case CheckAnnulment:
                await CheckAnnulmentAsync();
                break;
            case SavePdf when _note != null && _invoice != null:
                await SaveNotePdfAsync(_data, _invoice, _note);
                break;
            case CancelledInIris:
                MarkCancelledInIris(record);
                break;
            case PostAgain:
                await PostAgainAsync(record);
                break;
            case EnterFbrNumber:
                FbrNumber = string.Empty;
                IsFbrNumberPanelOpen = true;
                break;
            case SavePdf when _invoice != null && Core.EInvoicing.Printing.GulfPdfFiles.Invoice(_data, _invoice) is { } gulfPdf:
                await SaveFile(Core.EInvoicing.Printing.GulfPdfFiles.FileName(_invoice.InvoiceNumber), gulfPdf);
                break;
            case GermanFile when _invoice != null:
                CloseWindow();
                App.GermanEInvoiceModalViewModel?.Open(_invoice);
                break;
            case UaeSend when _invoice != null:
                CloseWindow();
                App.UaeSendModalViewModel?.Open(_data, _invoice);
                break;
            default:
                if (!RunFrenchAction(action.Key) && !await RunPeruChileAction(action.Key, record))
                {
                    await RunRomaniaAction(action.Key, record);
                    await RunSpainActionAsync(action.Key, record);
                }
                break;
        }
    }

    /// <summary>Opens the window where the field a problem names is put right.</summary>
    [RelayCommand]
    private void Fix(EInvoiceProblemRow? problem)
    {
        if (problem?.Field is { } field)
            OpenFix(field);
    }

    private void OpenFix(EInvoiceFieldRef field)
    {
        CloseWindow();
        FieldFocus.Request(field.Name);
        switch (field.Target)
        {
            case EInvoiceFieldTarget.Customer when _customer != null:
                App.CustomerModalsViewModel?.OpenEditModal(new CustomerDisplayItem { Id = _customer.Id });
                break;
            case EInvoiceFieldTarget.Product when ProductOf(field) is { } productId:
                App.ProductModalsViewModel?.OpenEditModal(new ProductDisplayItem { Id = productId });
                break;
            case EInvoiceFieldTarget.Company:
                App.OpenEditCompanyModal();
                break;
            case EInvoiceFieldTarget.Settings or EInvoiceFieldTarget.TaxCode:
                App.SettingsModalViewModel?.OpenWithTab(SettingsTab.EInvoicing);
                break;
            default:
                if (_invoice != null && EInvoiceLock.ReopensForEditing(_invoice))
                    App.InvoiceModalsViewModel?.ContinueDraftInvoice(new InvoiceDisplayItem { Id = _invoice.Id });
                break;
        }
    }

    private string? ProductOf(EInvoiceFieldRef field) =>
        field.LineIndex is { } index && _invoice?.LineItems.ElementAtOrDefault(index)?.ProductId is { Length: > 0 } id ? id : null;

    /// <summary>Copies an identifier.</summary>
    [RelayCommand]
    private async Task Copy(EInvoiceField? field)
    {
        if (field != null && await CopyText(field.Value))
            Message = "{0} copied.".TranslateFormat(field.Label);
    }

    /// <summary>Saves the document's e-invoice file where the owner chooses.</summary>
    public async Task<bool> SaveFileAsync(EInvoiceRecord record) =>
        DownloadOf(record) is { } file && await SaveFile(file.Name, file.Content);

    private async Task CheckMailboxAsync()
    {
        if (_data == null || IsBusy)
            return;
        IsBusy = true;
        try
        {
            var pass = await CheckMailboxNow(_data);
            Refresh();
            App.RefreshEInvoiceStatuses();
            Message = pass.Changed ? "SdI's answer was read from your mailbox.".Translate() : "Nothing new from SdI yet.".Translate();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelPanel()
    {
        IsAnnulPanelOpen = false;
        IsBajaPanelOpen = false;
        IsReceiptPanelOpen = false;
        IsUploadIndexPanelOpen = false;
        IsFbrNumberPanelOpen = false;
    }

    [RelayCommand]
    private async Task SendAnnulment()
    {
        if (_data == null || _invoice == null || Record is not { } record || SelectedAnnulCode is not { } code || IsBusy)
            return;
        if (string.IsNullOrWhiteSpace(AnnulReason))
        {
            Message = "Say why the report has to be withdrawn.".Translate();
            return;
        }
        IsBusy = true;
        try
        {
            var result = await RequestAnnulment(_data, record, _note?.Number ?? _invoice.InvoiceNumber, code.Code, AnnulReason.Trim());
            if (result.Ok)
            {
                IsAnnulPanelOpen = false;
                Changed("NAV has the annulment request. A primary user has to approve it in NAV's web app, then check it here.".Translate());
            }
            else
            {
                Message = AnnulmentMessage(result);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CheckAnnulmentAsync()
    {
        if (_data == null || _invoice == null || Record is not { } record || IsBusy)
            return;
        IsBusy = true;
        try
        {
            var result = await CheckAnnulmentNow(_data, record, _note?.Date ?? _invoice.IssueDate);
            Changed(AnnulmentMessage(result));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string AnnulmentMessage(NavAnnulmentResult result)
    {
        var problems = string.Join(" ", result.Problems.Select(p => p.Meaning.Translate()));
        return string.IsNullOrEmpty(problems) ? result.Summary.Translate() : result.Summary.Translate() + " " + problems;
    }

    [RelayCommand]
    private async Task ChooseReceiptFile()
    {
        if (_data == null || Record is not { } record || await PickReceipt() is not { } file)
            return;
        var added = ItalyReceipts.AddReceipt(_data, record, file.Content, file.Name, _now());
        if (added == SdiReceiptAdded.Added)
        {
            IsReceiptPanelOpen = false;
            Changed("SdI's receipt was added.".Translate());
            return;
        }
        Message = added switch
        {
            SdiReceiptAdded.NotAReceipt => "That file isn't an SdI receipt.".Translate(),
            SdiReceiptAdded.OtherFile => "That receipt is for a different file.".Translate(),
            _ => "This invoice isn't waiting for a receipt.".Translate()
        };
    }

    [RelayCommand]
    private void SaveTypedReceipt()
    {
        if (_data == null || Record is not { } record || SelectedReceiptOutcome is not { } outcome)
            return;
        var codes = outcome.Outcome == SdiTypedOutcome.Rejected
            ? ReceiptErrorCodes.Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries)
            : [];
        if (outcome.Outcome == SdiTypedOutcome.Rejected && codes.Length == 0)
        {
            Message = "Type the error codes from SdI's notice.".Translate();
            return;
        }
        if (!ItalyReceipts.AddTypedReceipt(_data, record, outcome.Outcome, ReceiptSdiId, codes, _now()))
        {
            Message = "This invoice isn't waiting for a receipt.".Translate();
            return;
        }
        _data.MarkAsModified();
        IsReceiptPanelOpen = false;
        Changed("SdI's receipt was added.".Translate());
    }

    private async Task SendNoteAgainAsync(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        var numberBefore = note.Number;
        var issue = EInvoiceIssuer.BeginCorrection(data, invoice, note);
        if (issue == null)
            return;
        if (issue.Stopped)
        {
            issue.KeepProblems();
            Changed("Argo's checks stopped it again. Fix what is listed below first.".Translate());
            return;
        }
        issue.Complete();
        data.MarkAsModified();
        Changed(note.Number == numberBefore ? "Sent again with the same number.".Translate() : "Sent again as {0}.".TranslateFormat(note.Number));
        await RunOutbox();
    }

    private async Task SaveNotePdfAsync(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        if (PeruChilePrint.ForNote(data, note, invoice) is { } legal)
        {
            await SaveFile(SafeFileName.Create(note.Number, "Note") + ".pdf", legal);
            return;
        }
        if (Core.EInvoicing.Printing.GulfPdfFiles.Note(data, note, invoice) is { } gulf)
        {
            await SaveFile(Core.EInvoicing.Printing.GulfPdfFiles.FileName(note.Number), gulf);
            return;
        }
        var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared).RenderCorrectionNote(note, invoice, InvoiceTemplateFactory.TemplateOf(invoice, data), data,
            CurrencyInfo.GetSymbol(invoice.OriginalCurrency), freePlanLine: !App.HasPremiumFeatures);
        if (await PrintPdf(html) is not { } pdf)
        {
            Message = "This computer can't make a PDF.".Translate();
            return;
        }
        await SaveFile(SafeFileName.Create(note.Number, "Note") + ".pdf", pdf);
    }

    private void Changed(string message)
    {
        _data?.MarkAsModified();
        Refresh();
        App.RefreshEInvoiceStatuses();
        Message = message;
    }

    private static async Task<bool> SaveWithPickerAsync(string name, byte[] content)
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return false;
        var extension = Path.GetExtension(name).TrimStart('.');
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the e-invoice file".Translate(),
            SuggestedFileName = name,
            DefaultExtension = extension,
            FileTypeChoices = string.IsNullOrEmpty(extension) ? null : [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = ["*." + extension] }]
        });
        if (file == null)
            return false;
        await File.WriteAllBytesAsync(file.Path.LocalPath, content);
        return true;
    }

    private static async Task OpenWithSystemAsync(string name, byte[] content)
    {
        var folder = Path.Combine(Path.GetTempPath(), "ArgoBooks", "EInvoices");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Path.GetFileName(name));
        await File.WriteAllBytesAsync(path, content);
        if (App.DesktopMainWindow?.Launcher is { } launcher)
            await launcher.LaunchFileInfoAsync(new FileInfo(path));
    }

    private static async Task<(string Name, byte[] Content)?> PickWithPickerAsync()
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return null;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose SdI's receipt".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("SdI receipt (.xml, .p7m)".Translate()) { Patterns = ["*.xml", "*.p7m"] }]
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { Length: > 0 } path)
            return null;
        return (Path.GetFileName(path), await File.ReadAllBytesAsync(path));
    }
}
