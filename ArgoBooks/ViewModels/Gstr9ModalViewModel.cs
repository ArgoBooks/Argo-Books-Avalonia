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

/// <summary>A row of the GSTR-9 window: its figures as filed, and the books' figures under them when the two differ.</summary>
public sealed class Gstr9Line
{
    public string Number { get; init; } = "";

    public required string Label { get; init; }

    public string Detail { get; init; } = "";

    public bool HasDetail => Detail.Length > 0;

    public bool IsTotal { get; init; }

    public string A1 { get; init; } = "";

    public string A2 { get; init; } = "";

    public string A3 { get; init; } = "";

    public string A4 { get; init; } = "";

    public string B1 { get; init; } = "";

    public string B2 { get; init; } = "";

    public string B3 { get; init; } = "";

    public string B4 { get; init; } = "";

    /// <summary>True when the books now give other figures than were filed, so both show.</summary>
    public bool HasBooks { get; init; }
}

/// <summary>A part of GSTR-9 with headings for the amount columns it uses; an empty heading leaves its column blank.</summary>
public sealed class Gstr9Card
{
    public string Number { get; init; } = "";

    public required string Title { get; init; }

    public string H1 { get; init; } = "";

    public string H2 { get; init; } = "";

    public string H3 { get; init; } = "";

    public string H4 { get; init; } = "";

    public required IReadOnlyList<Gstr9Line> Lines { get; init; }

    public string Note { get; init; } = "";

    public bool HasNote => Note.Length > 0;
}

/// <summary>Part IV of GSTR-9: each head's tax, what credit paid and what was paid in cash.</summary>
public sealed class Gstr9PaymentCard
{
    public string Number { get; init; } = "";

    public required string Title { get; init; }

    public required IReadOnlyList<Gstr9Line> Lines { get; init; }
}

