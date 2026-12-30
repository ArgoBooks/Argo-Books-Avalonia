using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.TaxReturn.India;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One row of a CMP-08 or GSTR-4 table, already formatted.</summary>
public sealed class CompositionLine
{
    public string Number { get; init; } = "";

    public required string Label { get; init; }

    public string Detail { get; init; } = "";

    public bool HasDetail => Detail.Length > 0;

    public bool IsTotal { get; init; }

    public string Value { get; init; } = "";

    public string Igst { get; init; } = "";

    public string Cgst { get; init; } = "";

    public string Sgst { get; init; } = "";

    /// <summary>True when its table has an IGST column, so the row leaves room for it.</summary>
    public bool ShowsIgst { get; init; }
}

/// <summary>One table of CMP-08 or GSTR-4, numbered as the form numbers it.</summary>
public sealed class CompositionCard
{
    public string Number { get; init; } = "";

    public required string Title { get; init; }

    public bool HasHeadings { get; init; } = true;

    public bool ShowsIgst { get; init; }

    public required IReadOnlyList<CompositionLine> Lines { get; init; }

    public string Note { get; init; } = "";

    public bool HasNote => Note.Length > 0;
}

/// <summary>A numbered step of the window's "How to file".</summary>
public sealed record CompositionStep(string Number, string Text);

