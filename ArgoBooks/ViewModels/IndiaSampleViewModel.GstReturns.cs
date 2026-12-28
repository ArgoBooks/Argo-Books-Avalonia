using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One date in the Due dates window: a return to file or a payment to make.</summary>
public sealed class IndiaDueDateRow
{
    public required DateTime Date { get; init; }

    public string DateText => Date.ToString("ddd d MMM", CultureInfo.InvariantCulture);

    public required string What { get; init; }

    public required string For { get; init; }

    public string AmountText { get; init; } = "";

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }
}

/// <summary>A heading band on the GST Returns page: a month, a quarter or the annual returns.</summary>
public sealed class GstReturnGroupRow
{
    public required string Title { get; init; }
}

/// <summary>One return on the GST Returns page, with the row actions it offers.</summary>
public sealed class GstReturnRow
{
    public required string Return { get; init; }

    public required string What { get; init; }

    public required string Period { get; init; }

    public required string Due { get; init; }

    public required string Status { get; init; }

    public IndiaTone Tone { get; init; }

    public string Amount { get; init; } = "";

    public string Filed { get; init; } = "";

    /// <summary>A warning under the status, such as "1 change since filing".</summary>
    public string Note { get; init; } = "";

    public bool HasNote => Note.Length > 0;

    public bool CanSee { get; init; } = true;

    public bool CanSeeChanges { get; init; }

    public bool CanMatch { get; init; }

    public bool CanMarkFiled { get; init; }

    public bool CanFileBySms { get; init; }

    public bool CanUndoFiling { get; init; }
}

/// <summary>An amount shown on a GSTR-2B document: the figures from GSTR-2B, or the books' own where they differ.</summary>
public sealed class GstMatchFigures
{
    /// <summary>"GSTR-2B" or "Books" on a partly matched document; empty otherwise.</summary>
    public string Source { get; init; } = "";

    public bool HasSource => Source.Length > 0;

    public required string Taxable { get; init; }

    public string Igst { get; init; } = "";

    public string Cgst { get; init; } = "";

    public string Sgst { get; init; } = "";

    public string InBooks { get; init; } = "";

    public bool IsInBooks { get; init; }

    public IReadOnlyList<string> Actions { get; init; } = [];
}

/// <summary>A supplier document in GSTR-2B, or a purchase in the books that GSTR-2B doesn't have yet.</summary>
public sealed class GstMatchRow
{
    public required string Supplier { get; init; }

    public required string Gstin { get; init; }

    public required string Document { get; init; }

    public required string Date { get; init; }

    public required IReadOnlyList<GstMatchFigures> Figures { get; init; }
}

/// <summary>A note that sits under a table's rows.</summary>
public sealed record GstTableNote(string Text);

/// <summary>A document behind a return line, shown when the line is opened.</summary>
public sealed record GstFormSource(string Title, string Detail, string A1, string A2, string A3, string A4, string A5)
{
    public bool HasDetail => Detail.Length > 0;

    /// <summary>Columns the title may take: the first amount column too when this document has nothing in it.</summary>
    public int TitleSpan => A1.Length > 0 ? 1 : 2;
}

/// <summary>A line of a return window's table: its box number, what it is, and an amount for each of the table's columns.</summary>
public sealed partial class GstFormLine : ObservableObject
{
    public string Number { get; init; } = "";

    public required string Label { get; init; }

    public string Detail { get; init; } = "";

    public bool HasDetail => Detail.Length > 0;

    /// <summary>The portal fills this line from GSTR-1 and doesn't let it be changed.</summary>
    public bool IsLocked { get; init; }

    public bool IsTotal { get; init; }

    public string A1 { get; init; } = "";

    public string A2 { get; init; } = "";

    public string A3 { get; init; } = "";

    public string A4 { get; init; } = "";

    public string A5 { get; init; } = "";

    public IReadOnlyList<GstFormSource> Sources { get; init; } = [];

    public bool HasSources => Sources.Count > 0;

    public bool ShowsClosed => HasSources && !IsExpanded;

    public bool ShowsOpen => HasSources && IsExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsClosed), nameof(ShowsOpen))]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

/// <summary>A table of a return, with headings for the amount columns it uses; an empty heading leaves its column blank.</summary>
public sealed class GstFormCard
{
    public string Number { get; init; } = "";

    public required string Title { get; init; }

    public string H1 { get; init; } = "";

    public string H2 { get; init; } = "";

    public string H3 { get; init; } = "";

    public string H4 { get; init; } = "";

    public string H5 { get; init; } = "";

    public required IReadOnlyList<GstFormLine> Lines { get; init; }

    public string Note { get; init; } = "";

    public bool HasNote => Note.Length > 0;

    public bool NoteHasLock { get; init; }
}

/// <summary>A return's payment table: what each tax owes, what credit pays and what is left to pay in cash.</summary>
public sealed class GstPaymentCard
{
    public string Number { get; init; } = "";

    public required string Title { get; init; }

    public required IReadOnlyList<GstFormLine> Lines { get; init; }

    public string Note { get; init; } = "";

    public bool HasNote => Note.Length > 0;
}

/// <summary>A numbered step in a window's "How to file".</summary>
public sealed record GstStep(string Number, string Text);

/// <summary>One code of GSTR-1's HSN summary.</summary>
public sealed record GstHsnRow(string Hsn, string Description, string Unit, string Quantity, string Rate, string Taxable, string Igst, string Cgst, string Sgst, bool IsTotal = false);

/// <summary>One kind of document in GSTR-1's Documents issued table.</summary>
public sealed record GstDocumentSeriesRow(string Document, string From, string To, string Total, string Cancelled, string Issued);

/// <summary>A record changed in the books after its GSTR-1 was filed.</summary>
public sealed record GstChangeRow(string Change, string Document, string Date, string Customer, string Table, string AsFiled, string Now);

public partial class IndiaSampleViewModel
{
    #region GstReturns: S14 to S24

    partial void FillGstReturns()
    {
        FillDueDates();
        FillReturnsPage();
        FillPurchaseMatching();
        FillGstr1();
        FillGstr1Changes();
        FillGstr3b();
        FillComposition();
        FillGstr9();
    }

    /// <summary>A rupee amount for a return's table, left blank when there is nothing in it.</summary>
    private static string Cell(decimal amount) => amount == 0 ? "" : Amount(amount);

    #endregion

