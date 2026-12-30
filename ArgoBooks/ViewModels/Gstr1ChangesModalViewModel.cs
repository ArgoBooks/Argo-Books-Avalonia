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
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A record changed since GSTR-1 was filed, as the changes window lists it.</summary>
public sealed record Gstr1ChangeRow(string Change, string Document, string Date, string Customer, string Table, string AsFiled, string Now, string Note)
{
    public bool HasNote => Note.Length > 0;
}

/// <summary>What the changes window asks the filing window to record: its wording, the earliest date it takes, and what to do with the details.</summary>
public sealed record GstAmendmentFiling(string Title, string Subtitle, string ConfirmText, string Note, DateTime Earliest, Action<GstFilingDetails> Record);

/// <summary>
/// The changes after filing window (screen S17): each record that changed since GSTR-1 or the IFF was filed, what it was filed as and what it is now,
/// how to enter the changes in GSTR-1A while it is open or in the next GSTR-1 (or IFF) when it isn't, and Mark GSTR-1A as filed.
/// </summary>
public partial class Gstr1ChangesModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly SalesTaxRulesService _rules;
    private readonly Func<DateTime> _today;
    private readonly Func<Gstr1SaveRequest, Task<string?>> _pickFile;
    private readonly Action<GstAmendmentFiling> _openFiling;
    private Gstr1AmendmentPlan? _plan;

    public Gstr1ChangesModalViewModel() : this(() => App.CompanyManager?.CompanyData, SalesTaxRulesService.Shared, () => DateTime.Today)
    {
    }

    /// <param name="pickFile">Asks where to save the PDF and gives back its full path, or null when the owner cancels.</param>
    /// <param name="openFiling">Opens the window that records the filing date and ARN.</param>
    public Gstr1ChangesModalViewModel(Func<CompanyData?> data, SalesTaxRulesService rules, Func<DateTime> today,
        Func<Gstr1SaveRequest, Task<string?>>? pickFile = null, Action<GstAmendmentFiling>? openFiling = null)
    {
        _data = data;
        _rules = rules;
        _today = today;
        _pickFile = pickFile ?? Gstr1ModalViewModel.PickWithStorageAsync;
        _openFiling = openFiling ?? (filing => App.GstFileModalViewModel?.OpenFor(filing));
    }

    /// <summary>The changes as worked out when the window opened.</summary>
    public Gstr1AmendmentPlan? Plan => _plan;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _intro = "";

    public ObservableCollection<Gstr1ChangeRow> Rows { get; } = [];

    [ObservableProperty]
    private string _effect = "";

    [ObservableProperty]
    private string _stepsTitle = "";

    public ObservableCollection<GstStep> Steps { get; } = [];

    [ObservableProperty]
    private bool _hasSteps;

    [ObservableProperty]
    private string _nextStepsTitle = "";

    public ObservableCollection<GstStep> NextSteps { get; } = [];

    [ObservableProperty]
    private bool _hasNextSteps;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    private string _warning = "";

    public bool HasWarning => Warning.Length > 0;

    /// <summary>True when GSTR-1A has changes to take, so its button shows.</summary>
    [ObservableProperty]
    private bool _showsGstr1AButton;

    /// <summary>True while the portal has GSTR-1A open.</summary>
    [ObservableProperty]
    private bool _canMarkGstr1AFiled;

    /// <summary>True when every change waits for the next GSTR-1, so the button that records them as amended shows.</summary>
    [ObservableProperty]
    private bool _showsAmendedButton;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    [ObservableProperty]
    private bool _messageIsError;

    public bool HasMessage => Message.Length > 0;

    public void Open(GstReturnEntry entry)
    {
        if (_data() is not { } data || Gstr1Amendments.For(data, entry, _today(), _rules) is not { } plan)
            return;

        Show(plan);
        Message = "";
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    private void Show(Gstr1AmendmentPlan plan)
    {
        _plan = plan;
        var ret = plan.Entry.Return;
        string month = MonthsName(ret);
        Title = "Changes after filing · {0}".TranslateFormat(plan.IsIff ? $"IFF {PeriodName(ret)}" : PeriodName(ret));
        Intro = ((plan.Copy.ReturnId, plan.IsIff) switch
        {
            (Gstr1Amendments.Gstr1AId, _) => "GSTR-1A was filed on {0}. These records have changed in your books since.",
            (Gstr1Amendments.AmendedId, true) => "Your IFF amendments were filed on {0}. These records have changed in your books since.",
            (Gstr1Amendments.AmendedId, false) => "Your GSTR-1 amendments were filed on {0}. These records have changed in your books since.",
            (_, true) => "The IFF was filed on {0}. These records have changed in your books since.",
            _ => "GSTR-1 was filed on {0}. These records have changed in your books since."
        }).TranslateFormat(LongDate(plan.Copy.FiledOn));

        Rows.Clear();
        foreach (var change in plan.Changes)
            Rows.Add(RowOf(change));

        Effect = EffectText(plan.TaxAsFiled, plan.TaxNow);

        var inGstr1A = plan.In(Gstr1AmendIn.Gstr1A);
        var inNext = plan.In(Gstr1AmendIn.NextGstr1);
        StepsTitle = "GSTR-1A has no upload file, so enter these on the portal:".Translate();
        Fill(Steps, inGstr1A.Count == 0 ? [] : Gstr1ASteps(plan, ret));
        HasSteps = Steps.Count > 0;
        NextStepsTitle = (plan.IsIff ? "Enter these as amendments in your next IFF or in the quarter's GSTR-1:"
            : HasSteps ? "These go in your next GSTR-1 instead:" : "Enter these as amendments in your next GSTR-1:").Translate();
        Fill(NextSteps, inNext.Count == 0 ? [] : plan.IsIff ? IffSteps(plan, ret) : NextGstr1Steps(plan, ret));
        HasNextSteps = NextSteps.Count > 0;

        Warning = plan.State switch
        {
            Gstr1AState.Closed => "GSTR-3B for {0} is filed, so GSTR-1A is closed. Enter these as amendments in your next GSTR-1 on the portal (tables 9A, 9C and 10).".TranslateFormat(month),
            Gstr1AState.Filed => "GSTR-1A for {0} was filed on {1}, and it can be filed only once. Enter these as amendments in your next GSTR-1 on the portal (tables 9A, 9C and 10)."
                .TranslateFormat(month, LongDate(plan.Gstr1AFiled!.FiledOn)),
            Gstr1AState.NotOpenYet when HasSteps => "GSTR-1A for {0} opens on {1}, the day GSTR-1 is due. It can be filed only once, and only before GSTR-3B."
                .TranslateFormat(month, LongDate(plan.OpensOn)),
            Gstr1AState.Open when HasSteps => "GSTR-1A can be filed only once for {0}, and only before GSTR-3B.".TranslateFormat(month),
            _ => ""
        };

        ShowsGstr1AButton = HasSteps;
        CanMarkGstr1AFiled = HasSteps && plan.State == Gstr1AState.Open;
        ShowsAmendedButton = !HasSteps && HasNextSteps;
    }

    private static void Fill(ObservableCollection<GstStep> steps, IEnumerable<string> texts)
    {
        steps.Clear();
        foreach (var text in texts)
            steps.Add(new GstStep((steps.Count + 1).ToString(CultureInfo.CurrentCulture), text));
    }

    private static Gstr1ChangeRow RowOf(Gstr1Change change)
    {
        string label = (change.Kind switch
        {
            Gstr1ChangeKind.NewDocument => "New document",
            Gstr1ChangeKind.Removed => "Document deleted or cancelled",
            Gstr1ChangeKind.GstinAdded => "Customer GSTIN added",
            Gstr1ChangeKind.GstinChanged => "Customer GSTIN changed",
            Gstr1ChangeKind.GstinRemoved => "Customer GSTIN removed",
            Gstr1ChangeKind.PlaceChanged => "Place of supply changed",
            Gstr1ChangeKind.HsnOrRateChanged => "HSN or rate changed",
            Gstr1ChangeKind.NumberOrDateChanged => "Number or date changed",
            _ => "Amount changed"
        }).Translate();
        string table = (change.FromTable, change.ToTable) switch
        {
            ("", var to) => to,
            (var from, "") => from,
            var (from, to) when from == to => from,
            var (from, to) => $"{from} → {to}"
        };
        bool showPlace = change.Kind is Gstr1ChangeKind.PlaceChanged or Gstr1ChangeKind.HsnOrRateChanged;
        bool showNumber = change.Kind == Gstr1ChangeKind.NumberOrDateChanged;
        return new Gstr1ChangeRow(label, change.Number, change.Date is { } date ? DateFormatService.Format(date) : "", change.Customer, table,
            change.Filed is { } filed && change.Kind != Gstr1ChangeKind.NewDocument ? Side(filed, showPlace, showNumber) : "Not filed".Translate(),
            change.Now is { } now ? Side(now, showPlace, showNumber) : "Not in your books now".Translate(),
            change.Reason is { } reason ? DueDatesModalViewModel.Show(reason) : "");
    }

    /// <summary>A document as filed or as it is now: its number and date when they changed, the buyer's GSTIN or the kind of sale, the state and rate for a consumer, the value and the tax.</summary>
    private static string Side(GstFiledFacts facts, bool showPlace, bool showNumber)
    {
        var lines = new List<string>();
        if (showNumber)
            lines.Add(NumberAndDate(facts.Number, facts.Date));
        string? gstin = string.IsNullOrWhiteSpace(facts.Gstin) ? null : facts.Gstin;
        lines.Add(gstin ?? (facts.Table switch
        {
            "6A" => "Export",
            "8" => "Nil-rated or exempt sale",
            "9B" => "Note to a consumer",
            _ => "Consumer sale"
        }).Translate());
        if (gstin == null || showPlace)
            lines.Add($"{StateName(facts.PlaceOfSupply)} {Rates(facts)}".Trim());
        lines.Add("Taxable {0}".TranslateFormat(Amount(facts.Lines.Sum(l => l.Taxable))));
        lines.AddRange(HeadParts(HeadsOf(facts), Amount));
        return string.Join("\n", lines);
    }

    private static string EffectText(decimal before, decimal after)
    {
        decimal difference = Math.Round(after - before, 0, MidpointRounding.AwayFromZero);
        return difference switch
        {
            0 => "Effect on tax: none. {0} before and after.".TranslateFormat(Money(after)),
            > 0 => "Effect on tax: {0} more, from {1} to {2}.".TranslateFormat(Money(after - before), Money(before), Money(after)),
            _ => "Effect on tax: {0} less, from {1} to {2}.".TranslateFormat(Money(before - after), Money(before), Money(after))
        };
    }

    #region Steps

    private static IEnumerable<string> Gstr1ASteps(Gstr1AmendmentPlan plan, ScheduledReturn ret)
    {
        yield return "For GSTR-1A, on gst.gov.in open Services › Returns › Returns Dashboard, choose {0} and {1}, and under GSTR-1A choose Prepare Online."
            .TranslateFormat(IndiaFinancialYear.NameOf(ret.PeriodStart), ret.PeriodEnd.ToString("MMMM", CultureInfo.CurrentCulture));
        foreach (var step in ChangeSteps(plan, Gstr1AmendIn.Gstr1A, ret))
            yield return step;
        yield return "Choose Generate Summary, then Proceed to File/Summary, and file GSTR-1A with EVC or DSC. File GSTR-3B after it.".Translate();
        yield return "Click Mark GSTR-1A as filed and paste the ARN.".Translate();
    }

    private static IEnumerable<string> NextGstr1Steps(Gstr1AmendmentPlan plan, ScheduledReturn ret)
    {
        yield return "When you prepare your next GSTR-1 on gst.gov.in, upload Argo Books' file for it first, then enter these on the portal. Argo Books doesn't add them to the file.".Translate();
        foreach (var step in ChangeSteps(plan, Gstr1AmendIn.NextGstr1, ret))
            yield return step;
        yield return "Once that GSTR-1 is filed, click Mark as amended.".Translate();
    }

    private static IEnumerable<string> IffSteps(Gstr1AmendmentPlan plan, ScheduledReturn ret)
    {
        yield return "When you prepare your next IFF or the quarter's GSTR-1 on gst.gov.in, upload Argo Books' file for it first, then enter these on the portal. Argo Books doesn't add them to the file.".Translate();
        foreach (var step in ChangeSteps(plan, Gstr1AmendIn.NextGstr1, ret))
            yield return step;
        yield return "Once that IFF or GSTR-1 is filed, click Mark as amended.".Translate();
    }

    /// <summary>One step per document outside table 7, then one per place of supply and rate that table 7 moves, then the HSN summary.</summary>
    private static IEnumerable<string> ChangeSteps(Gstr1AmendmentPlan plan, Gstr1AmendIn target, ScheduledReturn ret)
    {
        foreach (var change in plan.In(target))
        {
            string from = change.FromTable, to = change.ToTable;
            // The portal finds the record to amend by the number it was filed with.
            string filedNumber = change.Filed?.Number ?? change.Number;
            if (change.Kind == Gstr1ChangeKind.GstinChanged && from == to)
            {
                yield return "In {0}, amend {1} and change its GSTIN from {2} to {3}.".TranslateFormat(AmendTile(change.Filed!), filedNumber,
                    change.Filed!.Gstin ?? "", change.Now!.Gstin ?? "");
                continue;
            }

            if (change.Kind == Gstr1ChangeKind.NumberOrDateChanged)
            {
                yield return "In {0}, amend {1} of {2}: enter {3} of {4} as its revised number and date, and the rest as shown.".TranslateFormat(
                    AmendTile(change.Filed!), filedNumber, ShortDate(change.Filed!.Date ?? change.Date), change.Now!.Number ?? change.Number,
                    ShortDate(change.Now.Date ?? change.Date));
                continue;
            }

            if (from == to && from is not ("7" or "8"))
            {
                yield return "In {0}, amend {1} as shown.".TranslateFormat(AmendTile(change.Filed!), filedNumber);
                continue;
            }

            if (from.Length > 0 && from != "7")
            {
                yield return from == "8"
                    ? NilStep(filedNumber, -change.Filed!.Lines.Sum(l => l.Taxable))
                    : "In {0}, amend {1} to zero taxable value and tax.".TranslateFormat(AmendTile(change.Filed!), filedNumber);
            }

            if (to.Length > 0 && to != "7")
            {
                yield return to == "8"
                    ? NilStep(change.Number, change.Now!.Lines.Sum(l => l.Taxable))
                    : string.IsNullOrWhiteSpace(change.Now!.Gstin)
                        ? "In {0}, add {1} of {2} as shown.".TranslateFormat(AddTile(change.Now), change.Number, ShortDate(change.Date))
                        : "In {0}, add {1} of {2} for {3} as shown.".TranslateFormat(AddTile(change.Now), change.Number, ShortDate(change.Date), change.Now.Gstin!);
            }
        }

        string month = PeriodName(ret);
        foreach (var place in plan.B2cs(target))
        {
            foreach (var line in place.Lines)
            {
                if (!place.WasReported && target == Gstr1AmendIn.Gstr1A)
                {
                    yield return "In {0}, add {1} at {2}: {3}.".TranslateFormat("7", PlaceLabel(place.PlaceOfSupply), Percent(line.Rate),
                        Figures(line.ToTaxable, line.ToTax));
                    continue;
                }

                decimal taxable = line.ToTaxable - line.FromTaxable;
                var tax = line.ToTax - line.FromTax;
                yield return (taxable < 0 || (taxable == 0 && tax.Total < 0)
                        ? "In {0}, choose {1} and {2}, and take {3} off its {4} line, leaving {5} taxable."
                        : "In {0}, choose {1} and {2}, and add {3} to its {4} line, making {5} taxable.")
                    .TranslateFormat("10 - Amended B2C (Others)", month, PlaceLabel(place.PlaceOfSupply), Figures(Math.Abs(taxable), Abs(tax)),
                        Percent(line.Rate), Money(line.ToTaxable));
            }
        }

        // The IFF has no HSN summary; the quarter's GSTR-1 works out its own from the books.
        var hsn = plan.IsIff ? [] : plan.Hsn(target);
        if (hsn.Count > 0)
        {
            var moves = hsn.Select(h => "{0} {1} at {2}: {3}".TranslateFormat(h.ToBusinesses ? "B2B" : "B2C", h.Hsn, Percent(h.Rate), Signed(h.Taxable, h.Tax)));
            yield return "In 12, enter what changed for each HSN code: {0}.".TranslateFormat(string.Join("; ", moves));
        }
    }

    private static string NilStep(string number, decimal by) =>
        "In 8, change the nil-rated, exempt and non-GST sales by {0} for {1}.".TranslateFormat(SignedMoney(by), number);

    /// <summary>The portal's tile for amending a document filed in a table, such as 9A - Amended B2B Invoice.</summary>
    private static string AmendTile(GstFiledFacts facts) => facts.Table switch
    {
        "4A" or "4B" or "6B" => "9A - Amended B2B Invoice",
        "5" => "9A - Amended B2C (Large) Invoice",
        "6A" => "9A - Amended Exports Invoices",
        "9B" when string.IsNullOrWhiteSpace(facts.Gstin) => "9C - Amended Credit/ Debit Notes (Unregistered)",
        "9B" => "9C - Amended Credit/ Debit Notes (Registered)",
        "7" => "10 - Amended B2C (Others)",
        var table => table
    };

    /// <summary>The table a document is added to, with the portal's registered or unregistered tile for a note.</summary>
    private static string AddTile(GstFiledFacts facts) => facts.Table switch
    {
        "9B" when string.IsNullOrWhiteSpace(facts.Gstin) => "9B (unregistered)",
        "9B" => "9B (registered)",
        var table => table
    };

    #endregion

    #region Filing

    [RelayCommand]
    private void MarkGstr1AFiled()
    {
        if (_plan is not { State: Gstr1AState.Open } plan || _data() is not { } data || plan.In(Gstr1AmendIn.Gstr1A).Count == 0)
            return;

        IsOpen = false;
        string period = GstReturnsPageViewModel.PeriodText(plan.Entry.Return);
        _openFiling(new GstAmendmentFiling(
            "File {0}".TranslateFormat($"GSTR-1A {period}"),
            "Changes to the GSTR-1 filed on {0}".TranslateFormat(LongDate(plan.Filed.FiledOn)),
            "Mark as filed".Translate(),
            "Argo Books keeps a copy of the figures as amended, so later changes to these records show on the GST Returns page.".Translate(),
            plan.OpensOn,
            details => Record(data, plan, Gstr1AmendIn.Gstr1A, details)));
    }

    [RelayCommand]
    private void MarkAmended()
    {
        if (_plan is not { } plan || _data() is not { } data || plan.In(Gstr1AmendIn.NextGstr1).Count == 0)
            return;

        IsOpen = false;
        string period = GstReturnsPageViewModel.PeriodText(plan.Entry.Return);
        _openFiling(new GstAmendmentFiling(
            (plan.IsIff ? "Amendments to IFF {0}" : "Amendments to GSTR-1 {0}").TranslateFormat(period),
            (plan.IsIff ? "When the IFF or GSTR-1 with these amendments was filed, and its ARN" : "When the GSTR-1 with these amendments was filed, and its ARN").Translate(),
            "Mark as amended".Translate(),
            "Argo Books keeps a copy of the figures as amended, so later changes to these records show on the GST Returns page.".Translate(),
            plan.Filed.FiledOn.Date,
            details => Record(data, plan, Gstr1AmendIn.NextGstr1, details)));
    }

    /// <summary>Keeps the copy of what the portal now holds, with undo, so the changes it takes stop counting on the GST Returns page.</summary>
    public static void Record(CompanyData data, Gstr1AmendmentPlan plan, Gstr1AmendIn target, GstFilingDetails details)
    {
        var copy = Gstr1Amendments.Record(data, plan, target, details);
        string period = GstReturnsPageViewModel.PeriodText(plan.Entry.Return);
        string action = target == Gstr1AmendIn.Gstr1A
            ? "Mark {0} as filed".TranslateFormat($"GSTR-1A {period}")
            : "Mark {0} as amended".TranslateFormat($"{(plan.IsIff ? "IFF" : "GSTR-1")} {period}");

        void Add()
        {
            GstFilings.Add(data, copy, null);
            Changed(data);
        }
        void Take()
        {
            GstFilings.Remove(data, copy, null);
            Changed(data);
        }

        Add();
        HistoryFields.NoteAdded(HistoryFields.GstReturn, copy);
        App.UndoRedoManager.RecordAction(new DelegateAction(action, Take, Add));
        App.CompanyManager?.MarkAsChanged();
    }

    private static void Changed(CompanyData data)
    {
        data.MarkAsModified();
        GstReturnsPageViewModel.RaiseFilingsChanged();
    }

    #endregion

    #region PDF

    [RelayCommand]
    private async Task DownloadPdfAsync()
    {
        if (_plan is not { } plan || _data() is not { } data)
            return;

        var ret = plan.Entry.Return;
        string gstin = GstinText(plan.Entry.Registration.Number);
        string name = $"{(plan.IsIff ? "IFF" : "GSTR1")}_changes_{gstin}_{ret.PeriodEnd.ToString("MMyyyy", CultureInfo.InvariantCulture)}.pdf";
        var print = Print(data.Settings.Company.Name, plan);
        try
        {
            var path = await _pickFile(new Gstr1SaveRequest("Save the changes".Translate(), name, "pdf", "PDF"));
            if (path == null)
                return;
            byte[] bytes = await Task.Run(() => SalesTaxFormPdfRenderer.Render(print));
            await File.WriteAllBytesAsync(path, bytes);
            MessageIsError = false;
            Message = "Saved {0}.".TranslateFormat(Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "India.Gstr1Changes.pdf");
            MessageIsError = true;
            Message = "The file couldn't be saved. Try another folder.".Translate();
        }
    }

    private SalesTaxFormPrint Print(string company, Gstr1AmendmentPlan plan)
    {
        var lines = Rows.Zip(plan.Changes).Select(pair => new SalesTaxFormPrintLine(pair.First.Table, $"{pair.First.Change} · {pair.First.Document}",
            pair.Second.Now is { } now ? Amount(HeadsOf(now).Total) : "",
            "As filed: {0} · Now: {1}".TranslateFormat(pair.First.AsFiled.Replace("\n", ", "), pair.First.Now.Replace("\n", ", ")), false, [])).ToList();
        var notes = new List<string> { Effect };
        if (HasSteps)
        {
            notes.Add(StepsTitle);
            notes.AddRange(Steps.Select(s => $"{s.Number}. {s.Text}"));
        }

        if (HasNextSteps)
        {
            notes.Add(NextStepsTitle);
            notes.AddRange(NextSteps.Select(s => $"{s.Number}. {s.Text}"));
        }

        if (HasWarning)
            notes.Add(Warning);
        return new SalesTaxFormPrint(Title, Intro, company, [new SalesTaxFormPrintSection("Changes".Translate(), lines)],
            "Tax on your {0} sales".TranslateFormat(MonthsName(plan.Entry.Return)), Money(plan.TaxNow), notes,
            "Prepared from your books in Argo Books. Argo Books doesn't send this return.".Translate());
    }

    private static string GstinText(string? number) => string.IsNullOrWhiteSpace(number) ? "GSTIN" : number.Trim().ToUpperInvariant();

    #endregion

    #region Text

    private static GstHeads HeadsOf(GstFiledFacts facts) =>
        new(facts.Lines.Sum(l => l.Igst), facts.Lines.Sum(l => l.Cgst), facts.Lines.Sum(l => l.Sgst));

    private static IEnumerable<string> HeadParts(GstHeads heads, Func<decimal, string> format)
    {
        if (heads.Igst != 0) yield return $"IGST {format(heads.Igst)}";
        if (heads.Cgst != 0) yield return $"CGST {format(heads.Cgst)}";
        if (heads.Sgst != 0) yield return $"SGST {format(heads.Sgst)}";
    }

    private static string HeadsText(GstHeads heads, Func<decimal, string> format) => string.Join(", ", HeadParts(heads, format));

    /// <summary>A value and its tax in a step, such as ₹16,000.00 taxable, CGST ₹1,440.00, SGST ₹1,440.00.</summary>
    private static string Figures(decimal taxable, GstHeads tax)
    {
        string value = "{0} taxable".TranslateFormat(Money(taxable));
        return tax.Total == 0 ? value : $"{value}, {HeadsText(tax, Money)}";
    }

    private static string Signed(decimal taxable, GstHeads tax)
    {
        string value = "{0} taxable".TranslateFormat(SignedMoney(taxable));
        return tax.Total == 0 ? value : $"{value}, {HeadsText(tax, SignedMoney)}";
    }

    private static GstHeads Abs(GstHeads heads) => new(Math.Abs(heads.Igst), Math.Abs(heads.Cgst), Math.Abs(heads.Sgst));

    private static string SignedMoney(decimal amount) => (amount < 0 ? "−" : "+") + Money(Math.Abs(amount));

    private static string Rates(GstFiledFacts facts) =>
        string.Join(", ", facts.Lines.Where(l => l.Rate != 0).Select(l => l.Rate).Distinct().OrderByDescending(r => r).Select(Percent));

    private static string StateName(string code) => GstStates.ByCode(code)?.Name ?? code;

    private static string PlaceLabel(string code) => GstStates.ByCode(code)?.PlaceOfSupply ?? code;

    private static string LongDate(DateTime date) => date.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);

    private static string ShortDate(DateTime? date) => date is { } day ? DateFormatService.Format(day) : "";

    private static string NumberAndDate(string? number, DateTime? date) =>
        string.Join(" · ", new[] { number ?? "", ShortDate(date) }.Where(s => s.Length > 0));

    private static string Money(decimal amount) => CurrencyInfo.FormatAmount(amount, "INR");

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, "INR");

    private static string Percent(decimal rate) => rate.ToString("0.##", CultureInfo.CurrentCulture) + "%";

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

    #endregion
}
