using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Greek;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public enum IncomingFilter
{
    All,
    New,
    Added,
    Matched,
    NeedALook,
    Rejected
}

/// <summary>One of the filter pills above the incoming invoices.</summary>
public partial class IncomingFilterPill(IncomingFilter filter) : ObservableObject
{
    public IncomingFilter Filter { get; } = filter;

    [ObservableProperty]
    private string _label = string.Empty;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isShown = true;
}

public sealed record IncomingFact(string Label, string Value);

public sealed record IncomingLineRow(string Item, string Quantity, string Total);

public sealed record IncomingTotalRow(string Label, string Amount, bool IsTotal);

/// <summary>One supplier invoice in the incoming list, with the text each column shows.</summary>
public sealed class IncomingEInvoiceRow(IncomingEInvoice item, string received, string source, string supplierId, string amount, string due, string status)
{
    public IncomingEInvoice Item { get; } = item;
    public string Received { get; } = received;
    public string Source { get; } = source;
    public string Supplier => Item.SupplierName;
    public string SupplierId { get; } = supplierId;
    public string Number => Item.Number;
    public string SystemId => Item.SystemId ?? string.Empty;
    public bool HasSystemId => !string.IsNullOrEmpty(Item.SystemId);
    public string Amount { get; } = amount;
    public string Due { get; } = due;
    public string Status { get; } = status;
    public bool IsNew => Item.Status == IncomingEInvoiceStatus.New;
    public bool IsAdded => Item.Status == IncomingEInvoiceStatus.AddedAsExpense;
    public bool IsMatched => Item.Status == IncomingEInvoiceStatus.MatchedToExpense;
    public bool NeedsALook => Item.Status == IncomingEInvoiceStatus.NeedsALook;
    public bool IsRejected => Item.Status == IncomingEInvoiceStatus.Rejected;
    public string ActionText => IsNew ? "Add as expense".Translate() : "View".Translate();
}