    #region S14 GST Returns page

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReturnsTab), nameof(IsMatchingTab))]
    private int _gstReturnsTab;

    public bool IsReturnsTab => GstReturnsTab == 0;

    public bool IsMatchingTab => GstReturnsTab == 1;

    [ObservableProperty]
    private string _owedNow = RupeesWhole(GstR3bCash);

    [ObservableProperty]
    private string _owedNowDetail = "GSTR-3B, December".Translate();

    [ObservableProperty]
    private string _nextFilingDue = "GSTR-3B · {0}".TranslateFormat("20 Jan");

    [ObservableProperty]
    private string _nextFilingDueDetail = "In {0} days".TranslateFormat(5);

    [ObservableProperty]
    private string _thirdCardValue = RupeesWhole(CreditClaimed);

    [ObservableProperty]
    private string _thirdCardDetail = "December, matched".Translate();

    [ObservableProperty]
    private string _fourthCardValue = "4";

    [ObservableProperty]
    private string _fourthCardDetail = "December's GSTR-2B".Translate();

    [ObservableProperty]
    private bool _isCompositionShop;

    public IReadOnlyList<string> GstReturnYears { get; } = ["2026-27", "2025-26", "2024-25"];

    [ObservableProperty]
    private string _gstReturnYear = "2026-27";

    public ObservableCollection<object> GstReturnRows { get; } = [];

    private void FillReturnsPage()
    {
        var sales = "Sales".Translate();
        var purchases = "Purchases".Translate();
        var summary = "Summary and payment".Translate();
        var filed = "Filed".Translate();

        GstReturnRows.Add(new GstReturnGroupRow { Title = "December 2026".Translate() });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "GSTR-1", What = sales, Period = "Dec 2026", Due = ShortDate(new DateTime(2027, 1, 11)),
            Status = filed, Tone = IndiaTone.Good, Amount = "{0} on sales".TranslateFormat(RupeesWhole(DecemberSalesTax)),
            Filed = ShortDate(GstR1Filed), Note = "1 change since filing".Translate(), CanSeeChanges = true, CanUndoFiling = true,
        });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "GSTR-2B", What = purchases, Period = "Dec 2026", Due = ShortDate(GstR2bMade),
            Status = "Checking".Translate(), Tone = IndiaTone.Info, Amount = "{0} offered".TranslateFormat(RupeesWhole(GstR2bOffered)),
            CanSee = false, CanMatch = true,
        });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "GSTR-3B", What = summary, Period = "Dec 2026", Due = ShortDate(GstR3bDue),
            Status = "Due".Translate(), Tone = IndiaTone.Warning, Amount = "{0} to pay".TranslateFormat(RupeesWhole(GstR3bCash)),
            CanMarkFiled = true,
        });

        GstReturnRows.Add(new GstReturnGroupRow { Title = "November 2026".Translate() });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "GSTR-1", What = sales, Period = "Nov 2026", Due = ShortDate(new DateTime(2026, 12, 11)),
            Status = filed, Tone = IndiaTone.Good, Amount = "{0} on sales".TranslateFormat(RupeesWhole(1_98_400m)),
            Filed = ShortDate(new DateTime(2026, 12, 10)), CanUndoFiling = true,
        });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "GSTR-2B", What = purchases, Period = "Nov 2026", Due = ShortDate(new DateTime(2026, 12, 14)),
            Status = "Matched".Translate(), Tone = IndiaTone.Good, Amount = "{0} offered".TranslateFormat(RupeesWhole(84_260m)),
            CanSee = false, CanMatch = true,
        });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "GSTR-3B", What = summary, Period = "Nov 2026", Due = ShortDate(new DateTime(2026, 12, 20)),
            Status = filed, Tone = IndiaTone.Good, Amount = "{0} paid".TranslateFormat(RupeesWhole(1_18_430m)),
            Filed = ShortDate(new DateTime(2026, 12, 19)), CanUndoFiling = true,
        });

        GstReturnRows.Add(new GstReturnGroupRow { Title = "Annual".Translate() });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "GSTR-9", What = "Annual return".Translate(), Period = "2025-26", Due = ShortDate(new DateTime(2026, 12, 31)),
            Status = filed, Tone = IndiaTone.Good, Filed = ShortDate(Gstr9Filed), CanUndoFiling = true,
        });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "GSTR-9", What = "Annual return".Translate(), Period = "2026-27", Due = ShortDate(new DateTime(2027, 12, 31)),
            Status = "Open".Translate(), Tone = IndiaTone.Neutral,
        });
    }

    /// <summary>Turns the page into Sai Kirana Stores' page: a composition dealer pays CMP-08 each quarter and files GSTR-4 once a year.</summary>
    public void UseCompositionShop()
    {
        IsCompositionShop = true;
        OwedNow = RupeesWhole(CompositionQuarterTax);
        OwedNowDetail = "CMP-08, Oct–Dec".Translate();
        NextFilingDue = "CMP-08 · {0}".TranslateFormat("18 Jan");
        NextFilingDueDetail = "In {0} days".TranslateFormat(3);
        ThirdCardValue = RupeesWhole(CompositionSalesThisYear);
        ThirdCardDetail = "Composition limit {0}".TranslateFormat("₹1.5 crore");
        FourthCardValue = "1%";
        FourthCardDetail = "0.5% CGST, 0.5% SGST".Translate();

        var payment = "Quarterly payment".Translate();
        var filed = "Filed".Translate();
        GstReturnRows.Clear();
        GstReturnRows.Add(new GstReturnGroupRow { Title = "October–December 2026".Translate() });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "CMP-08", What = payment, Period = "Oct–Dec 2026", Due = ShortDate(new DateTime(2027, 1, 18)),
            Status = "Due".Translate(), Tone = IndiaTone.Warning, Amount = "{0} to pay".TranslateFormat(RupeesWhole(CompositionQuarterTax)),
            CanMarkFiled = true,
        });
        GstReturnRows.Add(new GstReturnGroupRow { Title = "July–September 2026".Translate() });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "CMP-08", What = payment, Period = "Jul–Sep 2026", Due = ShortDate(new DateTime(2026, 10, 18)),
            Status = filed, Tone = IndiaTone.Good, Amount = "{0} paid".TranslateFormat(RupeesWhole(16_800m)),
            Filed = ShortDate(new DateTime(2026, 10, 16)), CanUndoFiling = true,
        });
        GstReturnRows.Add(new GstReturnGroupRow { Title = "April–June 2026".Translate() });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "CMP-08", What = payment, Period = "Apr–Jun 2026", Due = ShortDate(new DateTime(2026, 7, 18)),
            Status = filed, Tone = IndiaTone.Good, Amount = "{0} paid".TranslateFormat(RupeesWhole(15_200m)),
            Filed = ShortDate(new DateTime(2026, 7, 17)), CanUndoFiling = true,
        });
        GstReturnRows.Add(new GstReturnGroupRow { Title = "Annual".Translate() });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "GSTR-4", What = "Annual return".Translate(), Period = "2026-27", Due = ShortDate(new DateTime(2027, 6, 30)),
            Status = "Open".Translate(), Tone = IndiaTone.Neutral,
        });
        GstReturnRows.Add(new GstReturnRow
        {
            Return = "GSTR-4", What = "Annual return".Translate(), Period = "2025-26", Due = ShortDate(new DateTime(2026, 6, 30)),
            Status = filed, Tone = IndiaTone.Good, Filed = ShortDate(new DateTime(2026, 6, 24)), CanUndoFiling = true,
        });
    }

    #endregion

    #region S19 Purchase matching

    public static decimal MatchedGst { get; } = 79_020m;

    public IReadOnlyList<string> MatchMonths { get; } = ["December 2026".Translate(), "November 2026".Translate(), "October 2026".Translate()];

    [ObservableProperty]
    private string _matchMonth = "December 2026".Translate();

    public string InGstr2bCount => GstR2bDocuments.ToString(CultureInfo.InvariantCulture);

    public string InGstr2bDetail => "{0} GST".TranslateFormat(RupeesWhole(GstR2bOffered));

    public string MatchedCount => "11";

    public string MatchedDetail => "{0} GST".TranslateFormat(RupeesWhole(MatchedGst));

    public string ToCheckCount => "4";

    public string ToCheckDetail => "3 in GSTR-2B, 1 only in books".Translate();

    public string ClaimableNow => RupeesWhole(CreditClaimed);

    public string ClaimableDetail => "Matched, at the lower figure".Translate();

    public string MatchedTabText => "Matched ({0})".TranslateFormat(11);

    public string PartlyMatchedTabText => "Partly matched ({0})".TranslateFormat(1);

    public string MissingInBooksTabText => "Missing in books ({0})".TranslateFormat(2);

    public string MissingInGstr2bTabText => "Missing in GSTR-2B ({0})".TranslateFormat(1);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MatchRows), nameof(MatchNote), nameof(HasMatchNote))]
    private int _matchTab = 1;

    private readonly List<GstMatchRow>[] _matchRowsByTab = [[], [], [], []];

    /// <summary>The open tab's documents, followed by its note when it has one, so the note sits right under them.</summary>
    public IReadOnlyList<object> MatchRows => HasMatchNote ? [.. _matchRowsByTab[MatchTab], new GstTableNote(MatchNote)] : [.. _matchRowsByTab[MatchTab]];

    public string MatchNote => MatchTab switch
    {
        1 => "Until this is settled, Argo Books claims the lower figure: {0}.".TranslateFormat(Rupees(9_288m)),
        3 => "You can't claim this credit until the supplier reports it. Argo Books checks again when you import January's GSTR-2B.".Translate(),
        _ => "",
    };

    public bool HasMatchNote => MatchNote.Length > 0;

    private void FillPurchaseMatching()
    {
        var unmatch = new[] { "Unmatch".Translate() };
        void Matched(string supplier, string gstin, string document, DateTime date, decimal taxable, decimal rate, bool interState) =>
            _matchRowsByTab[0].Add(new GstMatchRow
            {
                Supplier = supplier, Gstin = gstin, Document = document, Date = ShortDate(date),
                Figures = [Figures(taxable, rate, interState, "", "Expense, {0}".TranslateFormat(ShortDate(date)), true, unmatch)],
            });

        Matched("Gujarat Furniture Works", "24AAGFG1180Q1ZK", "GFW/1182", new DateTime(2026, 12, 2), 1_40_000m, 18m, true);
        Matched("Mahalaxmi Timber Mart", "27ABMPM5521C1ZT", "MTM/26-27/0611", new DateTime(2026, 12, 4), 98_000m, 18m, false);
        Matched("Shree Sai Hardware", "27ACXPS9012D1ZB", "SSH/1461", new DateTime(2026, 12, 7), 14_000m, 18m, false);
        Matched("Ahmedabad Lighting House", "24AAHFA2290R1ZD", "ALH/26-27/318", new DateTime(2026, 12, 8), 60_000m, 18m, true);
        Matched("Solapur Cotton Mills", "27AAFCS4471M1Z3", "SCM/26-27/0187", new DateTime(2026, 12, 9), 72_000m, 5m, false);
        Matched("Joshi & Associates", "27AAFFJ6610B1ZR", "JA/26-27/045", new DateTime(2026, 12, 10), 10_000m, 18m, false);
        Matched("Pune Packaging Co.", "27AAEFP7743N1Z2", "PPC/26-27/233", new DateTime(2026, 12, 12), 9_500m, 18m, false);
        Matched("Mahalaxmi Timber Mart", "27ABMPM5521C1ZT", "MTM/26-27/0655", new DateTime(2026, 12, 16), 36_000m, 18m, false);
        Matched("Gujarat Furniture Works", "24AAGFG1180Q1ZK", "GFW/1219", new DateTime(2026, 12, 19), 30_000m, 18m, true);
        Matched("Solapur Cotton Mills", "27AAFCS4471M1Z3", "SCM/26-27/0203", new DateTime(2026, 12, 22), 50_400m, 5m, false);
        Matched("Deccan Courier Services", "27AAHFD3390K1Z7", "DCS/4471", new DateTime(2026, 12, 31), 7_500m, 18m, false);

        _matchRowsByTab[1].Add(new GstMatchRow
        {
            Supplier = "Mahalaxmi Timber Mart", Gstin = "27ABMPM5521C1ZT", Document = "MTM/26-27/0702", Date = ShortDate(new DateTime(2026, 12, 28)),
            Figures =
            [
                Figures(52_000m, 18m, false, "GSTR-2B", "Expense, {0}".TranslateFormat(ShortDate(new DateTime(2026, 12, 28))), true, ["Use GSTR-2B figures".Translate()]),
                Figures(51_600m, 18m, false, "Books".Translate(), "", false, ["Keep mine".Translate(), "Ask supplier".Translate()]),
            ],
        });

        string[] missingActions = ["Add to books".Translate(), "Link to an expense".Translate(), "Reject in IMS".Translate()];
        var notInBooks = "Not in your books".Translate();
        _matchRowsByTab[2].Add(new GstMatchRow
        {
            Supplier = "Shree Sai Hardware", Gstin = "27ACXPS9012D1ZB", Document = "SSH/1502", Date = ShortDate(new DateTime(2026, 12, 24)),
            Figures = [Figures(9_000m, 18m, false, "", notInBooks, false, missingActions)],
        });
        _matchRowsByTab[2].Add(new GstMatchRow
        {
            Supplier = "Pune Packaging Co.", Gstin = "27AAEFP7743N1Z2", Document = "PPC/26-27/251", Date = ShortDate(new DateTime(2026, 12, 29)),
            Figures = [Figures(5_000m, 18m, false, "", notInBooks, false, missingActions)],
        });

        _matchRowsByTab[3].Add(new GstMatchRow
        {
            Supplier = "Shree Sai Hardware", Gstin = "27ACXPS9012D1ZB", Document = "SSH/1488", Date = ShortDate(new DateTime(2026, 12, 18)),
            Figures = [Figures(25_000m, 18m, false, "", "Expense, {0}".TranslateFormat(ShortDate(new DateTime(2026, 12, 18))), true, ["Ask supplier".Translate(), "Wait".Translate()])],
        });
    }

    private static GstMatchFigures Figures(decimal taxable, decimal rate, bool interState, string source, string inBooks, bool isInBooks, IReadOnlyList<string> actions)
    {
        var tax = Math.Round(taxable * rate / 100, 2);
        return new GstMatchFigures
        {
            Source = source,
            Taxable = Amount(taxable),
            Igst = interState ? Amount(tax) : "",
            Cgst = interState ? "" : Amount(tax / 2),
            Sgst = interState ? "" : Amount(tax / 2),
            InBooks = inBooks,
            IsInBooks = isInBooks,
            Actions = actions,
        };
    }

    #endregion

    #region S15 and S16 GSTR-1

    [ObservableProperty]
    private bool _isGstr1Open;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGstr1TablesTab), nameof(IsGstr1HsnTab), nameof(IsGstr1DocumentsTab))]
    private int _gstr1Tab;

    public bool IsGstr1TablesTab => Gstr1Tab == 0;

    public bool IsGstr1HsnTab => Gstr1Tab == 1;

    public bool IsGstr1DocumentsTab => Gstr1Tab == 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HsnShowsConsumers), nameof(HsnRows))]
    private bool _hsnShowsBusinesses = true;

    public bool HsnShowsConsumers
    {
        get => !HsnShowsBusinesses;
        set => HsnShowsBusinesses = !value;
    }

    public string Gstr1Title => "GSTR-1 · {0}".TranslateFormat("December 2026".Translate());

    public string Gstr1Subtitle => "Sales return. Amounts in ₹, from your books as they are now. Due {0}.".TranslateFormat("11 January 2027");

    public ObservableCollection<GstFormLine> Gstr1Tables { get; } = [];

    public GstFormLine Gstr1Total { get; private set; } = null!;

    public string Gstr1NothingToReport => "Nothing to report in 4B, 6A, 6B, 6C, 8 and 9B (consumers).".Translate();

    public IReadOnlyList<string> Gstr1Notes { get; } =
    [
        "{0} was cancelled. It's counted under Documents issued only.".TranslateFormat(CancelledInvoice),
        "{0} to {1} is over ₹1 lakh and to another state, so it's in table 5.".TranslateFormat("INV/26-27/0451", "Ravi Menon"),
    ];

    public string Gstr1ResultLabel => "Tax on your December sales".Translate();

    public string Gstr1ResultAmount => Rupees(DecemberSalesTax);

    public IReadOnlyList<GstStep> Gstr1Steps { get; } =
    [
        new("1", "Download the file for the GST portal below.".Translate()),
        new("2", "On gst.gov.in, open Services › Returns › Returns Dashboard, choose 2026-27 and December, and under GSTR-1 choose Prepare Offline.".Translate()),
        new("3", "Upload the file and wait until its status is Processed.".Translate()),
        new("4", "Back in GSTR-1, choose Generate Summary, check the totals match this window, and file with EVC or DSC.".Translate()),
        new("5", "Click Mark as filed and paste the ARN.".Translate()),
    ];

    public IReadOnlyList<GstHsnRow> HsnRows => HsnShowsBusinesses ? _hsnBusinesses : _hsnConsumers;

    private readonly List<GstHsnRow> _hsnBusinesses =
    [
        new("9401", "Seats", "NOS", "40", "18%", "2,33,200.00", "4,860.00", "18,558.00", "18,558.00"),
        new("9403", "Other furniture", "NOS", "5", "18%", "1,90,000.00", "13,680.00", "10,260.00", "10,260.00"),
        new("9405", "Lamps and lighting fittings", "NOS", "7", "18%", "22,400.00", "", "2,016.00", "2,016.00"),
        new("9987", "Maintenance and installation", "NA", "0", "18%", "22,400.00", "1,260.00", "1,386.00", "1,386.00"),
        new("", "Total", "", "", "", "4,68,000.00", "19,800.00", "32,220.00", "32,220.00", true),
    ];

    private readonly List<GstHsnRow> _hsnConsumers =
    [
        new("9401", "Seats", "NOS", "47", "18%", "2,70,400.00", "12,672.00", "18,000.00", "18,000.00"),
        new("9403", "Other furniture", "NOS", "8", "18%", "3,04,000.00", "13,680.00", "20,520.00", "20,520.00"),
        new("9405", "Lamps and lighting fittings", "NOS", "30", "18%", "96,000.00", "", "8,640.00", "8,640.00"),
        new("6303", "Curtains and interior blinds", "NOS", "100", "5%", "1,45,000.00", "", "3,625.00", "3,625.00"),
        new("9987", "Maintenance and installation", "NA", "0", "18%", "21,600.00", "1,008.00", "1,440.00", "1,440.00"),
        new("", "Total", "", "", "", "8,37,000.00", "27,360.00", "52,225.00", "52,225.00", true),
    ];

    public IReadOnlyList<GstDocumentSeriesRow> DocumentsIssued { get; } =
    [
        new("Invoices for outward supply".Translate(), FirstDecemberInvoice, LastDecemberInvoice, "64", "1", "63"),
        new("Credit notes".Translate(), CreditNote, CreditNote, "1", "0", "1"),
        new("Invoices for inward supply from unregistered persons (self-invoices)".Translate(), "SI/26-27/0010", "SI/26-27/0011", "2", "0", "2"),
        new("Payment vouchers".Translate(), "PV/26-27/0010", "PV/26-27/0011", "2", "0", "2"),
    ];

    [RelayCommand]
    private void CloseGstr1() => IsGstr1Open = false;

    private void FillGstr1()
    {
        var sources = new Dictionary<string, List<GstFormSource>>
        {
            ["4A"] =
            [
                Invoice("INV/26-27/0399", "Kothari Developers LLP", "27AAKFK3302L1Z9", new DateTime(2026, 12, 1), 68_000m, "27"),
                Invoice("INV/26-27/0405", "Café Mocha Hospitality LLP", "27AAJFC8821P1ZX", new DateTime(2026, 12, 5), 47_600m, "27"),
                Invoice("INV/26-27/0412", "Kothari Developers LLP", "27AAKFK3302L1Z9", new DateTime(2026, 12, 9), 60_000m, "27"),
                Invoice("INV/26-27/0416", "Goa Coastal Resorts Pvt Ltd", "30AACCG4410H1ZQ", new DateTime(2026, 12, 11), 80_000m, "30"),
                Invoice("INV/26-27/0425", "Kothari Developers LLP", "27AAKFK3302L1Z9", new DateTime(2026, 12, 15), 46_000m, "27"),
                Invoice(SampleInvoice, "Café Mocha Hospitality LLP", "27AAJFC8821P1ZX", SampleInvoiceDate, 36_000m, "27"),
                Invoice("INV/26-27/0444", "Kothari Developers LLP", "27AAKFK3302L1Z9", new DateTime(2026, 12, 23), 80_400m, "27"),
                Invoice("INV/26-27/0449", "Goa Coastal Resorts Pvt Ltd", "30AACCG4410H1ZQ", new DateTime(2026, 12, 26), 30_000m, "30"),
                Invoice("INV/26-27/0457", "Kothari Developers LLP", "27AAKFK3302L1Z9", new DateTime(2026, 12, 29), 38_000m, "27"),
            ],
            ["5"] =
            [
                Invoice("INV/26-27/0451", "Ravi Menon", "", new DateTime(2026, 12, 27), 1_20_000m, "29"),
            ],
            ["7"] =
            [
                Place("27", 18m, 5_40_000m),
                Place("27", 5m, 1_45_000m),
                Place("30", 18m, 20_000m),
                Place("24", 18m, 12_000m),
            ],
            ["9B"] =
            [
                new GstFormSource($"{CreditNote} · {ShortDate(new DateTime(2026, 12, 18))} · Kothari Developers LLP",
                    "27AAKFK3302L1Z9 · against {0} · {1} · 18%".TranslateFormat(CreditedInvoice, PlaceOfSupply("27")),
                    "", Amount(-18_000m), "", Amount(-1_620m), Amount(-1_620m)),
            ],
        };

        foreach (var table in DecemberSales)
        {
            Gstr1Tables.Add(new GstFormLine
            {
                Number = table.Table,
                Label = table.Name.Translate(),
                A1 = table.Documents.ToString(CultureInfo.InvariantCulture),
                A2 = Amount(table.Taxable),
                A3 = Cell(table.Igst),
                A4 = Cell(table.Cgst),
                A5 = Cell(table.Sgst),
                Sources = sources[table.Table],
            });
        }

        var total = DecemberSalesTotal;
        Gstr1Total = new GstFormLine
        {
            Label = "Total".Translate(),
            IsTotal = true,
            A1 = total.Documents.ToString(CultureInfo.InvariantCulture),
            A2 = Amount(total.Taxable),
            A3 = Amount(total.Igst),
            A4 = Amount(total.Cgst),
            A5 = Amount(total.Sgst),
        };
    }

    private static string PlaceOfSupply(string stateCode) => $"{stateCode}-{GstStates.ByCode(stateCode)!.Name}";

    /// <summary>A sales invoice at 18%: CGST and SGST within Maharashtra, IGST to another state.</summary>
    private static GstFormSource Invoice(string number, string customer, string gstin, DateTime date, decimal taxable, string stateCode)
    {
        var tax = taxable * 0.18m;
        var interState = stateCode != State.Code;
        var detail = string.Join(" · ", new[]
        {
            gstin, PlaceOfSupply(stateCode), "18%", "invoice value {0}".TranslateFormat(Amount(taxable + tax)),
        }.Where(part => part.Length > 0));
        return new GstFormSource($"{number} · {ShortDate(date)} · {customer}", detail, "", Amount(taxable),
            interState ? Amount(tax) : "", interState ? "" : Amount(tax / 2), interState ? "" : Amount(tax / 2));
    }

    /// <summary>Sales to consumers grouped by place of supply and rate, as table 7 reports them.</summary>
    private static GstFormSource Place(string stateCode, decimal rate, decimal taxable)
    {
        var tax = taxable * rate / 100;
        var interState = stateCode != State.Code;
        return new GstFormSource($"{PlaceOfSupply(stateCode)} · {rate.ToString("0.##", CultureInfo.InvariantCulture)}%", "", "", Amount(taxable),
            interState ? Amount(tax) : "", interState ? "" : Amount(tax / 2), interState ? "" : Amount(tax / 2));
    }

    #endregion

    #region S17 Changes after filing (GSTR-1A)

    [ObservableProperty]
    private bool _isGstr1ChangesOpen;

    public string Gstr1ChangesTitle => "Changes after filing · {0}".TranslateFormat("December 2026".Translate());

    public string Gstr1ChangesIntro => "GSTR-1 was filed on {0}. These records have changed in your books since.".TranslateFormat("10 January 2027");

    public IReadOnlyList<GstChangeRow> Gstr1Changes { get; private set; } = [];

    public string Gstr1ChangesEffect => "Effect on tax: none. {0} before and after.".TranslateFormat(Rupees(DecemberSalesTax));

    public string Gstr1ChangesStepsTitle => "GSTR-1A has no upload file, so enter these on the portal:".Translate();

    public IReadOnlyList<GstStep> Gstr1ChangesSteps { get; } =
    [
        new("1", "On gst.gov.in, open Returns Dashboard, choose 2026-27 and December, and under GSTR-1A choose Prepare Online.".Translate()),
        new("2", "In 4A, add {0} for {1} as shown.".TranslateFormat("INV/26-27/0430", "27AAQCS5512K1Z3")),
        new("3", "In 7, take {0} taxable, {1} CGST and {2} SGST off Maharashtra 18%.".TranslateFormat(Rupees(16_000m), Rupees(1_440m), Rupees(1_440m))),
        new("4", "File GSTR-1A, then file GSTR-3B.".Translate()),
    ];

    public string Gstr1ChangesWarning => "GSTR-1A can be filed only once for December, and only before GSTR-3B.".Translate();

    [RelayCommand]
    private void CloseGstr1Changes() => IsGstr1ChangesOpen = false;

    private void FillGstr1Changes()
    {
        Gstr1Changes =
        [
            new GstChangeRow(
                "Customer GSTIN added".Translate(),
                "INV/26-27/0430",
                ShortDate(new DateTime(2026, 12, 14)),
                "Sharma Interiors Pvt Ltd",
                "7 → 4A",
                string.Join("\n", "Consumer sale".Translate(), "Maharashtra 18%", "Taxable {0}".TranslateFormat(Amount(16_000m))),
                string.Join("\n", "27AAQCS5512K1Z3", "Taxable {0}".TranslateFormat(Amount(16_000m)), $"CGST {Amount(1_440m)}", $"SGST {Amount(1_440m)}")),
        ];
    }

    #endregion

    #region S18 Import GSTR-2B

    [ObservableProperty]
    private bool _isImportGstr2bOpen;

    public IReadOnlyList<GstStep> ImportGstr2bSteps { get; } =
    [
        new("1", "On gst.gov.in, open Returns Dashboard, choose 2026-27 and December, and open GSTR-2B.".Translate()),
        new("2", "Click Download, then Generate JSON file to download.".Translate()),
        new("3", "Choose the downloaded file here. A .zip is fine.".Translate()),
    ];

    public string ImportGstr2bFile => $"returns_14012027_R2B_{Gstin}.zip";

    public string ImportGstr2bTitle => "GSTR-2B for December 2026, made on {0}".TranslateFormat(ShortDate(GstR2bMade));

    public string ImportGstr2bDetail => "{0} documents from {1} suppliers · {2} GST".TranslateFormat(GstR2bDocuments, GstR2bSuppliers, Rupees(GstR2bOffered));

    [RelayCommand]
    private void CloseImportGstr2b() => IsImportGstr2bOpen = false;

    #endregion

    #region S20 GSTR-3B

    [ObservableProperty]
    private bool _isGstr3bOpen;

    public string Gstr3bTitle => "GSTR-3B · {0}".TranslateFormat("December 2026".Translate());

    public string Gstr3bSubtitle => "Monthly summary and payment. Amounts in ₹ from your books. Due {0}.".TranslateFormat("20 January 2027");

    public ObservableCollection<object> Gstr3bCards { get; } = [];

    public string Gstr3bResultLabel => "Pay in cash".Translate();

    public string Gstr3bResultAmount => Rupees(GstR3bCash);

    public string Gstr3bResultDetail => "IGST {0} · CGST {1} · SGST {2}".TranslateFormat(Amount(5_760m), Amount(60_991m), Amount(60_991m));

    public IReadOnlyList<GstStep> Gstr3bSteps { get; } =
    [
        new("1", "Create a challan for these amounts: Services › Payments › Create Challan, and pay it.".Translate()),
        new("2", "Open GSTR-3B for December 2026, choose Prepare Offline › Upload, and upload the file.".Translate()),
        new("3", "Check each table matches this window, then Make Payment / Post Credit to Ledger and file with EVC or DSC.".Translate()),
        new("4", "Click Mark as filed and enter the ARN and challan.".Translate()),
    ];

    [RelayCommand]
    private void CloseGstr3b() => IsGstr3bOpen = false;

    /// <summary>The GSTR-2B documents 4A(5) claims: every matched one, and the partly matched one at the books' lower figure.</summary>
    private IEnumerable<GstFormSource> ClaimedPurchases()
    {
        foreach (var row in _matchRowsByTab[0])
            yield return ClaimedPurchase(row, row.Figures[0], "");

        foreach (var row in _matchRowsByTab[1])
            yield return ClaimedPurchase(row, row.Figures[^1], "at your books' lower figure".Translate());
    }

    private static GstFormSource ClaimedPurchase(GstMatchRow row, GstMatchFigures figures, string note) =>
        new($"{row.Document} · {row.Supplier}", string.Join(" · ", new[] { row.Date, row.Gstin, note }.Where(part => part.Length > 0)),
            "", figures.Igst, figures.Cgst, figures.Sgst, "");

    private void FillGstr3b()
    {
        var zero = Amount(0m);
        string[] tax = ["Taxable value".Translate(), "IGST", "CGST", "SGST", "Cess".Translate()];

        Gstr3bCards.Add(new GstFormCard
        {
            Number = "3.1", Title = "Tax on sales and reverse-charge purchases".Translate(),
            H1 = tax[0], H2 = tax[1], H3 = tax[2], H4 = tax[3], H5 = tax[4],
            Lines =
            [
                new GstFormLine { Number = "(a)", Label = "Taxable sales".Translate(), IsLocked = true,
                    A1 = Amount(DecemberSalesTotal.Taxable), A2 = Amount(DecemberSalesTotal.Igst), A3 = Amount(DecemberSalesTotal.Cgst), A4 = Amount(DecemberSalesTotal.Sgst), A5 = zero },
                new GstFormLine { Number = "(b)", Label = "Exports and sales to SEZ units".Translate(), IsLocked = true, A1 = zero, A2 = zero },
                new GstFormLine { Number = "(c)", Label = "Nil-rated and exempt sales".Translate(), IsLocked = true, A1 = zero },
                new GstFormLine
                {
                    Number = "(d)", Label = "Purchases where you pay the GST (reverse charge)".Translate(),
                    A1 = Amount(ReverseChargeTaxable), A2 = zero, A3 = Amount(ReverseChargeCgst), A4 = Amount(ReverseChargeSgst), A5 = zero,
                    Sources =
                    [
                        new GstFormSource("SI/26-27/0010 · {0}".TranslateFormat("Suresh Bhosale"), "Shop rent, December".Translate(), Amount(45_000m), "", Amount(4_050m), Amount(4_050m), ""),
                        new GstFormSource("SI/26-27/0011 · {0}".TranslateFormat("Adv. Kiran Pawar"), "Legal fees".Translate(), Amount(15_000m), "", Amount(1_350m), Amount(1_350m), ""),
                    ],
                },
                new GstFormLine { Number = "(e)", Label = "Non-GST sales".Translate(), IsLocked = true, A1 = zero },
            ],
            Note = "The portal fills these from your GSTR-1 and won't let you change them.".Translate(),
            NoteHasLock = true,
        });

        Gstr3bCards.Add(new GstFormCard
        {
            Number = "3.2", Title = "Sales to consumers in other states (part of 3.1 a)".Translate(),
            H1 = tax[0], H2 = tax[1],
            Lines =
            [
                new GstFormLine { Label = PlaceOfSupply("29"), A1 = Amount(1_20_000m), A2 = Amount(21_600m) },
                new GstFormLine { Label = PlaceOfSupply("30"), A1 = Amount(20_000m), A2 = Amount(3_600m) },
                new GstFormLine { Label = PlaceOfSupply("24"), A1 = Amount(12_000m), A2 = Amount(2_160m) },
            ],
        });

        Gstr3bCards.Add(new GstFormCard
        {
            Number = "4", Title = "Credit on purchases".Translate(),
            H2 = tax[1], H3 = tax[2], H4 = tax[3],
            Lines =
            [
                new GstFormLine { Number = "A(3)", Label = "Reverse-charge purchases (from 3.1 d)".Translate(), A2 = zero, A3 = Amount(ReverseChargeCgst), A4 = Amount(ReverseChargeSgst) },
                new GstFormLine
                {
                    Number = "A(5)", Label = "All other credit (from GSTR-2B, matched)".Translate(), A2 = Amount(41_400m), A3 = Amount(23_454m), A4 = Amount(23_454m),
                    Sources = [.. ClaimedPurchases()],
                },
                new GstFormLine { Number = "B", Label = "Credit taken back".Translate(), A2 = zero, A3 = zero, A4 = zero },
                new GstFormLine { Number = "C", Label = "Net credit".Translate(), IsTotal = true, A2 = Amount(41_400m), A3 = Amount(28_854m), A4 = Amount(28_854m) },
                new GstFormLine { Number = "D", Label = "Credit you can't claim".Translate(), A2 = zero, A3 = zero, A4 = zero },
            ],
            Note = "GSTR-2B offers {0}. {1} is claimed: 2 documents not in your books, and {2} of difference on {3}, are left out."
                .TranslateFormat(Rupees(GstR2bOffered), Rupees(CreditClaimed), Rupees(72m), "MTM/26-27/0702"),
        });

        Gstr3bCards.Add(new GstFormCard
        {
            Number = "5", Title = "Exempt, nil-rated and non-GST purchases".Translate(),
            H1 = "Value".Translate(),
            Lines =
            [
                new GstFormLine { Label = "From other states".Translate(), A1 = zero },
                new GstFormLine { Label = "Within Maharashtra".Translate(), A1 = Amount(8_400m) },
            ],
        });

        Gstr3bCards.Add(new GstFormCard
        {
            Number = "5.1", Title = "Interest and late fee".Translate(),
            H2 = tax[1], H3 = tax[2], H4 = tax[3], H5 = tax[4],
            Lines =
            [
                new GstFormLine { Label = "Interest".Translate(), A2 = zero, A3 = zero, A4 = zero, A5 = zero },
                new GstFormLine { Label = "Late fee".Translate(), A3 = zero, A4 = zero },
            ],
            Note = "The portal works these out if you file late.".Translate(),
        });

        var mustBeCash = "must be cash".Translate();
        Gstr3bCards.Add(new GstPaymentCard
        {
            Number = "6.1", Title = "Paying the tax".Translate(),
            Lines =
            [
                new GstFormLine { Label = "IGST", A1 = Amount(DecemberSalesTotal.Igst), A2 = Amount(41_400m), A3 = Amount(5_760m) },
                new GstFormLine { Label = "CGST", A1 = Amount(DecemberSalesTotal.Cgst), A2 = Amount(28_854m), A3 = Amount(55_591m) },
                new GstFormLine { Label = "SGST", A1 = Amount(DecemberSalesTotal.Sgst), A2 = Amount(28_854m), A3 = Amount(55_591m) },
                new GstFormLine { Label = "CGST, reverse charge".Translate(), A1 = Amount(ReverseChargeCgst), A2 = mustBeCash, A3 = Amount(ReverseChargeCgst) },
                new GstFormLine { Label = "SGST, reverse charge".Translate(), A1 = Amount(ReverseChargeSgst), A2 = mustBeCash, A3 = Amount(ReverseChargeSgst) },
                new GstFormLine { Label = "Total".Translate(), IsTotal = true, A1 = Amount(GstR3bOwed), A2 = Amount(GstR3bPaidWithCredit), A3 = Amount(GstR3bCash) },
            ],
            Note = "IGST credit pays IGST first, then CGST and SGST. CGST and SGST credit pay their own tax first. Reverse-charge tax is always paid in cash.".Translate(),
        });
    }

    #endregion

    #region S21 Composition: CMP-08 and GSTR-4

    public static string CompositionShop { get; } = "Sai Kirana Stores";

    public static string CompositionGstin { get; } = "27BKLPS3344E1Z8";

    public static decimal CompositionQuarterTax { get; } = 18_600m;

    public static decimal CompositionSalesThisYear { get; } = 50_60_000m;

    [ObservableProperty]
    private bool _isCompositionOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCmp08Tab), nameof(IsGstr4Tab), nameof(CompositionTitle), nameof(CompositionSubtitle))]
    private int _compositionTab;

    public bool IsCmp08Tab => CompositionTab == 0;

    public bool IsGstr4Tab => CompositionTab == 1;

    public string CompositionTitle => IsCmp08Tab ? "CMP-08 · {0}".TranslateFormat("October–December 2026".Translate()) : "GSTR-4 · 2026-27";

    public string CompositionSubtitle => IsCmp08Tab
        ? "Quarterly payment for composition dealers. Due {0}.".TranslateFormat("18 January 2027")
        : "Annual return for composition dealers. Due {0}.".TranslateFormat("30 June 2027");

    public ObservableCollection<GstFormCard> Cmp08Cards { get; } = [];

    public ObservableCollection<GstFormCard> Gstr4Cards { get; } = [];

    public string Cmp08ResultAmount => Rupees(CompositionQuarterTax);

    public string CompositionNote => "Composition is 1% of sales: 0.5% CGST and 0.5% SGST. You've sold {0} this year, under the {1} limit."
        .TranslateFormat(RupeesWhole(CompositionSalesThisYear), "₹1.5\u00A0crore");

    public IReadOnlyList<GstStep> Cmp08Steps { get; } =
    [
        new("1", "On gst.gov.in, open Returns Dashboard, choose 2026-27 and the quarter, and open CMP-08 › Prepare Online.".Translate()),
        new("2", "Enter the figures in the boxes numbered as here.".Translate()),
        new("3", "Pay and file with EVC. Click Mark as filed and enter the ARN.".Translate()),
    ];

    [RelayCommand]
    private void CloseComposition() => IsCompositionOpen = false;

    private void FillComposition()
    {
        var zero = Amount(0m);
        string value = "Value".Translate(), cgst = "CGST", sgst = "SGST";

        Cmp08Cards.Add(new GstFormCard
        {
            Title = "Tax for the quarter".Translate(),
            H1 = value, H2 = cgst, H3 = sgst,
            Lines =
            [
                new GstFormLine { Number = "1", Label = "Sales, including exempt".Translate(), A1 = Amount(18_60_000m), A2 = Amount(9_300m), A3 = Amount(9_300m) },
                new GstFormLine { Number = "2", Label = "Purchases where you pay the GST (reverse charge)".Translate(), A1 = zero, A2 = zero, A3 = zero },
                new GstFormLine { Number = "3", Label = "Tax on imported services".Translate(), A1 = zero, A2 = zero, A3 = zero },
                new GstFormLine { Number = "4", Label = "Tax to pay (1+2+3)".Translate(), IsTotal = true, A2 = Amount(9_300m), A3 = Amount(9_300m) },
                new GstFormLine { Number = "5", Label = "Interest".Translate(), A2 = zero, A3 = zero },
            ],
        });

        Gstr4Cards.Add(new GstFormCard
        {
            Number = "4", Title = "Purchases".Translate(),
            H1 = value, H2 = cgst, H3 = sgst,
            Lines =
            [
                new GstFormLine { Number = "4A", Label = "Nashik Wholesale Grocers", Detail = "27AAKFN2210C1ZP", A1 = Amount(26_40_000m), A2 = Amount(66_000m), A3 = Amount(66_000m) },
                new GstFormLine { Number = "4A", Label = "Godavari Oil Mills", Detail = "27AABCG7781R1Z4", A1 = Amount(10_20_000m), A2 = Amount(25_500m), A3 = Amount(25_500m) },
                new GstFormLine { Number = "4A", Label = "Sahyadri Dairy Products", Detail = "27AAGCS5560L1Z8", A1 = Amount(7_60_000m), A2 = Amount(19_000m), A3 = Amount(19_000m) },
                new GstFormLine { Number = "4B", Label = "Reverse charge, from registered suppliers".Translate(), A1 = zero, A2 = zero, A3 = zero },
                new GstFormLine { Number = "4C", Label = "From unregistered suppliers".Translate(), A1 = zero, A2 = zero, A3 = zero },
                new GstFormLine { Number = "4D", Label = "Imported services".Translate(), A1 = zero, A2 = zero, A3 = zero },
            ],
        });

        var notYet = "not yet".Translate();
        Gstr4Cards.Add(new GstFormCard
        {
            Number = "5", Title = "Tax paid with CMP-08".Translate(),
            H1 = value, H2 = cgst, H3 = sgst,
            Lines =
            [
                new GstFormLine { Number = "Q1", Label = "April–June".Translate(), A1 = Amount(15_20_000m), A2 = Amount(7_600m), A3 = Amount(7_600m) },
                new GstFormLine { Number = "Q2", Label = "July–September".Translate(), A1 = Amount(16_80_000m), A2 = Amount(8_400m), A3 = Amount(8_400m) },
                new GstFormLine { Number = "Q3", Label = "October–December".Translate(), A1 = Amount(18_60_000m), A2 = Amount(9_300m), A3 = Amount(9_300m) },
                new GstFormLine { Number = "Q4", Label = "January–March".Translate(), A1 = notYet },
            ],
        });

        Gstr4Cards.Add(new GstFormCard
        {
            Number = "6", Title = "Sales by rate".Translate(),
            H1 = value, H2 = cgst, H3 = sgst,
            Lines = [new GstFormLine { Label = "1%, so far".Translate(), A1 = Amount(CompositionSalesThisYear), A2 = Amount(25_300m), A3 = Amount(25_300m) }],
        });

        Gstr4Cards.Add(new GstFormCard
        {
            Number = "8", Title = "TDS and TCS credit".Translate(),
            H1 = value, H2 = cgst, H3 = sgst,
            Lines = [new GstFormLine { Label = "None this year".Translate(), A1 = zero, A2 = zero, A3 = zero }],
        });
    }

    #endregion

    #region S22 GSTR-9

    public static DateTime Gstr9Filed { get; } = new(2026, 12, 29);

    [ObservableProperty]
    private bool _isGstr9Open;

    public string Gstr9Title => "GSTR-9 · 2025-26";

    public string Gstr9Intro => "Annual return. Needed because your 2025-26 turnover, {0}, is over ₹2 crore.".TranslateFormat(RupeesWhole(TurnoverLastYear));

    public string Gstr9AuditNote => "GSTR-9C isn't needed: that's only over ₹5 crore.".Translate();

    public string Gstr9FiledText => "Filed {0}".TranslateFormat(ShortDate(Gstr9Filed));

    public ObservableCollection<object> Gstr9Cards { get; } = [];

    public IReadOnlyList<GstStep> Gstr9Steps { get; } =
    [
        new("1", "On gst.gov.in, open GSTR-9 for 2025-26 and download the system-computed file.".Translate()),
        new("2", "Open it in GSTN's GSTR-9 offline tool and enter these figures in the matching tables, or paste them from the Excel download.".Translate()),
        new("3", "Generate the upload file in the tool, upload it, check and file with EVC or DSC.".Translate()),
    ];

    [RelayCommand]
    private void CloseGstr9() => IsGstr9Open = false;

    private void FillGstr9()
    {
        var zero = Amount(0m);
        Gstr9Cards.Add(new GstFormCard
        {
            Number = "Part II".Translate(), Title = "Sales".Translate(),
            H1 = "Taxable value".Translate(), H2 = "IGST", H3 = "CGST", H4 = "SGST",
            Lines =
            [
                new GstFormLine { Number = "4A", Label = "Sales to consumers".Translate(), A1 = Amount(1_33_20_000m), A2 = Amount(3_24_000m), A3 = Amount(9_84_800m), A4 = Amount(9_84_800m) },
                new GstFormLine { Number = "4B", Label = "Sales to registered businesses".Translate(), A1 = Amount(1_09_20_000m), A2 = Amount(4_32_000m), A3 = Amount(7_66_800m), A4 = Amount(7_66_800m) },
                new GstFormLine { Number = "4G", Label = "Reverse-charge purchases".Translate(), A1 = Amount(7_20_000m), A2 = zero, A3 = Amount(64_800m), A4 = Amount(64_800m) },
                new GstFormLine { Number = "4I", Label = "Credit notes".Translate(), A1 = Amount(-2_40_000m), A2 = zero, A3 = Amount(-21_600m), A4 = Amount(-21_600m) },
                new GstFormLine { Number = "4N", Label = "Total".Translate(), IsTotal = true, A1 = Amount(2_47_20_000m), A2 = Amount(7_56_000m), A3 = Amount(17_94_800m), A4 = Amount(17_94_800m) },
            ],
        });

        Gstr9Cards.Add(new GstFormCard
        {
            Number = "Part III".Translate(), Title = "Credit".Translate(),
            H2 = "IGST", H3 = "CGST", H4 = "SGST",
            Lines =
            [
                new GstFormLine { Number = "6A", Label = "Credit claimed in GSTR-3Bs".Translate(), A2 = Amount(4_80_000m), A3 = Amount(3_10_000m), A4 = Amount(3_10_000m) },
                new GstFormLine { Number = "6B", Label = "Inputs".Translate(), A2 = Amount(4_80_000m), A3 = Amount(2_20_000m), A4 = Amount(2_20_000m) },
                new GstFormLine { Number = "6B", Label = "Input services".Translate(), A2 = zero, A3 = Amount(25_200m), A4 = Amount(25_200m) },
                new GstFormLine { Number = "6C", Label = "Reverse charge, unregistered suppliers".Translate(), A2 = zero, A3 = Amount(64_800m), A4 = Amount(64_800m) },
                new GstFormLine { Number = "6O", Label = "Total of 6B to 6N".Translate(), IsTotal = true, A2 = Amount(4_80_000m), A3 = Amount(3_10_000m), A4 = Amount(3_10_000m) },
                new GstFormLine { Number = "6J", Label = "Difference (6A − 6O)".Translate(), A2 = zero, A3 = zero, A4 = zero },
                new GstFormLine { Number = "8A", Label = "Credit in GSTR-2B".Translate(), Detail = "The portal fills this.".Translate() },
            ],
        });

        Gstr9Cards.Add(new GstPaymentCard
        {
            Number = "Part IV".Translate(), Title = "Tax paid".Translate(),
            Lines =
            [
                new GstFormLine { Label = "IGST", A1 = Amount(7_56_000m), A2 = Amount(4_80_000m), A3 = Amount(2_76_000m) },
                new GstFormLine { Label = "CGST", A1 = Amount(17_94_800m), A2 = Amount(3_10_000m), A3 = Amount(14_84_800m) },
                new GstFormLine { Label = "SGST", A1 = Amount(17_94_800m), A2 = Amount(3_10_000m), A3 = Amount(14_84_800m) },
            ],
        });
    }

    #endregion

    #region S23 Due dates

    [ObservableProperty]
    private bool _isDueDatesOpen;

    public ObservableCollection<IndiaDueDateRow> DueDates { get; } = [];

    public IReadOnlyList<string> DueDateSpans { get; } = ["Next 30 days".Translate(), "Next 60 days".Translate(), "Next 90 days".Translate(), "Rest of 2026-27".Translate()];

    [ObservableProperty]
    private string _dueDateSpan = "Next 60 days".Translate();

    public IReadOnlyList<string> DueDateKinds { get; } = ["All".Translate(), "GST".Translate(), "Payroll".Translate(), "TDS".Translate(), "Income tax".Translate()];

    [ObservableProperty]
    private string _dueDateKind = "All".Translate();

    [ObservableProperty]
    private bool _remindBeforeDueDates = true;

    [RelayCommand]
    private void CloseDueDates() => IsDueDatesOpen = false;

    private void FillDueDates()
    {
        var december = "December".Translate();
        var october = "Oct–Dec".Translate();
        var july = "July–December".Translate();
        var january = "January".Translate();
        var year = "2026-27";

        Due(new DateTime(2027, 1, 15), "PF (EPFO): upload ECR and pay".Translate(), "December pay".Translate(), 26_608m, "Due today".Translate(), IndiaTone.Warning);
        Due(new DateTime(2027, 1, 15), "ESI (ESIC): upload contributions and pay".Translate(), "December pay".Translate(), 2_260m, "Due today".Translate(), IndiaTone.Warning);
        Due(new DateTime(2027, 1, 15), "Labour Welfare Fund, Maharashtra".Translate(), july, 500m, "Paid {0}".TranslateFormat("12 Jan"), IndiaTone.Good);
        Due(new DateTime(2027, 1, 18), "Final pay for {0}".TranslateFormat("Amit Shinde"), "Left {0}".TranslateFormat("15 Jan"), 20_403m, "Due".Translate(), IndiaTone.Warning);
        Due(new DateTime(2027, 1, 20), "GSTR-3B and GST payment".Translate(), december, GstR3bCash, "Due".Translate(), IndiaTone.Warning);
        Due(new DateTime(2027, 1, 31), "Form 138 (was 24Q): TDS on salaries".Translate(), october, null, "Ready".Translate(), IndiaTone.Info);
        Due(new DateTime(2027, 1, 31), "Form 140 (was 26Q): TDS on supplier payments".Translate(), october, null, "Ready".Translate(), IndiaTone.Info);
        Due(new DateTime(2027, 1, 31), "Labour Welfare Fund return (Form A-1)".Translate(), july, null, "Open".Translate(), IndiaTone.Neutral);
        Due(new DateTime(2027, 2, 7), "TDS deposit: salaries and supplier payments".Translate(), january, null, "Open".Translate(), IndiaTone.Neutral);
        Due(new DateTime(2027, 2, 11), "GSTR-1".Translate(), january, null, "Open".Translate(), IndiaTone.Neutral);
        Due(new DateTime(2027, 2, 20), "GSTR-3B and GST payment".Translate(), january, null, "Open".Translate(), IndiaTone.Neutral);
        Due(AdvanceTaxDue, "Advance tax: the whole year".Translate(), year, IncomeTaxFullYear, "Open".Translate(), IndiaTone.Neutral);
        Due(new DateTime(2027, 3, 15), "Professional Tax return (Form III)".Translate(), year, 9_500m, "Open".Translate(), IndiaTone.Neutral);
    }

    private void Due(DateTime date, string what, string forText, decimal? amount, string status, IndiaTone tone) =>
        DueDates.Add(new IndiaDueDateRow
        {
            Date = date,
            What = what,
            For = forText,
            AmountText = amount is { } a ? Amount(a) : "",
            Status = status,
            Tone = tone,
        });

    #endregion

    #region S24 Nil return by SMS

    [ObservableProperty]
    private bool _isNilSmsOpen;

    public string NilSmsIntro => "There's nothing to report for {0}, so you can file by SMS. From the mobile number registered on the GST portal, send this to {1}:"
        .TranslateFormat("May 2026".Translate(), "14409");

    public string NilSmsText => $"NIL 3B {Gstin} 052026";

    public string NilSmsReplyIntro => "You'll get a 6-digit code back. Reply:".Translate();

    public string NilSmsReply => "CNF 3B <code>";

    public string NilSmsArnNote => "The portal then texts you an ARN.".Translate();

    [ObservableProperty]
    private string _nilSmsArn = "";

    [ObservableProperty]
    private DateTimeOffset? _nilSmsFiledOn = new DateTimeOffset(2026, 6, 12, 0, 0, 0, TimeSpan.FromHours(5.5));

    [RelayCommand]
    private void CloseNilSms() => IsNilSmsOpen = false;

    #endregion
}
