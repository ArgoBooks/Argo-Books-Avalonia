using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Behaviors;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A line of the corrective window: what the invoice charged, and what it should have.</summary>
public sealed partial class CorrectionLineRow : ObservableObject
{
    private readonly string _currency;
    private Action? _changed;

    public CorrectionLineRow(LineItem? before, LineItem? after, string currency, Action changed, int fewestPlaces = 2)
    {
        Before = before;
        _currency = currency;
        Description = after?.Description ?? before?.Description ?? string.Empty;
        QuantityText = Number(after?.Quantity ?? 0m);
        PriceText = Amount(after?.UnitPrice ?? before?.UnitPrice ?? 0m, fewestPlaces);
        _changed = changed;
    }

    /// <summary>The line as the invoice has it now, or null for a line the correction adds.</summary>
    public LineItem? Before { get; }

    public bool IsNew => Before == null;

    public string OnInvoice => Before == null
        ? "New line".Translate()
        : "{0} × {1}".TranslateFormat(Number(Before.Quantity), CurrencyInfo.FormatAmount(Before.UnitPrice, _currency));

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private string _quantityText = string.Empty;

    [ObservableProperty]
    private string _priceText = string.Empty;

    [ObservableProperty]
    private bool _amountsEditable = true;

    [ObservableProperty]
    private bool _descriptionEditable;

    [ObservableProperty]
    private string _differenceText = string.Empty;

    [ObservableProperty]
    private bool _isChanged;

    [ObservableProperty]
    private bool _isLower;

    public decimal Quantity => CurrencyInputBehavior.TryParse(QuantityText, out var value) ? value : 0m;
    public decimal Price => CurrencyInputBehavior.TryParse(PriceText, out var value) ? value : 0m;

    partial void OnDescriptionChanged(string value) => _changed?.Invoke();
    partial void OnQuantityTextChanged(string value) => _changed?.Invoke();
    partial void OnPriceTextChanged(string value) => _changed?.Invoke();

    internal void ShowDifference(decimal difference, bool descriptionChanged)
    {
        IsChanged = difference != 0 || descriptionChanged;
        IsLower = difference < 0;
        DifferenceText = difference == 0 ? (descriptionChanged ? "Wording".Translate() : string.Empty) : CurrencyInfo.FormatAmount(difference, _currency);
    }

    private static string Number(decimal value) => value.ToString("0.###", CultureInfo.CurrentCulture);
    internal static string Amount(decimal value, int fewestPlaces)
    {
        var places = fewestPlaces;
        while (places < 28 && decimal.Round(value, places) != value)
            places++;
        return value.ToString(places == 0 ? "0" : "0." + new string('0', places), CultureInfo.CurrentCulture);
    }
}

/// <summary>A row of the before, after and difference box.</summary>
public sealed record CorrectionTotalRow(string Label, string Before, string After, string Difference, bool IsLower, bool IsTotal);

/// <summary>The corrective window: corrects an invoice the tax system holds with the document its country uses, figured from the lines before and after.</summary>
public partial class EInvoiceCorrectionModalViewModel : ViewModelBase
{
    private readonly Func<DateTime> _today;
    private CompanyData? _data;
    private Invoice? _invoice;
    private CorrectionNote? _note;
    private bool _loading;

    public EInvoiceCorrectionModalViewModel() : this(() => DateTime.Today)
    {
    }

    /// <param name="today">The day a new corrective document is dated, which tests fix.</param>
    public EInvoiceCorrectionModalViewModel(Func<DateTime> today)
    {
        _today = today;
    }

    /// <summary>Sends what was just issued; tests replace it so nothing leaves the machine.</summary>
    internal Func<Task> RunOutbox { get; set; } = () => App.RunEInvoiceOutboxAsync();