/// <summary>The GSTR-9 window (screen S22): the year's annual return from the filed GSTR-1 and GSTR-3B copies and the books, with a PDF and an Excel file for GSTN's offline tool.</summary>
public partial class Gstr9ModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly Func<DateTime> _today;
    private readonly SalesTaxRulesService _rules;
    private readonly GstReturnBooks _books;
    private readonly Func<bool> _allowed;
    private readonly Action _blocked;
    private readonly Func<string, string, Task<string?>> _savePath;
    private readonly Action<GstReturnEntry> _markFiled;
    private GstReturnEntry? _entry;

    public Gstr9ModalViewModel() : this(() => App.CompanyManager?.CompanyData, () => DateTime.Today, SalesTaxRulesService.Shared,
        GstReturnBooks.Shared, () => App.HasPremiumFeatures, () => App.OpenUpgradeModal(Gstr1ModalViewModel.UpgradeSource), SavePathAsync,
        entry => App.GstFileModalViewModel?.Open(entry))
    {
    }

    /// <param name="allowed">Whether the plan includes the Excel download.</param>
    /// <param name="blocked">What the Excel download does when the plan doesn't include it.</param>
    /// <param name="savePath">Asks where to save a file with the suggested name and extension, and gives the path, or null when nothing was chosen.</param>
    /// <param name="markFiled">Opens the "File {0}" window for the return shown.</param>
    public Gstr9ModalViewModel(Func<CompanyData?> data, Func<DateTime> today, SalesTaxRulesService rules, GstReturnBooks books,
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

    /// <summary>Makes See the return on a GSTR-9 row of the GST Returns page open this window.</summary>
    public static void RegisterOpeners() =>
        GstReturnsPageViewModel.RegisterOpener("see:" + Gstr9.ReturnId, entry =>
        {
            if (entry != null)
                App.Gstr9ModalViewModel?.Open(entry);
        });

    #region Bound state

    /// <summary>The return as worked out when the window opened or a filing changed.</summary>
    public Gstr9Return? Return { get; private set; }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _subtitle = "";

    /// <summary>Whether GSTR-9C is needed for the year, and who prepares it.</summary>
    [ObservableProperty]
    private string _auditNote = "";

    [ObservableProperty]
    private bool _isFiled;

    /// <summary>"Filed" with the day, or the day it is due.</summary>
    [ObservableProperty]
    private string _filedText = "";

    /// <summary>Parts II, III and IV, and Part V when the next year's returns changed anything; each a <see cref="Gstr9Card"/> or a <see cref="Gstr9PaymentCard"/>.</summary>
    public ObservableCollection<object> Cards { get; } = [];

    [ObservableProperty]
    private bool _hasNextYear;

    public ObservableCollection<GstHsnRow> HsnRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HsnButtonText))]
    private bool _showsHsn;

    public string HsnButtonText => ShowsHsn ? "Hide".Translate() : "Show".Translate();

    /// <summary>Where the figures come from when some aren't the filed returns', and what to do about lines that changed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string _note = "";

    public bool HasNote => Note.Length > 0;

    public ObservableCollection<GstStep> Steps { get; } = [];

    /// <summary>The Excel download is Premium, so without it the button carries a lock and opens the upgrade window.</summary>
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

    #endregion

    /// <summary>Opens the window on a GSTR-9 row of the GST Returns page.</summary>
    public void Open(GstReturnEntry entry)
    {
        if (_data() == null)
            return;

        _entry = entry;
        Message = "";
        ShowsHsn = false;
        Load();
        if (!IsOpen)
        {
            GstReturnsPageViewModel.FilingsChanged += OnFilingsChanged;
            IsOpen = true;
        }
    }

    private void OnFilingsChanged(object? sender, EventArgs e)
    {
        if (IsOpen)
            Load();
    }

    private void Load()
    {
        if (_data() is not { } data || _entry is not { } shown)
            return;

        var today = _today().Date;
        DateTime yearStart = shown.Return.PeriodStart;
        // The row is listed again so a filing just recorded or undone shows.
        var books = _books.Remembering();
        var entry = GstReturnList.Find(data, shown.Registration, yearStart, today,
            r => r.Rule.Id == Gstr9.ReturnId && r.PeriodStart == yearStart, _rules, books) ?? shown;
        _entry = entry;

        var built = Gstr9.Build(books.Sharing(new GstReturnQuery(data, entry.Registration, entry.Return, _rules)));
        var ret = entry.Filed is { } filed ? Gstr9.AsFiled(built, filed) : built;
        Return = ret;

        string year = IndiaFinancialYear.NameOf(ret.YearStart);
        Title = "GSTR-9 · {0}".TranslateFormat(year);
        Subtitle = Intro(ret, entry, today);
        AuditNote = AuditNoteOf(entry, ret);
        IsFiled = entry.FiledOn != null;
        FiledText = entry.FiledOn is { } on
            ? "Filed {0}".TranslateFormat(DateFormatService.Format(on))
            : "Due {0}".TranslateFormat(DateFormatService.Format(entry.Return.Due));

        Cards.Clear();
        Cards.Add(SalesCard(ret));
        Cards.Add(CreditCard(ret));
        Cards.Add(PaymentCard(ret));
        var nextYear = NextYearCard(ret);
        HasNextYear = nextYear != null;
        if (nextYear != null)
            Cards.Add(nextYear);

        HsnRows.Clear();
        foreach (var row in HsnRowsOf(ret.Hsn))
            HsnRows.Add(row);

        Note = NoteOf(ret);
        FillSteps(year, entry);
        ShowsPremiumLock = !_allowed();
        CanMarkFiled = entry.CanMarkFiled;
    }

    private string Intro(Gstr9Return ret, GstReturnEntry entry, DateTime today)
    {
        string year = IndiaFinancialYear.NameOf(ret.YearStart);
        string turnover = GstReturnsPageViewModel.Whole(ret.Turnover, "INR");
        if (today <= ret.YearEnd)
            return "Annual return. {0} isn't over yet, so these are the figures so far.".TranslateFormat(year);
        if (entry.Return.Rule.TurnoverAbove is not { } floor)
            return "Annual return for {0}.".TranslateFormat(year);
        return ret.Turnover > floor
            ? "Annual return. Needed because your {0} turnover, {1}, is over {2}.".TranslateFormat(year, turnover, Limit(floor))
            : "Annual return. Optional, as your {0} turnover, {1}, is {2} or less.".TranslateFormat(year, turnover, Limit(floor));
    }

    private string AuditNoteOf(GstReturnEntry entry, Gstr9Return ret)
    {
        var rule = _rules.For(entry.Registration.Country)?.Agency(entry.Registration.AgencyId)?.Returns?
            .FirstOrDefault(r => r.Id == Gstr9.ReconciliationId);
        if (rule?.TurnoverAbove is not { } floor)
            return "";
        return ret.Turnover > floor
            ? "GSTR-9C is needed too, as your turnover is over {0}. A chartered accountant usually prepares it; Argo Books doesn't.".TranslateFormat(Limit(floor))
            : "GSTR-9C isn't needed: that's only over {0}.".TranslateFormat(Limit(floor));
    }

    private static string NoteOf(Gstr9Return ret)
    {
        var parts = new List<string>();
        if (ret.UsesBooks)
            parts.Add("Months not marked as filed in Argo Books come from your books.".Translate());
        if (ret.Rows.Values.Any(r => r.Differs) || !ret.Paid.SameAs(ret.PaidInBooks))
            parts.Add("Where your books changed after a return was filed, the line shows both figures. GSTR-9 reports what was filed; report later changes in the next year's returns.".Translate());
        if (ret.Pending)
            parts.Add("Some amounts are waiting for an exchange rate, so they count as 0 for now.".Translate());
        return string.Join(" ", parts);
    }

    private void FillSteps(string year, GstReturnEntry entry)
    {
        var steps = new List<string>
        {
            "On gst.gov.in, open Services › Returns › Annual Return, choose {0}, and on the GSTR-9 tile choose Prepare Offline › Generate JSON File to Download.".TranslateFormat(year),
            "Open the file in GSTN's GSTR-9 offline tool (Downloads › Offline Tools) with Open Downloaded GSTR-9 JSON File, and enter these figures in the matching sheets, or paste them from the Excel download.".Translate(),
            "Click Generate JSON File to Upload and upload it on the GSTR-9 tile, then Compute Liabilities, check the preview and file with DSC or EVC.".Translate(),
        };
        if (entry.FiledOn == null)
            steps.Add("Click Mark as filed and enter the ARN.".Translate());

        Steps.Clear();
        for (int i = 0; i < steps.Count; i++)
            Steps.Add(new GstStep((i + 1).ToString(CultureInfo.CurrentCulture), steps[i]));
    }

    #region Parts

    private static string TaxableHeading => "Taxable value".Translate();

    private static Gstr9Card SalesCard(Gstr9Return ret)
    {
        var lines = new List<Gstr9Line>();
        foreach (var (id, label) in new[]
                 {
                     ("4A", "Sales to consumers".Translate()), ("4B", "Sales to registered businesses".Translate()),
                     ("4C", "Exports with tax paid".Translate()), ("4D", "Sales to SEZ units with tax paid".Translate()),
                     ("4E", "Deemed exports".Translate()), ("4F", "Advances taxed before the invoice".Translate()),
                     ("4G", "Reverse-charge purchases".Translate()), ("4G1", "Sales an e-commerce operator pays the tax on".Translate()),
                     ("4I", "Credit notes".Translate()), ("4J", "Debit notes".Translate()),
                     ("4K", "Amendments that add".Translate()), ("4L", "Amendments that reduce".Translate()),
                 })
        {
            if (id is "4A" or "4B" || !ret.Row(id).IsEmpty)
                lines.Add(Line(id, label, ret.Row(id), taxable: true));
        }
        lines.Add(Line("4N", "Total".Translate(), ret.Row("4N"), taxable: true, total: true));

        if (Gstr9.UntaxedRows.Any(id => !Gstr9.TotalRows.Contains(id) && !ret.Row(id).IsEmpty))
        {
            foreach (var (id, label) in new[]
                     {
                         ("5A", "Exports without tax".Translate()), ("5B", "Sales to SEZ units without tax".Translate()),
                         ("5C", "Sales where the buyer pays the GST (reverse charge)".Translate()),
                         ("5D", "Exempt sales".Translate()), ("5E", "Nil-rated sales".Translate()), ("5F", "Non-GST sales".Translate()),
                         ("5H", "Credit notes on these".Translate()), ("5I", "Debit notes on these".Translate()),
                         ("5J", "Amendments that add".Translate()), ("5K", "Amendments that reduce".Translate()),
                     })
            {
                if (!ret.Row(id).IsEmpty)
                    lines.Add(Line(id, label, ret.Row(id), taxable: true, taxed: false));
            }
            lines.Add(Line("5M", "Sales with no tax to pay".Translate(), ret.Row("5M"), taxable: true, taxed: false, total: true));
            lines.Add(Line("5N", "Turnover".Translate(), ret.Row("5N"), taxable: true, taxed: false, total: true));
        }

        return new Gstr9Card
        {
            Number = "Part II".Translate(), Title = "Sales".Translate(),
            H1 = TaxableHeading, H2 = "IGST", H3 = "CGST", H4 = "SGST", Lines = lines
        };
    }

    private static Gstr9Card CreditCard(Gstr9Return ret)
    {
        var kinds = new Dictionary<string, string>
        {
            ["inputs"] = "Inputs".Translate(), ["capital"] = "Capital goods".Translate(), ["services"] = "Input services".Translate()
        };
        var tables = new Dictionary<string, string>
        {
            ["6C"] = "Reverse charge, unregistered suppliers".Translate(), ["6D"] = "Reverse charge, registered suppliers".Translate(),
            ["6E"] = "Imported goods".Translate(), ["6F"] = "Imported services".Translate(),
            ["6G"] = "From an input service distributor".Translate(), ["6H"] = "Credit claimed again".Translate()
        };

        var lines = new List<Gstr9Line> { Line("6A", "Credit claimed in GSTR-3Bs".Translate(), ret.Row("6A")) };
        if (!ret.Row("6A1").IsEmpty)
            lines.Add(Line("6A1", "Last year's credit claimed this year".Translate(), ret.Row("6A1")));

        foreach (string id in Gstr9.CreditRows)
        {
            int colon = id.IndexOf(':');
            string table = colon < 0 ? id : id[..colon];
            if (table is not ("6B" or "6C" or "6D" or "6E" or "6F" or "6G" or "6H") || ret.Row(id).IsEmpty)
                continue;

            string label;
            if (table == "6B")
                label = kinds[id[(colon + 1)..]];
            else if (colon < 0 || Gstr9.CreditRows.Count(other => other.StartsWith(table + ":", StringComparison.Ordinal) && !ret.Row(other).IsEmpty) == 1)
                label = tables[table];
            else
                label = $"{tables[table]} · {kinds[id[(colon + 1)..]]}";
            lines.Add(Line(table, label, ret.Row(id)));
        }

        lines.Add(Line("6O", "Total of 6B to 6N".Translate(), ret.Row("6O"), total: true));
        lines.Add(Line("6J", "Difference from the credit claimed".Translate(), ret.Row("6J")));

        var reversed = new[]
        {
            ("7A", "Taken back: unpaid 180 days after the invoice".Translate()), ("7E", "Credit you can't claim (section 17(5))".Translate()),
            ("7H", "Other credit taken back".Translate()),
        };
        if (reversed.Any(r => !ret.Row(r.Item1).IsEmpty))
        {
            foreach (var (id, label) in reversed)
            {
                if (!ret.Row(id).IsEmpty)
                    lines.Add(Line(id, label, ret.Row(id)));
            }
            lines.Add(Line("7J", "Net credit (6O − 7I)".Translate(), ret.Row("7J"), total: true));
        }

        lines.Add(new Gstr9Line { Number = "8A", Label = "Credit in GSTR-2B".Translate(), Detail = "The portal fills this.".Translate() });
        if (!ret.Row("8C").IsEmpty)
            lines.Add(Line("8C", "This year's credit claimed next year".Translate(), ret.Row("8C")));
        if (!ret.Row("8H1").IsEmpty)
            lines.Add(Line("8H1", "Import credit claimed next year".Translate(), ret.Row("8H1")));

        return new Gstr9Card { Number = "Part III".Translate(), Title = "Input tax credit".Translate(), H2 = "IGST", H3 = "CGST", H4 = "SGST", Lines = lines };
    }

    private static Gstr9PaymentCard PaymentCard(Gstr9Return ret)
    {
        Gstr9Line Head(string label, Gstr9Payment filed, Gstr9Payment books)
        {
            bool differs = !filed.SameAs(books);
            return new Gstr9Line
            {
                Label = label, A1 = Amount(filed.Payable), A2 = Amount(filed.FromCredit), A3 = Amount(filed.Cash), HasBooks = differs,
                B1 = differs ? Amount(books.Payable) : "", B2 = differs ? Amount(books.FromCredit) : "", B3 = differs ? Amount(books.Cash) : ""
            };
        }

        return new Gstr9PaymentCard
        {
            Number = "Part IV".Translate(), Title = "Tax paid".Translate(),
            Lines =
            [
                Head("IGST", ret.Paid.Igst, ret.PaidInBooks.Igst),
                Head("CGST", ret.Paid.Cgst, ret.PaidInBooks.Cgst),
                Head("SGST", ret.Paid.Sgst, ret.PaidInBooks.Sgst),
            ]
        };
    }

    private static Gstr9Card? NextYearCard(Gstr9Return ret)
    {
        var lines = new List<Gstr9Line>();
        foreach (var (id, label, taxable) in new[]
                 {
                     ("10", "Sales added in the next year's returns".Translate(), true), ("11", "Sales reduced in the next year's returns".Translate(), true),
                     ("12", "Credit taken back in the next year".Translate(), false), ("13", "Credit claimed in the next year".Translate(), false),
                     ("14", "Extra tax on 10 and 11".Translate(), false),
                 })
        {
            if (!ret.Row(id).IsEmpty)
                lines.Add(Line(id, label, ret.Row(id), taxable: taxable));
        }

        if (lines.Count == 0)
            return null;
        return new Gstr9Card
        {
            Number = "Part V".Translate(), Title = "Corrections made in the next year (10 to 14)".Translate(),
            H1 = TaxableHeading, H2 = "IGST", H3 = "CGST", H4 = "SGST", Lines = lines,
            Note = "From the next year's returns filed by {0}.".TranslateFormat(DateFormatService.Format(Gstr9.NextYearCut(ret.YearEnd)))
        };
    }

    private static Gstr9Line Line(string number, string label, Gstr9Row row, bool taxable = false, bool taxed = true, bool total = false)
    {
        var (filed, books) = (row.Filed, row.Books);
        bool differs = row.Differs;
        // A row the form marks (−) shows as the user enters it in the offline tool and on the portal.
        if (Gstr9.SubtractedRows.Contains(number))
        {
            (filed, books) = (default(Gstr9Amounts) - filed, default(Gstr9Amounts) - books);
            label += " (−)";
        }

        string Tax(decimal amount) => taxed ? Amount(amount) : "";
        return new Gstr9Line
        {
            Number = number, Label = label, IsTotal = total, HasBooks = differs,
            A1 = taxable ? Amount(filed.Taxable) : "", A2 = Tax(filed.Tax.Igst), A3 = Tax(filed.Tax.Cgst), A4 = Tax(filed.Tax.Sgst),
            B1 = differs && taxable ? Amount(books.Taxable) : "", B2 = differs ? Tax(books.Tax.Igst) : "",
            B3 = differs ? Tax(books.Tax.Cgst) : "", B4 = differs ? Tax(books.Tax.Sgst) : ""
        };
    }

    private static List<GstHsnRow> HsnRowsOf(IReadOnlyList<Gstr1HsnRow> rows)
    {
        var list = rows.Select(r => new GstHsnRow(r.Hsn, r.Description, r.Unit, r.Quantity.ToString("0.###", CultureInfo.CurrentCulture),
            r.Rate.ToString("0.##", CultureInfo.CurrentCulture) + "%", Amount(r.Taxable), Cell(r.Tax.Igst), Cell(r.Tax.Cgst), Cell(r.Tax.Sgst))).ToList();
        if (rows.Count > 0)
        {
            list.Add(new GstHsnRow("", "Total".Translate(), "", "", "", Amount(rows.Sum(r => r.Taxable)), Amount(rows.Sum(r => r.Tax.Igst)),
                Amount(rows.Sum(r => r.Tax.Cgst)), Amount(rows.Sum(r => r.Tax.Sgst)), true));
        }

        return list;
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
    private void ToggleHsn() => ShowsHsn = !ShowsHsn;

    [RelayCommand]
    private void MarkAsFiled()
    {
        if (_entry is { CanMarkFiled: true } entry)
            _markFiled(entry);
    }

    [RelayCommand]
    private async Task DownloadPdfAsync()
    {
        if (_data() is not { } data || Return == null)
            return;

        var print = Print(data);
        await SaveAsync("pdf", async path =>
        {
            byte[] bytes = await Task.Run(() => SalesTaxFormPdfRenderer.Render(print));
            await File.WriteAllBytesAsync(path, bytes);
        });
    }

    [RelayCommand]
    private async Task DownloadExcelAsync()
    {
        if (!_allowed())
        {
            _blocked();
            return;
        }

        if (Return is not { } ret)
            return;

        string guide = "Copy each sheet's rows into the GSTR-9 offline tool's sheet of the same name.".Translate();
        await SaveAsync("xlsx", async path =>
        {
            byte[] bytes = await Task.Run(() => Gstr9Workbook.Write(ret, guide));
            await File.WriteAllBytesAsync(path, bytes);
        });
    }

    private async Task SaveAsync(string extension, Func<string, Task> write)
    {
        try
        {
            if (await _savePath(FileName(Title, extension), extension) is not { } path)
                return;
            await write(path);
            MessageIsError = false;
            Message = "Saved {0}.".TranslateFormat(Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "India.Gstr9." + extension);
            MessageIsError = true;
            Message = "The file couldn't be saved. Try another folder.".Translate();
        }
    }

    #endregion

    /// <summary>The window as a PDF: each part a section with its columns, the books' figures under a line that changed, and the HSN summary.</summary>
    public SalesTaxFormPrint Print(CompanyData data)
    {
        var sections = new List<SalesTaxFormPrintSection>();
        string books = "Books".Translate();
        foreach (var card in Cards)
        {
            if (card is Gstr9Card form)
            {
                string[] headings = [form.H1, form.H2, form.H3, form.H4];
                var used = Enumerable.Range(0, 4).Where(i => headings[i].Length > 0).ToList();
                IReadOnlyList<string> Pick(params string[] cells) => used.Select(i => cells[i]).ToList();
                sections.Add(new SalesTaxFormPrintSection($"{form.Number} {form.Title}", form.Lines.Select(l =>
                    new SalesTaxFormPrintLine(l.Number, l.Label, "", l.Detail, l.IsTotal,
                        l.HasBooks ? [new SalesTaxFormPrintSource(books, "") { Columns = Pick(l.B1, l.B2, l.B3, l.B4) }] : [])
                    {
                        Columns = Pick(l.A1, l.A2, l.A3, l.A4)
                    }).ToList())
                {
                    Headings = used.Select(i => headings[i]).ToList()
                });
            }
            else if (card is Gstr9PaymentCard payment)
            {
                sections.Add(new SalesTaxFormPrintSection($"{payment.Number} {payment.Title}", payment.Lines.Select(l =>
                    new SalesTaxFormPrintLine("", l.Label, "", "", false,
                        l.HasBooks ? [new SalesTaxFormPrintSource(books, "") { Columns = [l.B1, l.B2, l.B3] }] : [])
                    {
                        Columns = [l.A1, l.A2, l.A3]
                    }).ToList())
                {
                    Headings = ["Owed".Translate(), "Paid with credit".Translate(), "Paid in cash".Translate()]
                });
            }
        }

        if (!HasNextYear)
        {
            sections.Add(new SalesTaxFormPrintSection($"{"Part V".Translate()} {"Corrections made in the next year (10 to 14)".Translate()}",
                [new SalesTaxFormPrintLine("", "None".Translate(), "", "", false, [])]));
        }

        sections.Add(new SalesTaxFormPrintSection($"{"Part VI".Translate()} {"HSN summary of sales (17)".Translate()}", HsnRows.Select(r =>
            new SalesTaxFormPrintLine(r.Hsn, r.IsTotal ? r.Description : $"{r.Description} · {r.Unit} {r.Quantity} · {r.Rate}", "", "", r.IsTotal, [])
            {
                Columns = [r.Taxable, r.Igst, r.Cgst, r.Sgst]
            }).ToList())
        {
            Headings = [TaxableHeading, "IGST", "CGST", "SGST"]
        });

        var notes = new List<string> { FiledText };
        if (AuditNote.Length > 0)
            notes.Add(AuditNote);
        if (HasNote)
            notes.Add(Note);
        string company = data.Settings.Company.Name;
        if (Return?.Gstin is { Length: > 0 } gstin)
            company = $"{company}\nGSTIN {gstin}";
        return new SalesTaxFormPrint(Title, Subtitle, company, sections, "Turnover (5N)".Translate(), Rupees(Return?.Turnover ?? 0m), notes,
            "Prepared from your books in Argo Books. Argo Books doesn't send this return.".Translate());
    }

    private static string Limit(decimal amount) => IndiaIncomeTax.Limit(amount).Replace(" ", "\u00A0", StringComparison.Ordinal);

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, "INR");

    private static string Rupees(decimal amount) => CurrencyInfo.FormatAmount(amount, "INR");

    private static string Cell(decimal amount) => amount == 0 ? "" : Amount(amount);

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
