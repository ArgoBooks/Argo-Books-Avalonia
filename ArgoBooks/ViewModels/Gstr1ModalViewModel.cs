using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A file the GSTR-1 window offers to save: the picker's title, the name it suggests, and its kind.</summary>
public sealed record Gstr1SaveRequest(string Title, string SuggestedName, string Extension, string TypeName);

/// <summary>Something to fix before filing, with a way to open the invoice it is fixed in.</summary>
public sealed partial class Gstr1ProblemRow(string text, Action? open) : ObservableObject
{
    public string Text { get; } = text;

    public bool CanOpen => open != null;

    [RelayCommand]
    private void Open() => open?.Invoke();
}

/// <summary>
/// The GSTR-1 and IFF window (screens S15 and S16): the return's tables with the documents behind each, the HSN summary and the documents issued,
/// worked out from the books as they are now, with the upload file, the Excel workbook and a PDF to download.
/// </summary>
public partial class Gstr1ModalViewModel : ViewModelBase
{
    public const string UpgradeSource = "gst-return-file";

    private readonly Func<CompanyData?> _data;
    private readonly SalesTaxRulesService _rules;
    private readonly Func<bool> _hasPremium;
    private readonly Func<Gstr1SaveRequest, Task<string?>> _pickFile;
    private readonly Action<string> _openUpgrade;
    private readonly Action<GstReturnEntry> _markFiled;
    private readonly Func<string, Task<bool>> _confirmReplace;
    private GstReturnEntry? _entry;
    private List<GstHsnRow> _hsnBusinesses = [];
    private List<GstHsnRow> _hsnConsumers = [];

    public Gstr1ModalViewModel() : this(() => App.CompanyManager?.CompanyData, SalesTaxRulesService.Shared, () => App.HasPremiumFeatures)
    {
    }

    /// <param name="pickFile">Asks where to save a file and gives back its full path, or null when the owner cancels.</param>
    /// <param name="markFiled">Opens the window that records the filing.</param>
    /// <param name="confirmReplace">Asks, with the message given, whether files from an earlier download may be replaced, and gives back the answer.</param>
    public Gstr1ModalViewModel(Func<CompanyData?> data, SalesTaxRulesService rules, Func<bool>? hasPremium = null,
        Func<Gstr1SaveRequest, Task<string?>>? pickFile = null, Action<string>? openUpgrade = null, Action<GstReturnEntry>? markFiled = null,
        Func<string, Task<bool>>? confirmReplace = null)
    {
        _data = data;
        _rules = rules;
        _hasPremium = hasPremium ?? (() => true);
        _pickFile = pickFile ?? PickWithStorageAsync;
        _openUpgrade = openUpgrade ?? App.OpenUpgradeModal;
        _markFiled = markFiled ?? (entry => App.GstFileModalViewModel?.Open(entry));
        _confirmReplace = confirmReplace ?? (message =>
            App.ConfirmDialogAsync("Replace the earlier files?".Translate(), message, "Replace".Translate(), "Cancel".Translate()));
    }