    /// <summary>Raised after a corrective document is saved or issued.</summary>
    public event EventHandler? Saved;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _lockInfo = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCreditPart), nameof(IsChargeMore), nameof(IsCancelInFull), nameof(IsFixDetails), nameof(CanAddLine), nameof(ShowsDescriptionInput))]
    private CorrectionKind _kind;

    public bool IsCreditPart
    {
        get => Kind == CorrectionKind.CreditPart;
        set { if (value) Choose(CorrectionKind.CreditPart); }
    }

    public bool IsChargeMore
    {
        get => Kind == CorrectionKind.ChargeMore;
        set { if (value) Choose(CorrectionKind.ChargeMore); }
    }

    public bool IsCancelInFull
    {
        get => Kind == CorrectionKind.CancelInFull;
        set { if (value) Choose(CorrectionKind.CancelInFull); }
    }

    public bool IsFixDetails
    {
        get => Kind == CorrectionKind.FixDetails;
        set { if (value) Choose(CorrectionKind.FixDetails); }
    }

    public bool CanAddLine => Kind == CorrectionKind.ChargeMore;
    public bool ShowsDescriptionInput => Kind is CorrectionKind.FixDetails or CorrectionKind.ChargeMore;

    public ObservableCollection<CorrectionLineRow> Rows { get; } = [];

    [ObservableProperty]
    private string _reasonText = string.Empty;

    [ObservableProperty]
    private string _numberText = string.Empty;

    [ObservableProperty]
    private string _documentName = string.Empty;

    [ObservableProperty]
    private string _issueDateText = string.Empty;

    [ObservableProperty]
    private string _deliveryText = string.Empty;

    public ObservableCollection<CorrectionTotalRow> Totals { get; } = [];

    [ObservableProperty]
    private string _infoLine = string.Empty;

    [ObservableProperty]
    private string _issueButtonText = string.Empty;

    public ObservableCollection<EInvoiceProblemRow> Problems { get; } = [];

    [ObservableProperty]
    private bool _hasProblems;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    /// <summary>The document the window is drafting, figured from what the window shows.</summary>
    public CorrectionNote? Note => _note;

    private EInvoiceCountry Country => _invoice?.EInvoice?.Country ?? EInvoiceCountry.Poland;

    /// <summary>Opens the window on a locked invoice of the open company.</summary>
    public void Open(Invoice invoice)
    {
        if (App.CompanyManager?.CompanyData is { } data)
            Open(data, invoice);
    }

    public void Open(CompanyData data, Invoice invoice, CorrectionKind kind = CorrectionKind.CreditPart)
    {
        if (!EInvoiceCorrections.CanCorrect(invoice))
            return;
        _data = data;
        _invoice = invoice;
        _note = EInvoiceCorrections.Start(data, invoice, kind, _today());
        Show(kind);
    }

    /// <summary>Opens a draft corrective document of the open company to finish it.</summary>
    public void OpenNote(CorrectionNote note)
    {
        if (App.CompanyManager?.CompanyData is { } data)
            OpenNote(data, note);
    }

    public void OpenNote(CompanyData data, CorrectionNote note)
    {
        if (data.GetInvoice(note.InvoiceId) is not { EInvoice: not null } invoice || note.Status != CorrectionNoteStatus.Draft)
            return;
        _data = data;
        _invoice = invoice;
        _note = note;
        Show(note.Correction ?? CorrectionKind.CreditPart);
    }

    private void Show(CorrectionKind kind)
    {
        var invoice = _invoice!;
        var record = invoice.EInvoice!;
        var system = EInvoiceCountries.SystemName(record.Country);
        var customer = _data!.GetCustomer(invoice.CustomerId);

        Title = "Correct invoice {0}".TranslateFormat(invoice.InvoiceNumber);
        var decided = record.DecidedAt ?? record.SentAt ?? record.IssuedAt;
        Subtitle = record.Status is EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered && decided is { } at
            ? "{0} · accepted by {1} on {2}".TranslateFormat(EInvoiceTexts.ShownName(record.Country, customer), system, DateFormatService.Format(at))
            : "{0} · {1}".TranslateFormat(EInvoiceTexts.ShownName(record.Country, customer), EInvoiceTexts.Status(record, customer));
        var id = CorrectionNotes.SystemIdOf(invoice);
        LockInfo = id == null
            ? "{0} has this invoice, so it stays as it is. The change goes to {0} as a corrective invoice.".TranslateFormat(system)
            : "{0} accepted this invoice, so it stays as it is. The change goes to {0} as a corrective invoice that quotes {1} {2}.".TranslateFormat(system, IdName(record), id);
        DeliveryText = record.Route == EInvoiceRouteKind.FileExport
            ? "A file you upload to {0}".TranslateFormat(system)
            : system;
        IssueButtonText = record.Route == EInvoiceRouteKind.FileExport
            ? "Issue and save the file".Translate()
            : "Issue and send to {0}".TranslateFormat(system);

        ShowGulfHeading(record, customer?.Name ?? string.Empty, invoice.InvoiceNumber);

        ReasonText = _note!.ReasonText ?? string.Empty;
        ErrorMessage = null;
        ShowProblems(_note.EInvoice);
        Kind = kind;
        BuildRows();
        Recalculate();
        ShowMexico(customer);
        ShowColombia();
        ShowPeruChile(customer);
        ShowSpain(customer);
        ShowBrazil(customer);
        ShowPakistan(customer);
        ShowGulf();
        IsOpen = true;
    }

    private static string IdName(EInvoiceRecord record) => record.Ids switch
    {
        _ when record.Country is EInvoiceCountry.SaudiArabia or EInvoiceCountry.UnitedArabEmirates => "UUID",
        { KsefNumber: not null } => "KSeF number".Translate(),
        { NavTransactionId: not null } => "NAV transaction ID".Translate(),
        { SdiIdentifier: not null } => "Identificativo SdI",
        { Mark: not null } => "MARK",
        { Jir: not null } => "JIR",
        _ => "number".Translate()
    };

    private void Choose(CorrectionKind kind)
    {
        if (_data == null || _invoice == null || _note == null || kind == Kind)
            return;
        var fresh = EInvoiceCorrections.Start(_data, _invoice, kind, _note.Date);
        _note.Kind = fresh.Kind;
        _note.Correction = kind;
        _note.Reason = fresh.Reason;
        _note.Before = fresh.Before;
        _note.After = fresh.After;
        Kind = kind;
        ErrorMessage = null;
        BuildRows();
        Recalculate();
    }

    private void BuildRows()
    {
        _loading = true;
        Rows.Clear();
        var currency = _invoice!.OriginalCurrency;
        var before = _note!.Before ?? [];
        var after = _note.After ?? [];
        for (var i = 0; i < Math.Max(before.Count, after.Count); i++)
        {
            var was = i < before.Count ? before[i] : null;
            var now = Kind == CorrectionKind.CancelInFull ? null : i < after.Count ? after[i] : was;
            var row = new CorrectionLineRow(was, now ?? (was == null ? null : ZeroOf(was)), currency, Recalculate, PricePlaces);
            Rows.Add(row);
        }
        ApplyEditing();
        _loading = false;
    }

    private static LineItem ZeroOf(LineItem line)
    {
        var zero = line.Clone();
        zero.Quantity = 0;
        return zero;
    }

    private void ApplyEditing()
    {
        foreach (var row in Rows)
        {
            row.AmountsEditable = Kind is CorrectionKind.CreditPart or CorrectionKind.ChargeMore;
            row.DescriptionEditable = Kind == CorrectionKind.FixDetails || row.IsNew;
        }
    }

    [RelayCommand]
    private void AddLine()
    {
        if (!CanAddLine || _invoice == null)
            return;
        var row = new CorrectionLineRow(null, new LineItem { Quantity = 1 }, _invoice.OriginalCurrency, Recalculate, PricePlaces);
        Rows.Add(row);
        ApplyEditing();
        Recalculate();
    }

    [RelayCommand]
    private void RemoveLine(CorrectionLineRow? row)
    {
        if (row is { IsNew: true } && Rows.Remove(row))
            Recalculate();
    }

    partial void OnReasonTextChanged(string value)
    {
        if (_note != null)
            _note.ReasonText = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>Puts what the rows show into the document and works out its figures, totals and wording.</summary>
    private void Recalculate()
    {
        if (_loading || _data == null || _invoice == null || _note == null)
            return;

        _note.After = Kind == CorrectionKind.CancelInFull ? [] : AfterLines();
        CorrectionNotes.FigureCorrection(_data, _invoice, _note);

        foreach (var row in Rows)
        {
            var was = row.Before?.Subtotal ?? 0m;
            var now = Kind == CorrectionKind.CancelInFull ? 0m : LineItem.SubtotalOf(row.Quantity, row.Price, row.Before?.Discount ?? 0m);
            row.ShowDifference(now - was, row.Before != null && row.Description.Trim() != row.Before.Description.Trim());
        }

        var currency = _invoice.OriginalCurrency;
        var figures = CorrectionFigures.For(_data, _invoice, _note);
        var (net, vat, total) = EInvoiceTexts.TotalWords(Country);
        var rates = _invoice.TaxParts.Select(p => p.Percent).Distinct().ToList();
        var rate = rates.Count == 1 ? rates[0] : rates.Count == 0 && _invoice.TaxRate > 0 ? _invoice.TaxRate : (decimal?)null;
        Totals.Clear();
        Totals.Add(TotalRow(net, figures.Before.Net, figures.After.Net, figures.Difference.Net, currency, false));
        Totals.Add(TotalRow(rate is { } r ? $"{vat} {r.ToString("0.##", CultureInfo.CurrentCulture)}%" : vat,
            figures.Before.Vat, figures.After.Vat, figures.Difference.Vat, currency, false));
        Totals.Add(TotalRow(total, figures.Before.Total, figures.After.Total, figures.Difference.Total, currency, true));
        if (IsBrazil)
            BrazilTotals(figures.Before, figures.After, currency);
        var owed = figures.Difference.Total - AddSpainWithholding(figures, currency);

        var document = CorrectionDocuments.For(Country, Kind);
        DocumentName = document.Name.Translate();
        var number = CorrectionFigures.PeekNumber(_data, _invoice, _note);
        NumberText = _note.Series != null || string.IsNullOrEmpty(number) ? number : "{0}, next in the series".TranslateFormat(number);
        if (IsMexico && Kind == CorrectionKind.CancelInFull)
            NumberText = "None. The CFDI itself is cancelled.".Translate();
        if (IsBrazil)
            NumberText = BrazilNumberText(number);
        IssueDateText = DateFormatService.Format(_note.Date);
        InfoLine = Info(document, number, owed, currency);
    }

    private List<LineItem> AfterLines()
    {
        var template = _note!.Before?.FirstOrDefault();
        var lines = new List<LineItem>();
        foreach (var row in Rows)
        {
            if (row.IsNew && string.IsNullOrWhiteSpace(row.Description) && row.Price == 0)
                continue;
            var line = row.Before?.Clone() ?? new LineItem
            {
                TaxCodeId = template?.TaxCodeId,
                TaxRate = template?.TaxRate ?? 0m,
                Unit = template?.Unit ?? string.Empty,
                UnitCode = template?.UnitCode
            };
            line.Description = row.Description.Trim();
            if (Kind != CorrectionKind.FixDetails)
            {
                line.Quantity = row.Quantity;
                line.UnitPrice = row.Price;
            }
            lines.Add(line);
        }
        return lines;
    }

    private static CorrectionTotalRow TotalRow(string label, decimal before, decimal after, decimal difference, string currency, bool isTotal) =>
        new(label, CurrencyInfo.FormatAmount(before, currency), CurrencyInfo.FormatAmount(after, currency),
            CurrencyInfo.FormatAmount(difference, currency), difference < 0, isTotal);

    private string Info(CorrectionDocument document, string number, decimal difference, string currency)
    {
        if (IsMexico)
            return MexicoInfo(number, difference, currency);
        if (IsSpain)
            return SpainInfo(number, difference, currency);
        if (IsBrazil)
            return BrazilInfo(number, difference, currency);
        if (IsPakistan)
            return PakistanInfo(document, number, difference, currency);
        if (GulfInfo(document, number, difference, currency) is { } gulf)
            return gulf;
        var record = _invoice!.EInvoice!;
        var system = IsChile ? "the SII".Translate() : EInvoiceCountries.SystemName(record.Country);
        var first = record.Route == EInvoiceRouteKind.FileExport
            ? "Argo issues {0} and saves its file for you to upload to {1}.".TranslateFormat(number, system)
            : "Argo issues {0} and sends it to {1}.".TranslateFormat(number, system);
        var amount = CurrencyInfo.FormatAmount(Math.Abs(difference), currency);
        var then = document.FollowedByNewInvoice
            ? "It credits {0} in full, and Argo drafts a new invoice with the right details for you to check and send.".TranslateFormat(_invoice.InvoiceNumber)
            : difference < 0
                ? "Once {0} accepts it, the customer owes {1} less, recorded as a credit on {2}.".TranslateFormat(system, amount, _invoice.InvoiceNumber)
                : difference > 0
                    ? "Once {0} accepts it, the customer owes {1} more on {2}.".TranslateFormat(system, amount, _invoice.InvoiceNumber)
                    : "The amounts stay as they are.".Translate();
        return first + " " + then;
    }

    /// <summary>Why the document can't be issued as it stands, or null when it can.</summary>
    private string? Invalid()
    {
        if (_note == null)
            return null;
        if (SatBlockText is { } blocked)
            return blocked;
        // A cancellation with the SAT carries its motive instead of a printed reason.
        if (string.IsNullOrWhiteSpace(ReasonText) && !ShowsSatCancellation && GulfReason == null)
            return "Give the reason, which is printed on the document.".Translate();
        if (IsBrazil && ReasonText.Trim().Length < 15)
            return "The Sefin Nacional needs a reason of at least 15 characters.".Translate();

        var rows = Rows.Where(r => r.Before != null).ToList();
        switch (Kind)
        {
            case CorrectionKind.CreditPart:
                if (Rows.Any(r => r.Quantity < 0 || r.Price < 0))
                    return "Quantities and prices can't be below zero.".Translate();
                if (rows.Any(r => LineItem.SubtotalOf(r.Quantity, r.Price, r.Before!.Discount) > r.Before.Subtotal))
                    return "A credit can only lower quantities or prices. To raise them, choose Charge more.".Translate();
                if (_note.Total == 0)
                    return "Lower a quantity or price first.".Translate();
                break;
            case CorrectionKind.ChargeMore:
                if (Rows.Any(r => r.Quantity < 0 || r.Price < 0))
                    return "Quantities and prices can't be below zero.".Translate();
                if (rows.Any(r => LineItem.SubtotalOf(r.Quantity, r.Price, r.Before!.Discount) < r.Before.Subtotal))
                    return "Charge more can only raise quantities or prices, or add lines. To lower them, choose Credit part of it.".Translate();
                if (_note.Total == 0)
                    return "Raise a quantity or price, or add a line, first.".Translate();
                break;
        }
        return null;
    }

    [RelayCommand]
    private void Cancel()
    {
        IsOpen = false;
    }

    /// <summary>Keeps the document as a draft, which takes no number.</summary>
    [RelayCommand]
    private void SaveDraft()
    {
        if (_data == null || _note == null || App.CompanyManager?.IsSampleCompany == true)
            return;
        Recalculate();
        EInvoiceCorrections.SaveDraft(_data, _note);
        IsOpen = false;
        Saved?.Invoke(this, EventArgs.Empty);
        App.RefreshEInvoiceStatuses();
    }

    /// <summary>Numbers the document, books what it changes and sends it to the tax system.</summary>
    [RelayCommand]
    private async Task IssueAndSend()
    {
        if (_data == null || _invoice == null || _note == null || IsBusy || App.CompanyManager?.IsSampleCompany == true)
            return;
        Recalculate();
        if (Invalid() is { } why)
        {
            ErrorMessage = why;
            return;
        }

        IsBusy = true;
        try
        {
            var result = EInvoiceCorrections.Issue(_data, _invoice, _note);
            if (result.Issue.Stopped)
            {
                ShowProblems(_note.EInvoice);
                ErrorMessage = "This can't go to {0} yet. Fix what is listed below, then issue it again.".TranslateFormat(EInvoiceCountries.SystemName(Country));
                Saved?.Invoke(this, EventArgs.Empty);
                App.RefreshEInvoiceStatuses();
                return;
            }

            await App.SaveClaimedFolioAsync(result.Issue);
            IsOpen = false;
            Saved?.Invoke(this, EventArgs.Empty);
            App.RefreshEInvoiceStatuses();
            if (result.Replacement is { } replacement)
            {
                App.AddNotification("New invoice drafted".Translate(),
                    MexicoReplacementText(replacement) ?? "Draft {0} has the right details. Check it and send it from Drafts.".TranslateFormat(replacement.InvoiceNumber));
            }
            await RunOutbox();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowProblems(EInvoiceRecord? record)
    {
        Problems.Clear();
        foreach (var problem in record?.Problems ?? [])
        {
            Problems.Add(new EInvoiceProblemRow
            {
                Meaning = EInvoiceTexts.MeaningOf(problem),
                Code = problem.Code,
                SystemText = problem.SystemText,
                WhatToDo = EInvoiceTexts.StepsOf(problem),
                Field = problem.Field
            });
        }
        HasProblems = Problems.Count > 0;
    }
}