/// <summary>The CMP-08 and GSTR-4 window for a composition dealer (S21): a quarter's payment and the year's return, from the books.</summary>
public partial class CompositionReturnModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly Func<DateTime> _today;
    private readonly SalesTaxRulesService _rules;
    private readonly GstReturnBooks _books;
    private readonly Func<bool> _allowed;
    private readonly Action _blocked;
    private readonly Func<string, string, Task<string?>> _savePath;
    private readonly Action<GstReturnEntry> _markFiled;
    private TaxRegistration? _registration;
    private DateTime _yearStart;
    private DateTime? _quarterStart;
    private GstReturnEntry? _cmp08;
    private GstReturnEntry? _gstr4;
    private ScheduledReturn? _quarter;
    private ScheduledReturn? _year;
    private string _currency = "INR";

    public CompositionReturnModalViewModel() : this(() => App.CompanyManager?.CompanyData, () => DateTime.Today, SalesTaxRulesService.Shared,
        GstReturnBooks.Shared, () => App.HasPremiumFeatures, () => App.OpenUpgradeModal("gst-return-file"), SavePathAsync,
        entry => App.GstFileModalViewModel?.Open(entry))
    {
    }

    /// <param name="allowed">Whether the plan includes the Excel download.</param>
    /// <param name="blocked">What the Excel download does when the plan doesn't include it.</param>
    /// <param name="savePath">Asks where to save a file with the suggested name and extension, and gives the path, or null when nothing was chosen.</param>
    /// <param name="markFiled">Opens the "File {0}" window for the return shown.</param>
    public CompositionReturnModalViewModel(Func<CompanyData?> data, Func<DateTime> today, SalesTaxRulesService rules, GstReturnBooks books,
        Func<bool> allowed, Action blocked, Func<string, string, Task<string?>> savePath, Action<GstReturnEntry> markFiled)
    {
        _data = data;
        _today = today;
        _rules = rules;
        _books = books;
        _allowed = allowed;
        _blocked = blocked;
        _savePath = savePath;
        _markFiled = markFiled;
    }

    /// <summary>Makes See the return on the GST Returns page open this window for CMP-08 and GSTR-4.</summary>
    public static void RegisterOpeners()
    {
        foreach (var returnId in new[] { CompositionReturns.Cmp08, CompositionReturns.Gstr4 })
        {
            GstReturnsPageViewModel.RegisterOpener("see:" + returnId, entry =>
            {
                if (entry != null)
                    App.CompositionReturnModalViewModel?.Open(entry);
            });
        }
    }

    #region Bound state

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCmp08Tab), nameof(IsGstr4Tab))]
    private int _tab;

    partial void OnTabChanged(int value) => ShowTab();

    public bool IsCmp08Tab => Tab == 0;

    public bool IsGstr4Tab => Tab == 1;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _subtitle = "";

    public ObservableCollection<CompositionCard> Cmp08Cards { get; } = [];

    public ObservableCollection<CompositionCard> Gstr4Cards { get; } = [];

    [ObservableProperty]
    private string _payInCash = "";

    /// <summary>The rate, the year's sales against the composition limit, and anything else about this quarter's figures.</summary>
    [ObservableProperty]
    private string _note = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    private string _warning = "";

    public bool HasWarning => Warning.Length > 0;

    [ObservableProperty]
    private IReadOnlyList<CompositionStep> _cmp08Steps = [];

    [ObservableProperty]
    private IReadOnlyList<CompositionStep> _gstr4Steps = [];

    [ObservableProperty]
    private bool _canMarkFiled;

    [ObservableProperty]
    private string _statusMessage = "";

    #endregion

    /// <summary>Opens the window on the return of a CMP-08 or GSTR-4 row, with the other return of the same financial year on its other tab.</summary>
    public void Open(GstReturnEntry entry)
    {
        if (_data() == null)
            return;

        _registration = entry.Registration;
        _yearStart = IndiaFinancialYear.StartOf(entry.Return.PeriodStart);
        _quarterStart = entry.Return.Rule.Id == CompositionReturns.Cmp08 ? entry.Return.PeriodStart : null;
        StatusMessage = "";
        Load();
        Tab = entry.Return.Rule.Id == CompositionReturns.Gstr4 ? 1 : 0;
        ShowTab();
        if (!IsOpen)
        {
            GstReturnsPageViewModel.FilingsChanged += OnFilingsChanged;
            IsOpen = true;
        }
    }

    private void OnFilingsChanged(object? sender, EventArgs e)
    {
        if (!IsOpen)
            return;
        Load();
        ShowTab();
    }

    private void Load()
    {
        if (_data() is not { } data || _registration is not { } reg)
            return;

        var today = _today().Date;
        _currency = SalesTaxRegistrations.CurrencyOf(data, reg, _rules);
        var entries = GstReturnList.For(data, reg, _yearStart, today, _rules, _books);
        var schedule = SalesTaxReturnSchedule.EndingBetween(data, reg, _yearStart, _yearStart.AddYears(1).AddDays(-1), _rules);
        var quarters = entries.Where(e => e.Return.Rule.Id == CompositionReturns.Cmp08 && e.Return.PeriodStart >= _yearStart).ToList();
        _cmp08 = _quarterStart is { } start ? quarters.FirstOrDefault(e => e.Return.PeriodStart == start) : quarters.MaxBy(e => e.Return.PeriodStart);
        _quarter = _cmp08?.Return
            ?? schedule.Where(r => r.Rule.Id == CompositionReturns.Cmp08 && r.PeriodStart <= today).MaxBy(r => r.PeriodStart)
            ?? schedule.FirstOrDefault(r => r.Rule.Id == CompositionReturns.Cmp08);
        _gstr4 = entries.FirstOrDefault(e => e.Return.Rule.Id == CompositionReturns.Gstr4 && e.Return.PeriodStart == _yearStart);
        _year = _gstr4?.Return ?? schedule.FirstOrDefault(r => r.Rule.Id == CompositionReturns.Gstr4);

        FillCmp08(data, reg, today);
        FillGstr4(data, reg, today);
        FillNote(data, reg, today);
    }

    private void ShowTab()
    {
        if (IsGstr4Tab && _year is { } year)
        {
            Title = "GSTR-4 · {0}".TranslateFormat(IndiaFinancialYear.NameOf(year.PeriodStart));
            Subtitle = _gstr4?.FiledOn is { } filed
                ? "Annual return for composition dealers. Filed {0}.".TranslateFormat(DateFormatService.Format(filed))
                : "Annual return for composition dealers. Due {0}.".TranslateFormat(DateFormatService.Format(year.Due));
            CanMarkFiled = _gstr4?.CanMarkFiled == true;
        }
        else if (_quarter is { } quarter)
        {
            Title = "CMP-08 · {0}".TranslateFormat(QuarterName(quarter, withYear: true));
            Subtitle = _cmp08?.FiledOn is { } filed
                ? "Quarterly payment for composition dealers. Filed {0}.".TranslateFormat(DateFormatService.Format(filed))
                : "Quarterly payment for composition dealers. Due {0}.".TranslateFormat(DateFormatService.Format(quarter.Due));
            CanMarkFiled = _cmp08?.CanMarkFiled == true;
        }
    }

    #region CMP-08

    private Cmp08Statement? _statement;
    private GstHeads _interest;

    private void FillCmp08(CompanyData data, TaxRegistration reg, DateTime today)
    {
        Cmp08Cards.Clear();
        if (_quarter is not { } quarter)
            return;

        decimal percent = CompositionReturns.PercentFor(reg, quarter.PeriodStart, _rules) ?? 0m;
        var statement = _cmp08?.Filed is { } filed && CompositionReturns.AsFiled(filed, percent) is { } copy
            ? copy
            : CompositionReturns.Statement(data, reg, quarter, _rules);
        _statement = statement;
        _interest = statement.InterestOn(_cmp08?.FiledOn ?? today, quarter.Rule.InterestPercent ?? 0m);

        bool igst = statement.Reverse.Tax.Igst != 0;
        GstHeads payable = statement.Payable;
        var lines = new List<CompositionLine>
        {
            Line("1", "Sales, including exempt".Translate(), statement.Outward, igst,
                statement.Exempt != 0 ? "{0} of it exempt".TranslateFormat(Number(statement.Exempt)) : ""),
            Line("2", "Purchases where you pay the GST (reverse charge)".Translate(), statement.Reverse, igst,
                igst ? "Imported services included".Translate() : ""),
            Taxes("3", "Tax to pay (1+2)".Translate(), payable, igst, total: true),
            Taxes("4", "Interest".Translate(), _interest, igst),
            Taxes("5", "Tax and interest (3+4)".Translate(), payable + _interest, igst, total: true),
        };
        Cmp08Cards.Add(new CompositionCard { Title = "Tax for the quarter".Translate(), ShowsIgst = igst, Lines = lines });
        PayInCash = CurrencyInfo.FormatAmount(statement.ToPay + _interest.Total, _currency);

        string year = IndiaFinancialYear.NameOf(quarter.PeriodStart);
        Cmp08Steps =
        [
            new("1", "On gst.gov.in, open Returns Dashboard, choose {0} and the quarter, and open CMP-08 › Prepare Online.".TranslateFormat(year)),
            new("2", "Enter the figures in the boxes numbered as here.".Translate()),
            new("3", "Pay and file with EVC. Click Mark as filed and enter the ARN.".Translate()),
        ];
    }

    private void FillNote(CompanyData data, TaxRegistration reg, DateTime today)
    {
        var parts = new List<string>();
        Warning = "";
        if (_quarter is { } quarter && CompositionReturns.PercentFor(reg, quarter.PeriodStart, _rules) is { } percent)
            parts.Add("Composition is {0} of sales: {1} CGST and {1} SGST.".TranslateFormat(Percent(percent), Percent(percent / 2m)));

        var yearEnd = _yearStart.AddYears(1).AddDays(-1);
        bool thisYear = today <= yearEnd;
        decimal sold = CompositionReturns.SalesBetween(data, reg, _yearStart, thisYear ? today : yearEnd, _rules).Total;
        string soldText = GstReturnsPageViewModel.Whole(sold, _currency);
        if (!thisYear)
        {
            parts.Add("You sold {0} in {1}.".TranslateFormat(soldText, IndiaFinancialYear.NameOf(_yearStart)));
        }
        else if (CompositionReturns.LimitFor(data, reg, _rules) is { } limit)
        {
            string most = IndiaIncomeTax.Limit(limit).Replace(" ", "\u00A0", StringComparison.Ordinal);
            parts.Add(sold > limit
                ? "You've sold {0} this year, over the {1} limit.".TranslateFormat(soldText, most)
                : "You've sold {0} this year, under the {1} limit.".TranslateFormat(soldText, most));
            // The warning comes early, since the scheme ends on the day the limit is passed (CGST Act s.10(3)).
            if (sold >= limit * 0.9m)
                Warning = "You've sold {0} this year. Past {1} you must leave composition and register for regular GST.".TranslateFormat(soldText, most);
        }

        if (_statement is { } statement)
        {
            if (statement.Exempt != 0 && !CompositionReturns.LevyOnExempt(reg))
                parts.Add("Exempt sales count in line 1 but pay no composition tax.".Translate());
            if (statement.Payable.Total < 0)
                parts.Add("The tax comes to less than nothing, so the portal carries it to the next quarter.".Translate());
        }

        Note = string.Join(" ", parts);
    }

    #endregion

    #region GSTR-4

    private Gstr4Return? _annual;

    private void FillGstr4(CompanyData data, TaxRegistration reg, DateTime today)
    {
        Gstr4Cards.Clear();
        if (_year is not { } year)
            return;

        var annual = CompositionReturns.Annual(data, reg, year, today, _rules);
        _annual = annual;

        bool purchasesIgst = annual.Purchases.Any(p => p.Amount.Tax.Igst != 0);
        var purchases = annual.Purchases.Where(p => p.Table == Gstr4Table.Registered)
            .GroupBy(p => p.Gstin)
            .Select(g => Line("4A", g.First().Supplier, Sum(g.Select(p => p.Amount)), purchasesIgst, g.Key ?? ""))
            .ToList();
        if (purchases.Count == 0)
            purchases.Add(Line("4A", "From registered suppliers".Translate(), default, purchasesIgst));
        GstValue Table(Gstr4Table table) => Sum(annual.Purchases.Where(p => p.Table == table).Select(p => p.Amount));
        purchases.Add(Line("4B", "Reverse charge, from registered suppliers".Translate(), Table(Gstr4Table.RegisteredReverse), purchasesIgst));
        purchases.Add(Line("4C", "From unregistered suppliers".Translate(), Table(Gstr4Table.Unregistered), purchasesIgst));
        purchases.Add(Line("4D", "Imported services".Translate(), Table(Gstr4Table.ImportedServices), purchasesIgst));
        Gstr4Cards.Add(new CompositionCard
        {
            Number = "4", Title = "Purchases".Translate(), ShowsIgst = purchasesIgst, Lines = purchases,
            Note = annual.WithoutGstin switch
            {
                0 => "",
                1 => "1 purchase with GST has no supplier GSTIN, so it isn't in 4A. Add the GSTIN to the supplier to list it.".Translate(),
                var count => "{0} purchases with GST have no supplier GSTIN, so they aren't in 4A. Add the GSTIN to each supplier to list them.".TranslateFormat(count)
            }
        });

        bool quartersIgst = annual.Quarters.Any(q => q.Paid.Igst != 0);
        var quarters = annual.Quarters.Select((q, i) => q.State == Gstr4QuarterState.NotYet
            ? new CompositionLine { Number = $"Q{i + 1}", Label = QuarterName(q.Start, q.End, withYear: false), Value = "not yet".Translate(), ShowsIgst = quartersIgst }
            : Line($"Q{i + 1}", QuarterName(q.Start, q.End, withYear: false), new GstValue(q.Outward.Value, q.Paid), quartersIgst)).ToList();
        Gstr4Cards.Add(new CompositionCard
        {
            Number = "5", Title = "Tax paid with CMP-08".Translate(), ShowsIgst = quartersIgst, Lines = quarters,
            Note = "The portal fills this table from the CMP-08s you've filed.".Translate()
        });

        bool running = today <= annual.YearEnd;
        var sales = annual.Sales.Select(s => Line("", running ? "{0}, so far".TranslateFormat(Percent(s.Rate)) : Percent(s.Rate), s.Amount, false,
            s.Rate == 0 && annual.Sales.Count > 1 ? "Exempt sales".Translate() : "")).ToList();
        Gstr4Cards.Add(new CompositionCard { Number = "6", Title = "Sales by rate".Translate(), Lines = sales });

        Gstr4Cards.Add(new CompositionCard
        {
            Number = "7", Title = "TDS and TCS credit".Translate(), HasHeadings = false, Lines = [],
            Note = "The portal fills this in from the returns of anyone who deducted TDS or collected TCS from you.".Translate()
        });

        string name = IndiaFinancialYear.NameOf(year.PeriodStart);
        Gstr4Steps =
        [
            new("1", "Click Download Excel, and get the GSTR-4 (Annual) offline tool from gst.gov.in › Downloads › Offline Tools.".Translate()),
            new("2", "Copy each sheet's rows into the tool's sheet of the same name, validate each sheet, and generate the JSON file.".Translate()),
            new("3", "On gst.gov.in, open Returns › Annual Return, choose {0}, and upload the JSON on the GSTR-4 tile.".TranslateFormat(name)),
            new("4", "Once every quarter's CMP-08 is filed, file GSTR-4 with EVC. Click Mark as filed and enter the ARN.".Translate()),
        ];
    }

    #endregion

    #region Commands

    [RelayCommand]
    private void Close()
    {
        if (IsOpen)
            GstReturnsPageViewModel.FilingsChanged -= OnFilingsChanged;
        IsOpen = false;
    }

    [RelayCommand]
    private void MarkAsFiled()
    {
        var entry = IsGstr4Tab ? _gstr4 : _cmp08;
        if (entry is { CanMarkFiled: true })
            _markFiled(entry);
    }

    [RelayCommand]
    private async Task DownloadPdfAsync()
    {
        if (_data() is not { } data || Print(data) is not { } print)
            return;

        try
        {
            if (await _savePath(FileName(Title, "pdf"), "pdf") is not { } path)
                return;
            byte[] bytes = await Task.Run(() => CompositionReturnPdf.Render(print));
            await File.WriteAllBytesAsync(path, bytes);
            StatusMessage = "Saved {0}.".TranslateFormat(Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "Gst.CompositionPdf");
            StatusMessage = "Could not save the PDF: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    [RelayCommand]
    private async Task DownloadExcelAsync()
    {
        if (!_allowed())
        {
            _blocked();
            return;
        }

        if (_data() is not { } data || _annual is not { } annual || _registration is not { } reg)
            return;

        try
        {
            if (await _savePath(FileName(Title, "xlsx"), "xlsx") is not { } path)
                return;
            string guide = "Copy each sheet's rows into the sheet of the same name in GSTN's GSTR-4 (Annual) offline tool.".Translate();
            byte[] bytes = await Task.Run(() => Gstr4Workbook.Write(annual, reg.Number, ReverseChargePurchases.HomeState(data), guide));
            await File.WriteAllBytesAsync(path, bytes);
            StatusMessage = "Saved {0}.".TranslateFormat(Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "Gst.Gstr4Excel");
            StatusMessage = "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    #endregion

    /// <summary>The tab shown, as the PDF prints it.</summary>
    internal CompositionPrint? Print(CompanyData data)
    {
        var cards = IsGstr4Tab ? Gstr4Cards : Cmp08Cards;
        if (cards.Count == 0)
            return null;

        var tables = cards.Select(c => new CompositionPrintTable(c.Number, c.Title, c.HasHeadings, c.ShowsIgst,
            c.Lines.Select(l => new CompositionPrintLine(l.Number, l.Label, l.Detail, l.Value, l.Igst, l.Cgst, l.Sgst, l.IsTotal)).ToList(), c.Note)).ToList();
        var notes = new List<string>();
        if (HasWarning)
            notes.Add(Warning);
        if (IsCmp08Tab && Note.Length > 0)
            notes.Add(Note);
        string company = data.Settings.Company.Name;
        if (_registration?.Number is { Length: > 0 } gstin)
            company = $"{company}\nGSTIN {gstin}";
        return new CompositionPrint(Title, Subtitle, company, "Value".Translate(), tables,
            IsCmp08Tab ? "Pay in cash".Translate() : null, IsCmp08Tab ? PayInCash : null, notes,
            "Prepared from your books in Argo Books. Argo Books doesn't send this return.".Translate());
    }

    private CompositionLine Line(string number, string label, GstValue amount, bool igst, string detail = "") => new()
    {
        Number = number, Label = label, Detail = detail, ShowsIgst = igst, Value = Number(amount.Value),
        Igst = igst ? Number(amount.Tax.Igst) : "", Cgst = Number(amount.Tax.Cgst), Sgst = Number(amount.Tax.Sgst)
    };

    private CompositionLine Taxes(string number, string label, GstHeads tax, bool igst, bool total = false) => new()
    {
        Number = number, Label = label, IsTotal = total, ShowsIgst = igst,
        Igst = igst ? Number(tax.Igst) : "", Cgst = Number(tax.Cgst), Sgst = Number(tax.Sgst)
    };

    private string Number(decimal amount) => MoneyFormat.Number(amount, _currency);

    private static GstValue Sum(IEnumerable<GstValue> values) => values.Aggregate(default(GstValue), (sum, v) => sum + v);

    private static string Percent(decimal percent) => percent.ToString("0.##", CultureInfo.CurrentCulture) + "%";

    private static string QuarterName(ScheduledReturn ret, bool withYear) => QuarterName(ret.PeriodStart, ret.PeriodEnd, withYear);

    private static string QuarterName(DateTime start, DateTime end, bool withYear)
    {
        var culture = CultureInfo.CurrentCulture;
        return $"{start.ToString("MMMM", culture)}–{end.ToString(withYear ? "MMMM yyyy" : "MMMM", culture)}";
    }

    private static string FileName(string title, string extension)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string name = new(title.Replace('·', '-').Select(c => invalid.Contains(c) ? '-' : c).ToArray());
        return $"{name.Trim()}.{extension}";
    }

    private static async Task<string?> SavePathAsync(string suggested, string extension)
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return null;

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the return".Translate(),
            SuggestedFileName = suggested,
            DefaultExtension = extension,
            FileTypeChoices = [extension == "pdf" ? new FilePickerFileType("PDF") { Patterns = ["*.pdf"] } : new FilePickerFileType("Excel") { Patterns = ["*.xlsx"] }],
        });
        return file?.Path.LocalPath;
    }
}