    /// <summary>The return as worked out when the window opened.</summary>
    public Gstr1Return? Return { get; private set; }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTablesTab), nameof(IsHsnTab), nameof(IsDocumentsTab))]
    private int _tab;

    public bool IsTablesTab => Tab == 0;

    public bool IsHsnTab => Tab == 1;

    public bool IsDocumentsTab => Tab == 2;

    /// <summary>The IFF has no HSN summary or documents issued, so it shows the Tables tab alone.</summary>
    [ObservableProperty]
    private bool _showsTabs = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HsnShowsConsumers), nameof(HsnRows))]
    private bool _hsnShowsBusinesses = true;

    public bool HsnShowsConsumers
    {
        get => !HsnShowsBusinesses;
        set => HsnShowsBusinesses = !value;
    }

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _subtitle = "";

    public ObservableCollection<GstFormLine> Tables { get; } = [];

    [ObservableProperty]
    private GstFormLine _total = new() { Label = "" };

    [ObservableProperty]
    private string _nothingToReport = "";

    [ObservableProperty]
    private bool _hasNothingToReport;

    public ObservableCollection<Gstr1ProblemRow> Problems { get; } = [];

    [ObservableProperty]
    private bool _hasProblems;

    public ObservableCollection<string> Notes { get; } = [];

    [ObservableProperty]
    private bool _hasNotes;

    [ObservableProperty]
    private string _resultLabel = "";

    [ObservableProperty]
    private string _resultAmount = "";

    public ObservableCollection<GstStep> Steps { get; } = [];

    public IReadOnlyList<GstHsnRow> HsnRows => HsnShowsBusinesses ? _hsnBusinesses : _hsnConsumers;

    public ObservableCollection<GstDocumentSeriesRow> DocumentsIssued { get; } = [];

    [ObservableProperty]
    private string _documentsIntro = "";

    [ObservableProperty]
    private bool _hasNoDocuments;

    [ObservableProperty]
    private bool _canDownloadFile;

    [ObservableProperty]
    private bool _canDownloadExcel;

    /// <summary>The upload file and workbook are Premium, so without it their buttons carry a lock and open the upgrade window.</summary>
    [ObservableProperty]
    private bool _showsPremiumLock;

    [ObservableProperty]
    private bool _canMarkFiled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    [ObservableProperty]
    private bool _messageIsError;

    public bool HasMessage => Message.Length > 0;

    public void Open(GstReturnEntry entry)
    {
        if (_data() is not { } data)
            return;

        _entry = entry;
        Show(Gstr1.Build(new GstReturnQuery(data, entry.Registration, entry.Return, _rules)), entry);
        Tab = 0;
        HsnShowsBusinesses = true;
        Message = "";
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void MarkAsFiled()
    {
        if (_entry is not { CanMarkFiled: true } entry)
            return;
        IsOpen = false;
        _markFiled(entry);
    }

    private void Show(Gstr1Return ret, GstReturnEntry entry)
    {
        Return = ret;
        var scheduled = entry.Return;
        string period = PeriodName(scheduled);
        Title = "{0} · {1}".TranslateFormat(scheduled.Rule.Name, period);
        Subtitle = (ret.IsIff
                ? "Optional sales to businesses. Amounts in ₹, from your books as they are now. Due {0}."
                : "Sales return. Amounts in ₹, from your books as they are now. Due {0}.")
            .TranslateFormat(scheduled.Due.ToString("d MMMM yyyy", CultureInfo.CurrentCulture));
        ShowsTabs = !ret.IsIff;

        Tables.Clear();
        foreach (var table in ret.Tables.Where(t => !t.IsEmpty))
        {
            Tables.Add(new GstFormLine
            {
                Number = table.Number,
                Label = TableName(table.Table, ret.PeriodEnd),
                A1 = table.Documents.ToString(CultureInfo.InvariantCulture),
                A2 = Amount(table.Taxable),
                A3 = Cell(table.Tax.Igst),
                A4 = Cell(table.Tax.Cgst),
                A5 = Cell(table.Tax.Sgst),
                Sources = Sources(ret, table.Table)
            });
        }

        var empty = ret.Tables.Where(t => t.IsEmpty).Select(t => t.Table == Gstr1Table.NotesUnregistered ? "{0} (consumers)".TranslateFormat(t.Number) : t.Number).ToList();
        // GSTR-1's 6C, deemed exports, has nothing Argo Books records, so it always has nothing to report.
        int at = empty.FindIndex(n => n.StartsWith('7') || n.StartsWith('8') || n.StartsWith('9'));
        empty.Insert(at < 0 ? empty.Count : at, "6C");
        NothingToReport = "Nothing to report in {0}.".TranslateFormat(JoinNumbers(empty));
        HasNothingToReport = empty.Count > 0;
        Total = new GstFormLine
        {
            Label = "Total".Translate(),
            IsTotal = true,
            A1 = ret.Total.Documents.ToString(CultureInfo.InvariantCulture),
            A2 = Amount(ret.Total.Taxable),
            A3 = Amount(ret.Total.Tax.Igst),
            A4 = Amount(ret.Total.Tax.Cgst),
            A5 = Amount(ret.Total.Tax.Sgst)
        };

        Problems.Clear();
        foreach (var problem in ret.Problems)
            Problems.Add(new Gstr1ProblemRow(DueDatesModalViewModel.Show(problem.Text), OpenerFor(problem)));
        HasProblems = Problems.Count > 0;

        // The portal takes the IFF only until its day, so a missed one leaves these sales for the quarter's GSTR-1.
        bool closed = ret.IsIff && entry.Status == GstReturnStatus.NotFiled;
        Notes.Clear();
        if (closed)
            Notes.Add("The IFF closed on {0}, so these sales go in the quarter's GSTR-1.".TranslateFormat(scheduled.Due.ToString("d MMMM yyyy", CultureInfo.CurrentCulture)));
        else if (ret.IsIff)
            Notes.Add("Report sales to businesses now so they get their credit this month. Everything else goes in the quarter's GSTR-1.".Translate());
        if (ret.IsNil)
            Notes.Add("There's nothing to report, so this can be filed as a nil return.".Translate());
        foreach (DueText note in ret.Notes)
            Notes.Add(DueDatesModalViewModel.Show(note));
        HasNotes = Notes.Count > 0;

        ResultLabel = (ret.IsIff ? "Tax on your {0} sales to businesses" : "Tax on your {0} sales").TranslateFormat(MonthsName(scheduled));
        ResultAmount = CurrencyInfo.FormatAmount(ret.TaxOnSales, "INR");

        Steps.Clear();
        foreach (var (number, text) in StepsFor(ret, scheduled))
            Steps.Add(new GstStep(number, text));

        _hsnBusinesses = HsnRowsOf(ret.HsnBusinesses);
        _hsnConsumers = HsnRowsOf(ret.HsnConsumers);
        OnPropertyChanged(nameof(HsnRows));

        DocumentsIssued.Clear();
        foreach (var range in ret.DocumentsIssued)
        {
            DocumentsIssued.Add(new GstDocumentSeriesRow(DocumentName(range.Series), range.From, range.To,
                range.Total.ToString(CultureInfo.InvariantCulture), range.Cancelled.ToString(CultureInfo.InvariantCulture),
                range.Issued.ToString(CultureInfo.InvariantCulture)));
        }

        DocumentsIntro = "Every document number used in {0}, including cancelled ones. GSTR-1 reports them as table 13.".TranslateFormat(MonthsName(scheduled));
        HasNoDocuments = DocumentsIssued.Count == 0;

        ShowsPremiumLock = !_hasPremium();
        CanDownloadExcel = !ret.IsNil;
        CanDownloadFile = !ret.IsNil && !ret.HasProblems && !closed;
        CanMarkFiled = entry.CanMarkFiled;
    }

    private Action? OpenerFor(Gstr1Problem problem) => problem is { Record: Gstr1RecordKind.Invoice, RecordId: { } id }
        ? () =>
        {
            IsOpen = false;
            App.InvoiceModalsViewModel?.OpenViewInvoice(id);
        }
        : null;

    private static IEnumerable<(string, string)> StepsFor(Gstr1Return ret, ScheduledReturn scheduled)
    {
        string year = IndiaFinancialYear.NameOf(scheduled.PeriodStart);
        string month = scheduled.PeriodEnd.ToString("MMMM", CultureInfo.CurrentCulture);
        yield return ("1", "Download the file for the GST portal below.".Translate());
        yield return ("2", (ret.IsIff
                ? "For the IFF, on gst.gov.in open Services › Returns › Returns Dashboard, choose {0} and {1}, and under Invoice Furnishing Facility choose Prepare Offline."
                : "For GSTR-1, on gst.gov.in open Services › Returns › Returns Dashboard, choose {0} and {1}, and under GSTR-1 choose Prepare Offline.")
            .TranslateFormat(year, month));
        yield return ("3", "Upload the file and wait until its status is Processed.".Translate());
        yield return ("4", (ret.IsIff
            ? "Back in the IFF, choose Generate IFF Summary, check the totals match this window, and file with EVC or DSC."
            : "Back in GSTR-1, choose Generate Summary, check the totals match this window, and file with EVC or DSC.").Translate());
        yield return ("5", "Click Mark as filed and paste the ARN.".Translate());
    }

    private static string TableName(Gstr1Table table, DateTime periodEnd) => (table switch
    {
        Gstr1Table.B2b => "Sales to registered businesses",
        Gstr1Table.B2bReverseCharge => "Sales to registered businesses on reverse charge",
        Gstr1Table.B2cl => periodEnd >= Gstr1.LowerB2clLimitFrom
            ? "Sales over ₹1 lakh to consumers in other states"
            : "Sales over ₹2.5 lakh to consumers in other states",
        Gstr1Table.Exports => "Exports",
        Gstr1Table.Sez => "Sales to SEZ units and developers",
        Gstr1Table.B2cs => "Other sales to consumers",
        Gstr1Table.NilExempt => "Nil-rated, exempt and non-GST sales",
        Gstr1Table.NotesRegistered => "Credit and debit notes, registered",
        _ => "Credit and debit notes, consumers"
    }).Translate();

    private static string DocumentName(IndiaDocumentKind kind) => (kind switch
    {
        IndiaDocumentKind.BillOfSupply => "Bills of supply",
        IndiaDocumentKind.CreditNote => "Credit notes",
        IndiaDocumentKind.DebitNote => "Debit notes",
        IndiaDocumentKind.SelfInvoice => "Invoices for inward supply from unregistered persons (self-invoices)",
        IndiaDocumentKind.PaymentVoucher => "Payment vouchers",
        _ => "Invoices for outward supply"
    }).Translate();

    /// <summary>The documents behind a table, or for tables 7 and 8 their totals by state and rate.</summary>
    private static IReadOnlyList<GstFormSource> Sources(Gstr1Return ret, Gstr1Table table)
    {
        if (table == Gstr1Table.B2cs)
        {
            return ret.B2cs.Select(r => new GstFormSource($"{r.Place.PlaceOfSupply} · {Percent(r.Rate)}", "", "", Amount(r.Taxable),
                Cell(r.Tax.Igst), Cell(r.Tax.Cgst), Cell(r.Tax.Sgst))).ToList();
        }

        if (table == Gstr1Table.NilExempt)
        {
            return ret.Nil.Select(r => new GstFormSource(NilRowName(r),
                "Nil-rated {0} · exempt {1} · non-GST {2}".TranslateFormat(Amount(r.Amounts.Nil), Amount(r.Amounts.Exempt), Amount(r.Amounts.NonGst)),
                "", Amount(r.Amounts.Total), "", "", "")).ToList();
        }

        var invoices = ret.Documents.ToDictionary(d => d.Id, d => d.Number);
        return ret.Documents.Where(d => d.Table == table).Select(d =>
        {
            string rates = string.Join(", ", d.Items.Select(i => Percent(i.Rate)));
            var detail = d.IsNote
                ? new[] { d.Gstin ?? "", "against {0}".TranslateFormat(d.InvoiceId is { } id && invoices.TryGetValue(id, out var number) ? number : d.InvoiceId ?? ""),
                    d.PlaceOfSupply.PlaceOfSupply, rates }
                : [d.Gstin ?? "", d.PlaceOfSupply.PlaceOfSupply, rates, d.ExportType ?? "", "invoice value {0}".TranslateFormat(Amount(d.Value))];
            string who = d.CustomerName.Length > 0 ? $" · {d.CustomerName}" : "";
            return new GstFormSource($"{d.Number} · {DateFormatService.Format(d.Date)}{who}", string.Join(" · ", detail.Where(p => p.Length > 0)),
                "", Amount(d.Taxable), Cell(d.Tax.Igst), Cell(d.Tax.Cgst), Cell(d.Tax.Sgst));
        }).ToList();
    }

    private static string NilRowName(Gstr1NilRow row) => (row.InterState, row.ToBusinesses) switch
    {
        (true, true) => "To businesses in other states".Translate(),
        (false, true) => "To businesses in your state".Translate(),
        (true, false) => "To consumers in other states".Translate(),
        _ => "To consumers in your state".Translate()
    };

    private static List<GstHsnRow> HsnRowsOf(IReadOnlyList<Gstr1HsnRow> rows)
    {
        var list = rows.Select(r => new GstHsnRow(r.Hsn, r.Description, r.Unit, r.Quantity.ToString("0.###", CultureInfo.CurrentCulture),
            Percent(r.Rate), Amount(r.Taxable), Cell(r.Tax.Igst), Cell(r.Tax.Cgst), Cell(r.Tax.Sgst))).ToList();
        if (rows.Count > 0)
        {
            list.Add(new GstHsnRow("", "Total".Translate(), "", "", "", Amount(rows.Sum(r => r.Taxable)), Amount(rows.Sum(r => r.Tax.Igst)),
                Amount(rows.Sum(r => r.Tax.Cgst)), Amount(rows.Sum(r => r.Tax.Sgst)), true));
        }

        return list;
    }

    private static string JoinNumbers(IReadOnlyList<string> numbers) => numbers.Count switch
    {
        0 => "",
        1 => numbers[0],
        _ => "{0} and {1}".TranslateFormat(string.Join(", ", numbers.Take(numbers.Count - 1)), numbers[^1])
    };

    /// <summary>The period as the title gives it: December 2026, or October to December 2026 for a quarter.</summary>
    private static string PeriodName(ScheduledReturn ret)
    {
        var culture = CultureInfo.CurrentCulture;
        return ret.PeriodStart.Month == ret.PeriodEnd.Month && ret.PeriodStart.Year == ret.PeriodEnd.Year
            ? ret.PeriodStart.ToString("MMMM yyyy", culture)
            : "{0} to {1}".TranslateFormat(ret.PeriodStart.ToString("MMMM", culture), ret.PeriodEnd.ToString("MMMM yyyy", culture));
    }

    /// <summary>The period's months on their own: December, or October to December.</summary>
    private static string MonthsName(ScheduledReturn ret)
    {
        var culture = CultureInfo.CurrentCulture;
        return ret.PeriodStart.Month == ret.PeriodEnd.Month
            ? ret.PeriodStart.ToString("MMMM", culture)
            : "{0} to {1}".TranslateFormat(ret.PeriodStart.ToString("MMMM", culture), ret.PeriodEnd.ToString("MMMM", culture));
    }

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, "INR");

    private static string Cell(decimal amount) => amount == 0 ? "" : Amount(amount);

    private static string Percent(decimal rate) => rate.ToString("0.##", CultureInfo.CurrentCulture) + "%";

    [RelayCommand]
    private async Task DownloadFileAsync()
    {
        if (Return is not { } ret || !CanDownloadFile)
            return;
        if (!_hasPremium())
        {
            _openUpgrade(UpgradeSource);
            return;
        }

        var parts = Gstr1File.Parts(ret);
        Gstr1EarlierFiles earlier = new([], []);
        await SaveAsync(new Gstr1SaveRequest("Save the file for the GST portal".Translate(), parts[0].FileName, "json", "JSON"), async path =>
        {
            await File.WriteAllTextAsync(path, parts[0].Json, new UTF8Encoding(false));
            string folder = Path.GetDirectoryName(path) ?? "";
            foreach (var part in parts.Skip(1))
                await File.WriteAllTextAsync(Path.Combine(folder, part.FileName), part.Json, new UTF8Encoding(false));
            // A part an earlier download made and this one doesn't would be uploaded with figures that are out of date.
            foreach (var name in earlier.Stale)
                File.Delete(Path.Combine(folder, name));
        }, name => parts.Count > 1
            ? "Your file was over 5 MB, so Argo Books made {0} files. Upload them one after the other.".TranslateFormat(parts.Count.ToString(CultureInfo.CurrentCulture))
            : "Saved {0}. Upload it on the GST portal.".TranslateFormat(name), async path =>
        {
            string folder = Path.GetDirectoryName(path) ?? "";
            var names = Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>() : [];
            earlier = Gstr1File.EarlierFiles(ret, parts, Path.GetFileName(path), names);
            return !earlier.Any || await _confirmReplace(
                "This folder already has files from an earlier download of this return: {0}. Saving replaces them, so only the new files are left to upload."
                    .TranslateFormat(string.Join(", ", earlier.Replaced.Concat(earlier.Stale))));
        });
    }

    [RelayCommand]
    private async Task DownloadExcelAsync()
    {
        if (Return is not { } ret || !CanDownloadExcel)
            return;
        if (!_hasPremium())
        {
            _openUpgrade(UpgradeSource);
            return;
        }

        await SaveAsync(new Gstr1SaveRequest("Save the Excel workbook".Translate(), Gstr1Workbook.FileName(ret), "xlsx", "Excel"), async path =>
        {
            await using var stream = File.Create(path);
            Gstr1Workbook.Save(ret, stream);
        }, name => "Saved {0}.".TranslateFormat(name));
    }

    [RelayCommand]
    private async Task DownloadPdfAsync()
    {
        if (Return is not { } ret || _data() is not { } data)
            return;

        string name = Path.ChangeExtension(Gstr1File.FileName(ret), ".pdf");
        var print = Print(data.Settings.Company.Name, ret);
        await SaveAsync(new Gstr1SaveRequest("Save the return".Translate(), name, "pdf", "PDF"), async path =>
        {
            byte[] bytes = await Task.Run(() => SalesTaxFormPdfRenderer.Render(print));
            await File.WriteAllBytesAsync(path, bytes);
        }, saved => "Saved {0}.".TranslateFormat(saved));
    }

    /// <param name="mayWrite">Says whether the file may be written to the path picked, or whether nothing is saved after all.</param>
    private async Task SaveAsync(Gstr1SaveRequest request, Func<string, Task> write, Func<string, string> saved, Func<string, Task<bool>>? mayWrite = null)
    {
        try
        {
            var path = await _pickFile(request);
            if (path == null || (mayWrite != null && !await mayWrite(path)))
                return;
            await write(path);
            MessageIsError = false;
            Message = saved(Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "India.Gstr1." + request.Extension);
            MessageIsError = true;
            Message = "The file couldn't be saved. Try another folder.".Translate();
        }
    }

    private SalesTaxFormPrint Print(string company, Gstr1Return ret)
    {
        var tables = Tables.Select(t => new SalesTaxFormPrintLine(t.Number, t.Label, Amount(TaxOf(ret, t.Number, t.Label)),
            "{0} documents · taxable value {1}".TranslateFormat(t.A1, t.A2), false,
            t.Sources.Select(s => new SalesTaxFormPrintSource(s.Title, s.A2)).ToList())).ToList();
        tables.Add(new SalesTaxFormPrintLine("", Total.Label, Amount(ret.Total.Tax.Total),
            "{0} documents · taxable value {1}".TranslateFormat(Total.A1, Total.A2), true, []));
        var sections = new List<SalesTaxFormPrintSection> { new("Tables".Translate(), tables) };
        if (!ret.IsIff)
        {
            sections.Add(HsnSection("HSN summary, to businesses (B2B)".Translate(), ret.HsnBusinesses));
            sections.Add(HsnSection("HSN summary, to consumers (B2C)".Translate(), ret.HsnConsumers));
            sections.Add(new SalesTaxFormPrintSection("Documents issued".Translate(), DocumentsIssued.Select(d => new SalesTaxFormPrintLine("13", d.Document,
                d.Issued, "{0} to {1} · {2} in all, {3} cancelled".TranslateFormat(d.From, d.To, d.Total, d.Cancelled), false, [])).ToList()));
        }

        return new SalesTaxFormPrint(Title, Subtitle, company, sections, ResultLabel, ResultAmount, [.. Problems.Select(p => p.Text), .. Notes],
            "Prepared from your books in Argo Books. Argo Books doesn't send this return.".Translate());
    }

    private static decimal TaxOf(Gstr1Return ret, string number, string label) =>
        ret.Tables.FirstOrDefault(t => t.Number == number && TableName(t.Table, ret.PeriodEnd) == label)?.Tax.Total ?? 0m;

    private static SalesTaxFormPrintSection HsnSection(string title, IReadOnlyList<Gstr1HsnRow> rows) => new(title, rows.Select(r =>
        new SalesTaxFormPrintLine(r.Hsn, r.Description, Amount(r.Taxable),
            "{0} {1} · {2} · IGST {3} · CGST {4} · SGST {5}".TranslateFormat(r.Quantity.ToString("0.###", CultureInfo.CurrentCulture), r.Unit,
                Percent(r.Rate), Amount(r.Tax.Igst), Amount(r.Tax.Cgst), Amount(r.Tax.Sgst)), false, [])).ToList());

    internal static async Task<string?> PickWithStorageAsync(Gstr1SaveRequest request)
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return null;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = request.Title,
            SuggestedFileName = request.SuggestedName,
            DefaultExtension = request.Extension,
            FileTypeChoices = [new FilePickerFileType(request.TypeName) { Patterns = ["*." + request.Extension] }],
        });
        return file?.Path.LocalPath;
    }
}