/// <summary>An expense an incoming invoice can be matched to.</summary>
public sealed record IncomingMatchChoice(Expense Expense, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// The incoming invoices window: the supplier e-invoices the tax system, mailbox or owner brought in, read and listed for free,
/// and turned into expenses with Premium.
/// </summary>
public partial class IncomingEInvoicesModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private Action? _changed;
    private EInvoiceDocument? _document;

    public IncomingEInvoicesModalViewModel() : this(() => App.CompanyManager?.CompanyData)
    {
    }

    public IncomingEInvoicesModalViewModel(Func<CompanyData?> data)
    {
        _data = data;
        Filters = [.. Enum.GetValues<IncomingFilter>().Select(f => new IncomingFilterPill(f))];
    }

    internal Func<Task> CheckNow { get; set; } = () => App.RunEInvoiceOutboxAsync(fetchNow: true);

    internal Func<bool> CanTurnIntoExpenses { get; set; } = () => EInvoicingAccess.Allows(
        App.SidebarPlan, App.IsPremiumTrialActive, EInvoicingPremiumFeature.IncomingToExpense);

    internal Func<bool> CanClassifyExpenses { get; set; } = () => EInvoicingAccess.Allows(
        App.SidebarPlan, App.IsPremiumTrialActive, EInvoicingPremiumFeature.GreekExpenseClassification);

    internal Action OpenUpgrade { get; set; } = () => App.OpenUpgradeModal(EInvoicingAccess.UpgradeSource);

    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    internal Func<string, DateTime, decimal?>? RateFor { get; set; }

    internal SalesTaxRulesService? Rules { get; set; }

    /// <summary>The HTTP client rejections go through; tests hand in one that never leaves the machine.</summary>
    internal HttpClient? Http { get; set; }

    internal Func<string, byte[], Task<bool>> SaveFile { get; set; } = SaveWithPickerAsync;

    internal Func<string, byte[], Task> OpenFile { get; set; } = OpenWithSystemAsync;

    /// <summary>Marks the company changed: true for a change the undo list holds, false for one it doesn't.</summary>
    internal Action<bool> MarkChanged { get; set; } = undoable =>
    {
        if (undoable)
            App.CompanyManager?.MarkAsChanged();
        else
            App.CompanyManager?.MarkChangedWithoutUndo();
    };

    internal Action<string, Action, Action> RecordUndo { get; set; } =
        (description, undo, redo) => App.UndoRedoManager.RecordAction(new DelegateAction(description, undo, redo));

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private bool _canCheck;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheckText))]
    private bool _isChecking;

    public string CheckText => IsChecking ? "Checking...".Translate() : "Check now".Translate();

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    private string _newCount = "0";

    [ObservableProperty]
    private string _addedCount = "0";

    [ObservableProperty]
    private string _thirdCount = "0";

    [ObservableProperty]
    private string _thirdLabel = string.Empty;

    [ObservableProperty]
    private string _receivedThisMonth = string.Empty;

    public ObservableCollection<IncomingFilterPill> Filters { get; }

    [ObservableProperty]
    private IncomingFilter _filter = IncomingFilter.All;

    [ObservableProperty]
    private string _searchText = string.Empty;

    public ObservableCollection<IncomingEInvoiceRow> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows))]
    private int _rowCount;

    public bool HasRows => RowCount > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanelOpen), nameof(IsListWide))]
    private IncomingEInvoiceRow? _selectedRow;

    public bool IsPanelOpen => SelectedRow != null;

    public bool IsListWide => SelectedRow == null;

    [ObservableProperty]
    private string _panelTitle = string.Empty;

    [ObservableProperty]
    private string _panelSubtitle = string.Empty;

    public ObservableCollection<IncomingFact> Facts { get; } = [];

    public ObservableCollection<IncomingLineRow> Lines { get; } = [];

    public ObservableCollection<IncomingTotalRow> Totals { get; } = [];

    [ObservableProperty]
    private bool _isReadable;

    [ObservableProperty]
    private string? _panelNote;

    [ObservableProperty]
    private string? _panelStatus;

    [ObservableProperty]
    private bool _canAdd;

    public ObservableCollection<EInvoicingChoice<string?>> SupplierOptions { get; } = [];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedSupplier;

    [ObservableProperty]
    private string? _supplierNote;

    public ObservableCollection<EInvoicingChoice<string?>> CategoryOptions { get; } = [];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedCategory;

    public ObservableCollection<EInvoicingChoice<string?>> TaxCodeOptions { get; } = [];

    [ObservableProperty]
    private EInvoicingChoice<string?>? _selectedTaxCode;

    [ObservableProperty]
    private bool _showTaxCode;

    [ObservableProperty]
    private string? _taxCodeNote;

    public IReadOnlyList<string> PayFromOptions { get; } = PaymentMethodExtensions.GetCommonOptions();

    [ObservableProperty]
    private string _selectedPayFrom = PaymentMethod.BankTransfer.GetDisplayName();

    [ObservableProperty]
    private string _fileNote = string.Empty;

    [ObservableProperty]
    private string _openFileText = string.Empty;

    [ObservableProperty]
    private bool _canMatch;

    [ObservableProperty]
    private bool _isMatching;

    public ObservableCollection<IncomingMatchChoice> MatchChoices { get; } = [];

    [ObservableProperty]
    private IncomingMatchChoice? _selectedMatch;

    [ObservableProperty]
    private bool _canReject;

    [ObservableProperty]
    private bool _isRejecting;

    [ObservableProperty]
    private string _rejectReason = string.Empty;

    [ObservableProperty]
    private string? _panelProblem;

    /// <summary>Opens the window for the open company; <paramref name="changed"/> runs whenever an expense is added or matched.</summary>
    public void Open(Action? changed = null)
    {
        _changed = changed;
        SearchText = string.Empty;
        Filter = IncomingFilter.All;
        Message = null;
        SelectedRow = null;
        Refresh();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        SelectedRow = null;
    }

    partial void OnFilterChanged(IncomingFilter value) => FillRows();

    partial void OnSearchTextChanged(string value) => FillRows();

    partial void OnSelectedRowChanged(IncomingEInvoiceRow? value) => FillPanel();

    [RelayCommand]
    private void ChooseFilter(IncomingFilterPill? pill)
    {
        if (pill != null)
            Filter = pill.Filter;
    }

    [RelayCommand]
    private void ChooseRow(IncomingEInvoiceRow? row) => SelectedRow = row;

    [RelayCommand]
    private void ClosePanel() => SelectedRow = null;

    /// <summary>Lists the invoices again, keeping the one shown in the side panel.</summary>
    public void Refresh()
    {
        if (_data() is not { } data)
            return;
        var country = IncomingEInvoices.CountryOf(data);
        var now = Now();
        var currency = data.Settings.Localization.Currency;
        var summary = IncomingEInvoices.Summarize(data, now, currency);

        Subtitle = SubtitleFor(data, country, now);
        CanCheck = country is { } c && Fetches(data, c);
        NewCount = summary.New.ToString(CultureInfo.CurrentCulture);
        AddedCount = summary.AddedThisMonth.ToString(CultureInfo.CurrentCulture);
        (ThirdCount, ThirdLabel) = summary.NeedALook > 0
            ? (summary.NeedALook.ToString(CultureInfo.CurrentCulture), "Need a look".Translate())
            : (summary.Matched.ToString(CultureInfo.CurrentCulture), "Matched to an expense".Translate());
        ReceivedThisMonth = CurrencyInfo.FormatAmount(summary.ReceivedThisMonth, currency);

        foreach (var pill in Filters)
        {
            var (label, count) = pill.Filter switch
            {
                IncomingFilter.New => ("New".Translate(), summary.New),
                IncomingFilter.Added => ("Added".Translate(), summary.Added),
                IncomingFilter.Matched => ("Matched".Translate(), summary.Matched),
                IncomingFilter.NeedALook => ("Need a look".Translate(), summary.NeedALook),
                IncomingFilter.Rejected => ("Rejected".Translate(), summary.Rejected),
                _ => ("All".Translate(), summary.All)
            };
            pill.Label = $"{label} {count.ToString(CultureInfo.CurrentCulture)}";
            pill.IsShown = pill.Filter is IncomingFilter.All or IncomingFilter.New or IncomingFilter.Added || count > 0 || pill.Filter == Filter;
        }
        FillRows();
    }

    private void FillRows()
    {
        foreach (var pill in Filters)
            pill.IsSelected = pill.Filter == Filter;
        if (_data() is not { } data)
            return;

        var keep = SelectedRow?.Item.Id;
        var search = SearchText.Trim();
        Rows.Clear();
        foreach (var item in IncomingEInvoices.All(data))
        {
            if (!Shows(item, Filter))
                continue;
            if (search.Length > 0 && !new[] { item.SupplierName, item.Number, item.SupplierTaxId, item.SystemId }
                    .Any(t => t?.Contains(search, StringComparison.OrdinalIgnoreCase) == true))
                continue;
            Rows.Add(RowFor(data, item));
        }
        RowCount = Rows.Count;
        _selectedRowKeep = true;
        SelectedRow = Rows.FirstOrDefault(r => r.Item.Id == keep);
        _selectedRowKeep = false;
        FillPanel();
    }

    private bool _selectedRowKeep;

    private static bool Shows(IncomingEInvoice item, IncomingFilter filter) => filter switch
    {
        IncomingFilter.New => item.Status == IncomingEInvoiceStatus.New,
        IncomingFilter.Added => item.Status == IncomingEInvoiceStatus.AddedAsExpense,
        IncomingFilter.Matched => item.Status == IncomingEInvoiceStatus.MatchedToExpense,
        IncomingFilter.NeedALook => item.Status == IncomingEInvoiceStatus.NeedsALook,
        IncomingFilter.Rejected => item.Status == IncomingEInvoiceStatus.Rejected,
        _ => true
    };

    private static IncomingEInvoiceRow RowFor(CompanyData data, IncomingEInvoice item)
    {
        var source = item.Source switch
        {
            IncomingEInvoiceSource.TaxSystem when item.Country == EInvoiceCountry.France && FranceModule.Settings(data) is { } france =>
                FrenchPlatforms.For(france.Platform).Name,
            IncomingEInvoiceSource.TaxSystem when item.Country is { } country => EInvoiceCountries.SystemName(country),
            IncomingEInvoiceSource.Email => "Email".Translate(),
            _ => "File".Translate()
        };
        var supplierId = string.IsNullOrWhiteSpace(item.SupplierTaxId) ? string.Empty : $"{TaxIdLabel(item.Country, item.SupplierTaxId)} {item.SupplierTaxId}";
        return new IncomingEInvoiceRow(item, DateFormatService.Format(Local(item.ReceivedAt)), source, supplierId,
            CurrencyInfo.FormatAmount(item.Total, item.Currency), DateFormatService.Format(item.DueDate), StatusText(item));
    }

    private static string StatusText(IncomingEInvoice item) => FrenchStatusText(item) ?? item.Status switch
    {
        IncomingEInvoiceStatus.New when item.Country == EInvoiceCountry.Germany && FormatName(item) is { Length: > 0 } format =>
            "New, {0}".TranslateFormat(format),
        IncomingEInvoiceStatus.New => "New".Translate(),
        IncomingEInvoiceStatus.AddedAsExpense => "Added as expense".Translate(),
        IncomingEInvoiceStatus.MatchedToExpense => "Matched to an expense".Translate(),
        IncomingEInvoiceStatus.Rejected => "Rejected".Translate(),
        _ => item.Format == EInvoiceSourceFormat.Unknown ? "PDF only".Translate() : "Needs a look".Translate()
    };

    /// <summary>The name the tax system or the supplier's country gives a tax number, such as NIP or USt-IdNr.</summary>
    internal static string TaxIdLabel(EInvoiceCountry? country, string? taxId)
    {
        var id = (taxId ?? string.Empty).Trim().ToUpperInvariant();
        return country switch
        {
            EInvoiceCountry.Poland => "NIP",
            EInvoiceCountry.Hungary => "Adószám",
            EInvoiceCountry.Italy => "P.IVA",
            EInvoiceCountry.Croatia => "OIB",
            EInvoiceCountry.Slovakia => "IČ DPH",
            EInvoiceCountry.Romania => "CUI",
            EInvoiceCountry.Greece => "ΑΦΜ",
            EInvoiceCountry.Germany => id.StartsWith("DE", StringComparison.Ordinal) ? "USt-IdNr" : "Steuernummer",
            EInvoiceCountry.Mexico => "RFC",
            EInvoiceCountry.Singapore => "GST Reg No.",
            EInvoiceCountry.France => id.StartsWith("FR", StringComparison.Ordinal) ? "TVA" : "SIREN",
            _ => "VAT".Translate()
        };
    }

    private static string FormatName(IncomingEInvoice item)
    {
        var xrechnung = item.Profile?.Contains("xrechnung", StringComparison.OrdinalIgnoreCase) == true;
        return item.Format switch
        {
            EInvoiceSourceFormat.Zugferd => item.Country == EInvoiceCountry.France ? "Factur-X" : "ZUGFeRD",
            EInvoiceSourceFormat.Ubl => xrechnung ? "XRechnung" : "UBL",
            EInvoiceSourceFormat.Cii => xrechnung ? "XRechnung" : "CII",
            EInvoiceSourceFormat.KsefFa3 => "FA(3)",
            EInvoiceSourceFormat.NavInvoiceData => "NAV",
            EInvoiceSourceFormat.FatturaPa => "FatturaPA",
            EInvoiceSourceFormat.MyData => "myDATA",
            EInvoiceSourceFormat.Cfdi => string.IsNullOrWhiteSpace(item.Profile) ? "CFDI" : item.Profile,
            _ => string.Empty
        };
    }

    private static DateTime Local(DateTime time) => time.Kind == DateTimeKind.Utc ? time.ToLocalTime() : time;

    private static bool Fetches(CompanyData data, EInvoiceCountry country) =>
        data.Settings.EInvoicing?.For(country) is { } settings
        && (settings is GermanyEInvoiceSettings german ? german.WatchMailbox : settings.Enabled && settings.FetchIncoming);

    private string SubtitleFor(CompanyData data, EInvoiceCountry? country, DateTime now)
    {
        if (country is not { } c)
            return string.Empty;
        var settings = data.Settings.EInvoicing?.For(c);
        var company = string.IsNullOrWhiteSpace(data.Settings.Company.Name) ? "your company".Translate() : data.Settings.Company.Name;
        var from = settings switch
        {
            FranceEInvoiceSettings { Enabled: true, ReceivingAddress.Length: > 0 } france =>
                "From {0}, sent to {1}".TranslateFormat(FrenchPlatforms.For(france.Platform).Name, france.ReceivingAddress),
            GermanyEInvoiceSettings { WatchMailbox: true, MailboxAddress.Length: > 0 } german =>
                "E-Rechnungen sent to {0}, and files you add".TranslateFormat(german.MailboxAddress),
            GermanyEInvoiceSettings => "E-Rechnungen and other e-invoice files you add".Translate(),
            { Enabled: true, FetchIncoming: true } => "From {0}, where {1} is the buyer".TranslateFormat(EInvoiceCountries.SystemName(c), company),
            _ => "E-invoice files you add".Translate()
        };
        if (!Fetches(data, c) || settings?.LastFetchedAt is not { } fetched)
            return from;
        var at = Local(fetched);
        var when = at.Date == now.Date
            ? "today at {0}".TranslateFormat(at.ToString("HH:mm", CultureInfo.CurrentCulture))
            : DateFormatService.Format(at);
        return "{0} · checked {1}, and every hour while Argo is open".TranslateFormat(from, when);
    }

    private void FillPanel()
    {
        if (_selectedRowKeep)
            return;
        IsMatching = false;
        IsRejecting = false;
        RejectReason = string.Empty;
        PanelProblem = null;
        Facts.Clear();
        Lines.Clear();
        Totals.Clear();
        _document = null;
        ShowSatStatus = false;
        SatStatusText = null;
        if (SelectedRow?.Item is not { } item || _data() is not { } data)
            return;

        _document = IncomingEInvoices.Read(item);
        IsReadable = _document != null;
        PanelTitle = string.IsNullOrWhiteSpace(item.SupplierName) ? item.FileName : item.SupplierName;
        var parts = new List<string> { NumberText(item) };
        if (item.IssueDate is { } issued)
            parts.Add(DateFormatService.Format(issued));
        if (FormatName(item) is { Length: > 0 } format)
            parts.Add(string.IsNullOrWhiteSpace(item.Profile) || item.Format != EInvoiceSourceFormat.Zugferd
                ? format
                : "{0}, profile {1}".TranslateFormat(format, ProfileName(item.Profile)));
        PanelSubtitle = string.Join(" · ", parts);
        PanelNote = item.Note?.Translate();
        PanelStatus = item.Status switch
        {
            IncomingEInvoiceStatus.AddedAsExpense => "Added as expense {0}.".TranslateFormat(item.ExpenseId ?? string.Empty),
            IncomingEInvoiceStatus.MatchedToExpense => "Matched to expense {0}.".TranslateFormat(item.ExpenseId ?? string.Empty),
            IncomingEInvoiceStatus.Rejected => "Rejected: {0}".TranslateFormat(item.RejectedReason ?? string.Empty),
            _ => null
        };

        if (item.Format == EInvoiceSourceFormat.Cfdi)
            FillCfdi(data, item, _document);
        else if (_document is { } document)
            FillDocument(item, document);

        var pdf = Core.EInvoicing.German.PdfEmbeddedFiles.IsPdf(item.File);
        OpenFileText = pdf ? "Open the PDF".Translate() : "Save the file".Translate();
        FileNote = item.Format == EInvoiceSourceFormat.Zugferd
            ? "The file is kept on the expense. Its XML is the invoice.".Translate()
            : "The file is kept on the expense.".Translate();

        var open = item.Status is IncomingEInvoiceStatus.New or IncomingEInvoiceStatus.NeedsALook;
        CanAdd = item.Status == IncomingEInvoiceStatus.New && _document != null;
        CanMatch = open;
        CanReject = item.Status == IncomingEInvoiceStatus.New && IncomingEInvoices.CanReject(data, Http);
        if (CanAdd)
            FillChoices(data, item, _document!);
        FillFrench(data, item);
    }

    private static string ProfileName(string profile) =>
        profile.Contains("en16931", StringComparison.OrdinalIgnoreCase) ? "EN 16931"
        : profile.Contains("extended", StringComparison.OrdinalIgnoreCase) ? "EXTENDED"
        : profile.Contains("basic", StringComparison.OrdinalIgnoreCase) ? "BASIC"
        : profile;

    private void FillDocument(IncomingEInvoice item, EInvoiceDocument document)
    {
        var currency = string.IsNullOrWhiteSpace(document.Currency) ? item.Currency : document.Currency;
        if (!string.IsNullOrWhiteSpace(item.SupplierTaxId))
            Facts.Add(new IncomingFact(TaxIdLabel(item.Country, item.SupplierTaxId), item.SupplierTaxId));
        if (document.Delivery?.Date is { } delivered)
            Facts.Add(new IncomingFact("Delivered".Translate(), DateFormatService.Format(delivered.ToDateTime(TimeOnly.MinValue))));
        if (document.DueDate is { } due)
        {
            var text = DateFormatService.Format(due.ToDateTime(TimeOnly.MinValue));
            if (!string.IsNullOrWhiteSpace(document.PaymentTerms))
                text += ", " + document.PaymentTerms.Trim();
            Facts.Add(new IncomingFact("Due".Translate(), text));
        }
        if (document.PaymentInstructions.SelectMany(p => p.CreditTransfers).FirstOrDefault() is { AccountId.Length: > 0 } account)
            Facts.Add(new IncomingFact("Pay to".Translate(), Grouped(account.AccountId)));

        foreach (var line in document.Lines)
        {
            var name = string.IsNullOrWhiteSpace(line.Name) ? line.Description ?? string.Empty : line.Name;
            Lines.Add(new IncomingLineRow(name, $"{line.Quantity.ToString("0.###", CultureInfo.CurrentCulture)} {UnitSymbol(line.UnitCode)}".Trim(),
                CurrencyInfo.FormatAmount(line.NetAmount, currency)));
        }
        Totals.Add(new IncomingTotalRow("Net".Translate(), CurrencyInfo.FormatAmount(document.Totals.TaxExclusive, currency), false));
        foreach (var vat in document.VatBreakdown)
            Totals.Add(new IncomingTotalRow("VAT {0}%".TranslateFormat(vat.Rate.ToString("0.##", CultureInfo.CurrentCulture)),
                CurrencyInfo.FormatAmount(vat.TaxAmount, currency), false));
        Totals.Add(new IncomingTotalRow("Total".Translate(), CurrencyInfo.FormatAmount(IncomingEInvoices.Payable(document), currency), true));
    }

    private static string Grouped(string iban)
    {
        var bare = iban.Replace(" ", string.Empty);
        return string.Join(' ', Enumerable.Range(0, (bare.Length + 3) / 4).Select(i => bare.Substring(i * 4, Math.Min(4, bare.Length - i * 4))));
    }

    // Common UN/ECE unit codes read as the symbols people write; anything else shows its code.
    private static string UnitSymbol(string? code) => code switch
    {
        null or "" or "C62" or "H87" or "EA" or "XPP" => string.Empty,
        "MTK" => "m²",
        "MTQ" => "m³",
        "MTR" => "m",
        "KGM" => "kg",
        "LTR" => "l",
        "HUR" => "h",
        "DAY" => "d",
        "MON" => "mo",
        "KMT" => "km",
        "TNE" => "t",
        "SET" => "set",
        _ => code
    };

    private void FillChoices(CompanyData data, IncomingEInvoice item, EInvoiceDocument document)
    {
        var suggested = IncomingExpenses.Suggest(data, item, document, Rules);
        var (_, how) = IncomingEInvoices.MatchSupplier(data, item.SupplierTaxId, item.SupplierName);

        SupplierOptions.Clear();
        SupplierOptions.Add(new EInvoicingChoice<string?>(null, "New supplier: {0}".TranslateFormat(item.SupplierName)));
        foreach (var supplier in data.Suppliers.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase))
            SupplierOptions.Add(new EInvoicingChoice<string?>(supplier.Id, supplier.Name));
        SelectedSupplier = SupplierOptions.FirstOrDefault(s => s.Value == suggested.SupplierId) ?? SupplierOptions[0];
        SupplierNote = suggested.SupplierId == null
            ? "A new supplier is made from the invoice.".Translate()
            : how == IncomingSupplierMatch.TaxNumber
                ? "Matched by {0}".TranslateFormat(TaxIdLabel(item.Country, item.SupplierTaxId))
                : "Matched by name".Translate();

        CategoryOptions.Clear();
        CategoryOptions.Add(new EInvoicingChoice<string?>(null, "No category".Translate()));
        foreach (var category in data.Categories.Where(c => c.Type == CategoryType.Expense).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            CategoryOptions.Add(new EInvoicingChoice<string?>(category.Id, category.Name));
        SelectedCategory = CategoryOptions.FirstOrDefault(c => c.Value == suggested.CategoryId) ?? CategoryOptions[0];

        TaxCodeOptions.Clear();
        ShowTaxCode = IncomingExpenses.HasOneRate(document);
        var date = document.IssueDate == default ? Now() : document.IssueDate.ToDateTime(TimeOnly.MinValue);
        foreach (var code in IncomingExpenses.PurchaseCodes(data, date, Rules))
            TaxCodeOptions.Add(new EInvoicingChoice<string?>(code.Id, code.Name));
        SelectedTaxCode = TaxCodeOptions.FirstOrDefault(c => c.Value == suggested.TaxCodeId) ?? TaxCodeOptions.FirstOrDefault();
        TaxCodeNote = ShowTaxCode ? null : "Each line keeps the VAT rate the invoice gives it.".Translate();
        SelectedPayFrom = suggested.PaymentMethod.GetDisplayName();
    }

    [RelayCommand]
    private async Task AddAsExpense()
    {
        if (SelectedRow?.Item is not { } item || _data() is not { } data || !CanAdd)
            return;
        if (!CanTurnIntoExpenses())
        {
            OpenUpgrade();
            return;
        }

        IncomingExpenseResult result;
        try
        {
            result = IncomingExpenses.Add(data, item, new IncomingExpenseChoices
            {
                SupplierId = SelectedSupplier?.Value,
                CategoryId = SelectedCategory?.Value,
                TaxCodeId = ShowTaxCode ? SelectedTaxCode?.Value : null,
                PaymentMethod = PaymentMethodExtensions.ParseDisplayName(SelectedPayFrom)
            }, Rules, RateFor);
        }
        catch (InvalidOperationException ex)
        {
            PanelProblem = ex.Message.Translate();
            return;
        }

        RecordUndo("Add supplier invoice {0} as an expense".TranslateFormat(item.Number),
            () => { result.Undo(data); AfterChange(); },
            () => { result.Redo(data); AfterChange(); });
        MarkChanged(true);
        Message = "Added invoice {0} as expense {1}.".TranslateFormat(item.Number, result.Expense.Id);
        AfterChange();
        await ClassifyForMyData(data, item);
    }

    [RelayCommand]
    private void StartMatch()
    {
        if (SelectedRow?.Item is not { } item || _data() is not { } data)
            return;
        MatchChoices.Clear();
        foreach (var expense in IncomingEInvoices.MatchCandidates(data, item))
        {
            var supplier = expense.SupplierId == null ? null : data.GetSupplier(expense.SupplierId)?.Name;
            var label = string.Join(" · ", new[] { DateFormatService.Format(expense.Date), supplier, CurrencyInfo.FormatAmount(expense.Total, expense.OriginalCurrency), expense.Description }
                .Where(p => !string.IsNullOrWhiteSpace(p)));
            MatchChoices.Add(new IncomingMatchChoice(expense, label));
        }
        SelectedMatch = MatchChoices.FirstOrDefault();
        IsRejecting = false;
        IsMatching = true;
        PanelProblem = MatchChoices.Count == 0 ? "There are no expenses to match this invoice to yet.".Translate() : null;
    }

    [RelayCommand]
    private void CancelMatch() => IsMatching = false;

    [RelayCommand]
    private async Task ConfirmMatch()
    {
        if (SelectedRow?.Item is not { } item || _data() is not { } data || SelectedMatch?.Expense is not { } expense)
            return;
        var previousReference = expense.ReferenceNumber;
        var previousStatus = item.Status;
        var receipt = IncomingEInvoices.MatchToExpense(data, item, expense);
        RecordUndo("Match supplier invoice {0} to an expense".TranslateFormat(item.Number),
            () => { IncomingEInvoices.Unmatch(data, item, expense, receipt, previousReference); item.Status = previousStatus; AfterChange(); },
            () => { IncomingEInvoices.MatchToExpense(data, item, expense); AfterChange(); });
        MarkChanged(true);
        Message = "Matched invoice {0} to expense {1}.".TranslateFormat(item.Number, expense.Id);
        AfterChange();
        await ClassifyForMyData(data, item);
    }

    // Greece asks every business to classify the invoices it receives in myDATA, which Argo does as the invoice becomes an expense.
    private async Task ClassifyForMyData(CompanyData data, IncomingEInvoice item)
    {
        if (!GreekExpenses.Applies(data, item) || !CanClassifyExpenses())
            return;
        if (await GreekExpenses.ClassifyAsync(data, item, Http) is { } result)
            Message = Message + " " + result.Summary.Translate();
    }

    [RelayCommand]
    private void StartReject()
    {
        IsMatching = false;
        PanelProblem = null;
        RejectReason = string.Empty;
        IsRejecting = true;
    }

    [RelayCommand]
    private void CancelReject() => IsRejecting = false;

    [RelayCommand]
    private async Task ConfirmReject()
    {
        if (SelectedRow?.Item is not { } item || _data() is not { } data)
            return;
        if (string.IsNullOrWhiteSpace(RejectReason))
        {
            PanelProblem = "Say why you're rejecting it, so the supplier knows what to fix.".Translate();
            return;
        }
        var result = await IncomingEInvoices.RejectAsync(data, item, RejectReason.Trim(), Http);
        if (!result.Ok)
        {
            PanelProblem = (result.Summary ?? IncomingEInvoices.CannotRejectText).Translate();
            return;
        }
        MarkChanged(false);
        Message = "Rejected invoice {0}.".TranslateFormat(item.Number);
        AfterChange();
    }

    [RelayCommand]
    private async Task OpenTheFile()
    {
        if (SelectedRow?.Item is not { File.Length: > 0 } item)
            return;
        var name = string.IsNullOrWhiteSpace(item.FileName) ? item.Number + ".xml" : item.FileName;
        if (Core.EInvoicing.German.PdfEmbeddedFiles.IsPdf(item.File))
            await OpenFile(name, item.File);
        else
            await SaveFile(name, item.File);
    }

    [RelayCommand]
    private async Task Check()
    {
        if (IsChecking)
            return;
        IsChecking = true;
        try
        {
            await CheckNow();
        }
        finally
        {
            IsChecking = false;
        }
        Refresh();
    }

    /// <summary>Adds files the owner picked or dropped, and says what it found.</summary>
    public void AddFiles(IEnumerable<(string FileName, byte[] Content)> files)
    {
        if (_data() is not { } data)
            return;
        var before = IncomingEInvoices.All(data).Select(i => i.Id).ToHashSet();
        var added = IncomingEInvoices.AddFiles(data, files.ToList(), Now().ToUniversalTime());
        if (added.Added > 0)
            MarkChanged(false);
        var parts = new List<string>();
        if (added.Added > 0)
            parts.Add(added.Added == 1 ? "Added 1 invoice.".Translate() : "Added {0} invoices.".TranslateFormat(added.Added));
        if (added.AlreadyThere > 0)
            parts.Add(added.AlreadyThere == 1 ? "1 was already listed.".Translate() : "{0} were already listed.".TranslateFormat(added.AlreadyThere));
        if (added.NotInvoices > 0)
            parts.Add(added.NotInvoices == 1 ? "1 file isn't an e-invoice.".Translate() : "{0} files aren't e-invoices.".TranslateFormat(added.NotInvoices));
        Message = string.Join(" ", parts);
        Refresh();
        var fresh = IncomingEInvoices.All(data).Where(i => !before.Contains(i.Id)).ToList();
        if (fresh.Any(MexicoIncoming.CanCheckStatus))
            SatChecks = CheckWithTheSatAsync(data, fresh);
    }

    private void AfterChange()
    {
        Refresh();
        FillPanel();
        _changed?.Invoke();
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
}
