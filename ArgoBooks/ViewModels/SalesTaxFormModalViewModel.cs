using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Singapore;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the window that lays a sales tax period out on the government's own return, line by line, so each amount can be copied across.
/// </summary>
public partial class SalesTaxFormModalViewModel : ViewModelBase
{
    private readonly SalesTaxRulesService _rules;
    private SalesTaxForm? _form;
    private CompanyData? _data;
    private TaxRegistration? _registration;
    private SalesTaxPeriods.Period? _period;
    private string? _fileButton;
    private SalesTaxFiling? _filing;
    private SingaporeFiledCheck? _check;

    public SalesTaxFormModalViewModel() : this(null)
    {
    }

    public SalesTaxFormModalViewModel(SalesTaxRulesService? rules)
    {
        _rules = rules ?? SalesTaxRulesService.Shared;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _resultLabel = string.Empty;

    [ObservableProperty]
    private string _resultAmount = string.Empty;

    [ObservableProperty]
    private bool _isRefund;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>True on a BAS, which an owner reports by Simpler BAS or by full reporting.</summary>
    [ObservableProperty]
    private bool _showsReportingChoice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSimplerBas))]
    private bool _isFullReporting;

    public bool IsSimplerBas
    {
        get => !IsFullReporting;
        set => IsFullReporting = !value;
    }

    /// <summary>When the return is due and how it is paid, shown above the boxes of a return that is still to file.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDue))]
    private string _dueTitle = string.Empty;

    [ObservableProperty]
    private string _dueDetail = string.Empty;

    public bool HasDue => !string.IsNullOrEmpty(DueTitle);

    /// <summary>What InvoiceNow has sent to IRAS for the period, for a Singapore business that uses it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInvoiceNow))]
    private string _invoiceNowText = string.Empty;

    public bool HasInvoiceNow => !string.IsNullOrEmpty(InvoiceNowText);

    /// <summary>True when the window shows a GST F7, which corrects a filed GST F5 with a total for every box.</summary>
    [ObservableProperty]
    private bool _isCorrection;

    [ObservableProperty]
    private string _correctionText = string.Empty;

    /// <summary>The GST F7's description of errors, drafted from the records entered after the return was filed.</summary>
    [ObservableProperty]
    private string _errorDescription = string.Empty;

    /// <summary>What records a filed GST F7, set by the Sales Tax modals that own this window.</summary>
    internal Action<SalesTaxFiling, SingaporeFiledCheck>? CorrectionRecorder { get; set; }

    public ObservableCollection<SalesTaxFormSectionViewModel> Sections { get; } = [];

    public ObservableCollection<string> Notes { get; } = [];

    /// <summary>True on a return that prints the value beside the tax, such as Pakistan's STR-7.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardWidth))]
    private bool _showsValues;

    /// <summary>Wider for a return with a value column, so the government's long row labels still fit beside both amounts.</summary>
    public double CardWidth => ShowsValues ? 880 : 720;

    /// <summary>The days the return's parts are due, for a return that has more than one.</summary>
    public ObservableCollection<SalesTaxFormDate> DueDates { get; } = [];

    [ObservableProperty]
    private bool _showsDueDates;

    /// <summary>True on an STR-7, whose sales come from the invoices FBR loads into Annex-C.</summary>
    [ObservableProperty]
    private bool _showsAnnexC;

    /// <summary>Whether the app has the government's return for a registration, which is when its periods show "See the form".</summary>
    public static bool HasForm(TaxRegistration registration) => SalesTaxForms.KindFor(registration) != null;

    /// <summary>Opens the window on a period of a registration, laid out from the books as they are now; <paramref name="fileButton"/> names the period's button that files it, or is null when it has none.</summary>
    public void Open(CompanyData data, TaxRegistration registration, SalesTaxPeriods.Period period, string? fileButton, SalesTaxFiling? filing = null)
    {
        if (SalesTaxForms.For(data, registration, period, _rules) is not { } form)
            return;

        _data = data;
        _registration = registration;
        _period = period;
        _fileButton = fileButton;
        _filing = filing;
        ShowsReportingChoice = form.Kind == SalesTaxFormKind.AustraliaBas;
        IsFullReporting = form.FullReporting;
        Show(form, period);
        StatusMessage = string.Empty;
        IsOpen = true;
    }

    /// <summary>Remembers how the business reports to the ATO on its registration, and lays the period out again that way.</summary>
    partial void OnIsFullReportingChanged(bool value)
    {
        if (_data == null || _registration == null || _period == null || _registration.FullReporting == value)
            return;

        _registration.FullReporting = value;
        App.CompanyManager?.MarkChangedWithoutUndo();
        if (SalesTaxForms.For(_data, _registration, _period, _rules) is { } form)
            Show(form, _period);
    }

    private void Show(SalesTaxForm form, SalesTaxPeriods.Period period)
    {
        _form = form;
        _check = form.Kind == SalesTaxFormKind.SingaporeGstF5 && _filing is { } filed && _data != null && _registration != null
            ? SingaporeReturns.Plan(_data, _registration, _rules).For(filed)
            : null;
        SingaporeCorrection? correction = _check?.Correction;
        IsCorrection = correction is { NeedsF7: true };
        Title = $"{(IsCorrection ? "GST F7".Translate() : ReturnName(form))} · {PeriodText(period)}";
        Subtitle = IsCorrection
            ? "Corrected totals in {0} for every box, from your books as they are now.".TranslateFormat(form.Currency)
            : "Amounts in {0}, from your books as they are now.".TranslateFormat(form.Currency);

        ShowsValues = form.Sections.SelectMany(s => s.Lines).Any(l => l.Value != null);
        Sections.Clear();
        foreach (SalesTaxFormSection section in form.Sections)
        {
            Sections.Add(new SalesTaxFormSectionViewModel(section.Title,
                section.Lines.Select(line => new SalesTaxFormLineViewModel(line, Shown(line, form.Currency),
                    SourceRows(line, form.Currency), CopyAsync)
                {
                    FiledText = IsCorrection ? FiledText(line, form) : string.Empty,
                    ShowsValue = ShowsValues,
                    Value = line.Value is { } value ? Money(value, form.Currency, false) : string.Empty
                }).ToList()));
        }

        ShowSingapore(form, period, correction);

        DueDates.Clear();
        ShowsAnnexC = form.Kind == SalesTaxFormKind.PakistanStr7;
        if (ShowsAnnexC)
        {
            var (annexC, pay, file) = Core.Services.Pakistan.FbrDigitalInvoicing.ReturnDates(period.Start);
            DueDates.Add(new SalesTaxFormDate("Submit Annex-C".Translate(), Day(annexC)));
            DueDates.Add(new SalesTaxFormDate("Pay by CPR, head B02341".Translate(), Day(pay)));
            DueDates.Add(new SalesTaxFormDate("File the return".Translate(), Day(file)));
        }
        ShowsDueDates = DueDates.Count > 0;

        IsRefund = form.Result < 0;
        ResultLabel = form.Result switch
        {
            _ when IsCorrection => "Net GST after the correction".Translate(),
            > 0 => "You owe".Translate(),
            < 0 => "Refund due".Translate(),
            _ => "Nothing to pay".Translate()
        };
        ResultAmount = Money(Math.Abs(form.Result), form.Currency, form.Sections.SelectMany(s => s.Lines).Where(l => l.Answer == null).All(l => l.WholeDollars));

        Notes.Clear();
        string agency = SalesTaxRegistrations.RulesOf(_registration!, _rules)?.Agency(_registration!.AgencyId)?.Name ?? _registration!.AgencyId;
        if (IsCorrection)
            Notes.Add("File the GST F7 in myTax Portal under File/ Edit/ View GST Return, with each box above and the description of errors. IRAS then refunds or collects the difference from the return you filed. Then click Record GST F7 as filed.".Translate());
        foreach (string note in CarriedNotes())
        {
            Notes.Add(note);
        }
        foreach (string note in NotesFor(form, agency, _fileButton))
        {
            Notes.Add(note);
        }
        // https://www.iras.gov.sg/taxes/goods-services-tax-(gst)/filing-gst/completing-gst-returns
        if (form.Kind == SalesTaxFormKind.SingaporeGstF5 && period.Start >= ReviewerFrom)
            Notes.Add("At the end of the return, myTax Portal asks whether an accredited SCTP member reviewed it. Answer Yes with their name and membership number, such as ATA1234, or No.".Translate());
    }

    /// <summary>The first period start whose GST return asks for the particulars of its reviewer.</summary>
    private static readonly DateTime ReviewerFrom = new(2027, 1, 1);

    private static string Shown(SalesTaxFormLine line, string currency) => line.Answer switch
    {
        null => Money(line.Amount, currency, line.WholeDollars),
        var answer when line.Amount != 0 => $"{answer} · {Money(line.Amount, currency, line.WholeDollars)}",
        var answer => answer
    };

    /// <summary>What the filed GST F5 put in a box the correction changes, such as "Filed as S$4,210.40".</summary>
    private string FiledText(SalesTaxFormLine line, SalesTaxForm form)
    {
        if ((_filing?.CorrectedBoxes ?? _filing?.Boxes) is not { } boxes || !boxes.TryGetValue(line.Number, out decimal filed))
            return string.Empty;

        decimal now = line.Number == "8" ? form.Result : line.Amount;
        if (filed == now)
            return string.Empty;

        decimal shown = line.Number == "8" ? Math.Abs(filed) : filed;
        return "Filed as {0}".TranslateFormat(Money(shown, form.Currency, line.WholeDollars));
    }

    /// <summary>The due date and GIRO day of a Singapore return still to file, what InvoiceNow sent IRAS for the period, and a GST F7's error description.</summary>
    private void ShowSingapore(SalesTaxForm form, SalesTaxPeriods.Period period, SingaporeCorrection? correction)
    {
        DueTitle = DueDetail = InvoiceNowText = CorrectionText = ErrorDescription = string.Empty;
        if (form.Kind != SalesTaxFormKind.SingaporeGstF5 || _data == null)
            return;

        if (_filing == null && period.DueDate is { } due)
        {
            DueTitle = "Due {0}".TranslateFormat(Services.DateFormatService.Format(due));
            string giro = "File this return and pay in myTax Portal by then. If you pay by GIRO, IRAS deducts the payment on {0}."
                .TranslateFormat(Services.DateFormatService.Format(SgGstDueDates.GiroDeductionOn(due)));
            DueDetail = _data.Settings.Notifications.DueDateReminders
                ? giro + " " + "Argo Books reminds you on {0}.".TranslateFormat(Services.DateFormatService.Format(due.AddDays(-DueDatesService.ReminderDays)))
                : giro;
        }

        InvoiceNowText = IrasDataSummary.For(_data, period) is { } summary ? IrasDataText(summary) : string.Empty;

        if (correction is not { NeedsF7: true } || _filing is not { } filing)
            return;

        string error = Money(Math.Abs(correction.NetError), form.Currency, wholeDollars: false);
        string why = correction.Reason switch
        {
            SingaporeF7Reason.NetOverLimit =>
                "That is more than S$3,000, so IRAS asks for a GST F7 rather than a fix in your next return.".Translate(),
            SingaporeF7Reason.PeriodsTogetherOverLimit =>
                "With the other returns your next GST F5 would correct, that is more than S$3,000, so IRAS asks for a GST F7 rather than a fix in your next return.".Translate(),
            SingaporeF7Reason.PreRegistrationClaim =>
                "The GST claimed from before you registered has changed, and IRAS asks for a GST F7 for that.".Translate(),
            _ => "The other boxes moved by more than 5% of Box 4, so IRAS asks for a GST F7 rather than a fix in your next return.".Translate()
        };
        CorrectionText = correction.NetError == 0
            ? why + " " + "The GST F7 replaces the return you filed, so every box holds the corrected total.".Translate()
            : (correction.NetError < 0
                  ? "Your books now claim {0} more GST for this period than the GST F5 you filed."
                  : "Your books now owe {0} more GST for this period than the GST F5 you filed.").TranslateFormat(error)
              + " " + why + " " + "The GST F7 replaces the return you filed, so every box holds the corrected total.".Translate();
        ErrorDescription = SingaporeErrorDescription.Draft(_data, filing, period);
    }

    /// <summary>A filed GST F5 whose error goes into a later return, which the window names in a note rather than offering a GST F7.</summary>
    private IEnumerable<string> CarriedNotes()
    {
        if (_check is not { IsCarried: true, Into: { } into } check || _form is not { } form)
            yield break;

        string error = Money(Math.Abs(check.Correction.NetError), form.Currency, wholeDollars: false);
        yield return check.Correction.NetError switch
        {
            > 0 => "Your books now owe {0} more GST for this period than the GST F5 you filed. It is small enough to go in your GST F5 for {1}, which already includes it.".TranslateFormat(error, PeriodText(into)),
            < 0 => "Your books now claim {0} more GST for this period than the GST F5 you filed. It is small enough to come off your GST F5 for {1}, which already includes it.".TranslateFormat(error, PeriodText(into)),
            _ => "Your books now change this return's boxes. The change is small enough to go in your GST F5 for {0}, which already includes it.".TranslateFormat(PeriodText(into))
        };
    }

    /// <summary>Records that the GST F7 shown has been filed in myTax Portal, so the period counts as corrected.</summary>
    [RelayCommand]
    private void RecordCorrection()
    {
        if (!IsCorrection || _filing is not { } filing || _check is not { } check || _registration == null || _period == null || _data == null)
            return;

        if (CorrectionRecorder is { } record)
            record(filing, check);
        else
            App.SalesTaxModalsViewModel?.RecordCorrection(filing, check);
        if (SalesTaxForms.For(_data, _registration, _period, _rules) is { } form)
            Show(form, _period);
        StatusMessage = "Recorded the GST F7 as filed.".Translate();
    }

    /// <summary>What InvoiceNow passed to IRAS for the period, in a sentence.</summary>
    internal static string IrasDataText(IrasDataSummary summary)
    {
        var parts = new List<string>();
        if (summary.InvoicesSent > 0)
            parts.Add("{0} invoices sent over InvoiceNow".TranslateFormat(summary.InvoicesSent));
        if (summary.SalesDays > 0)
            parts.Add("{0} days of till sales".TranslateFormat(summary.SalesDays));
        if (summary.OtherSales > 0)
            parts.Add("{0} other sales".TranslateFormat(summary.OtherSales));
        if (summary.PurchasesOnNetwork + summary.PurchasesOffNetwork > 0)
            parts.Add("{0} purchases".TranslateFormat(summary.PurchasesOnNetwork + summary.PurchasesOffNetwork));

        string sent = parts.Count == 0
            ? "Nothing has gone to IRAS for this period yet.".Translate()
            : "InvoiceNow has passed IRAS the data for {0}.".TranslateFormat(JoinList(parts));
        string state = summary switch
        {
            { Rejected: > 0 } => "IRAS turned {0} away. Open E-invoicing in Settings to see why.".TranslateFormat(summary.Rejected),
            { Waiting: 1 } => "1 is still on its way.".Translate(),
            { Waiting: > 0 } => "{0} are still on their way.".TranslateFormat(summary.Waiting),
            { Total: > 0 } => "IRAS has received all of it.".Translate(),
            _ => string.Empty
        };
        return string.IsNullOrEmpty(state) ? sent : sent + " " + state;
    }

    private static string JoinList(IReadOnlyList<string> parts) => parts.Count switch
    {
        1 => parts[0],
        _ => "{0} and {1}".TranslateFormat(string.Join(", ", parts.Take(parts.Count - 1)), parts[^1])
    };

    [RelayCommand]
    private async Task CopyErrorDescriptionAsync()
    {
        if (await App.CopyToClipboardAsync(ErrorDescription))
            StatusMessage = "Copied the description of errors.".Translate();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void SeeAnnexC()
    {
        if (_data != null && _period != null)
            App.SalesTaxModalsViewModel?.AnnexCModal.Open(_data, _period.Start, _period.End);
    }

    private static string Day(DateTime date) => date.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);

    private async Task CopyAsync(SalesTaxFormLineViewModel line)
    {
        if (await App.CopyToClipboardAsync(line.CopyText))
            StatusMessage = "Copied line {0}.".TranslateFormat(line.Number);
    }

    [RelayCommand]
    private async Task DownloadPdfAsync()
    {
        if (_form is not { } form || App.CompanyManager?.CompanyData is not { } data)
            return;

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;

        try
        {
            IStorageFile? file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the return".Translate(),
                SuggestedFileName = FileName(Title),
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });

            if (file == null)
                return;

            SalesTaxFormPrint print = Print(data.Settings.Company.Name, form);
            byte[] bytes = await Task.Run(() => SalesTaxFormPdfRenderer.Render(print));
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);
            StatusMessage = "Saved {0}.".TranslateFormat(file.Name);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "SalesTax.FormPdf");
            StatusMessage = "Could not save the PDF: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    private SalesTaxFormPrint Print(string company, SalesTaxForm form) => new(
        Title,
        Subtitle,
        company,
        Sections.Select(s => new SalesTaxFormPrintSection(s.Title, s.Lines.Select(l => new SalesTaxFormPrintLine(
            l.Number, l.Label, l.Amount, l.Formula, l.IsTotal,
            l.Sources.Select(source => new SalesTaxFormPrintSource(source.Name, source.Amount) { Columns = ShowsValues ? ["", source.Amount] : [] }).ToList())
        {
            Columns = ShowsValues ? [l.Value, l.Amount] : []
        }).ToList())
        {
            Headings = ShowsValues ? ["Value".Translate(), "Sales tax".Translate()] : []
        }).ToList(),
        ResultLabel,
        ResultAmount,
        [..DueDates.Select(d => "{0}: {1}".TranslateFormat(d.Label, d.Date)), ..CorrectionNotes(), ..Notes.Where(n => n != Footer)],
        Footer)
    {
        // The F5's fourteen boxes fit on one page only with the sections set closer together.
        SectionSpacing = form.Kind == SalesTaxFormKind.SingaporeGstF5 ? 10 : 14
    };

    private IEnumerable<string> CorrectionNotes()
    {
        if (!IsCorrection)
            yield break;

        yield return CorrectionText;
        if (!string.IsNullOrWhiteSpace(ErrorDescription))
            yield return "Description of errors: {0}".TranslateFormat(ErrorDescription);
    }

    private static string Footer => "Prepared from your books in Argo Books. Argo Books doesn't send this return.".Translate();

    private static string FileName(string title)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string name = new(title.Replace('·', '-').Select(c => invalid.Contains(c) ? '-' : c).ToArray());
        return name.Trim() + ".pdf";
    }

    private static string ReturnName(SalesTaxForm form) => form.Kind switch
    {
        SalesTaxFormKind.CanadaGstHst => "GST/HST return".Translate(),
        SalesTaxFormKind.QuebecGstHstQst when form.QstOnly => "QST return".Translate(),
        SalesTaxFormKind.QuebecGstHstQst => "GST/HST and QST return".Translate(),
        SalesTaxFormKind.AustraliaBas => "Business activity statement".Translate(),
        SalesTaxFormKind.SingaporeGstF5 => "GST F5".Translate(),
        SalesTaxFormKind.PakistanStr7 => "Sales tax return (STR-7)".Translate(),
        _ => "GST return".Translate()
    };

    /// <summary>The months a period covers, such as "July to September 2026".</summary>
    internal static string PeriodText(SalesTaxPeriods.Period period)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        if (period.Start.Year == period.End.Year && period.Start.Month == period.End.Month)
            return period.Start.ToString("MMMM yyyy", culture);

        return period.Start.Year == period.End.Year
            ? "{0} to {1}".TranslateFormat(period.Start.ToString("MMMM", culture), period.End.ToString("MMMM yyyy", culture))
            : "{0} to {1}".TranslateFormat(period.Start.ToString("MMMM yyyy", culture), period.End.ToString("MMMM yyyy", culture));
    }

    private static string Money(decimal amount, string currency, bool wholeDollars)
    {
        CurrencyInfo info = CurrencyInfo.GetByCode(currency);
        return MoneyFormat.Format(amount, info.Symbol, wholeDollars ? 0 : info.DecimalPlaces);
    }

    private static IReadOnlyList<SalesTaxFormSourceRow> SourceRows(SalesTaxFormLine line, string currency) =>
        line.Sources.Select(s => new SalesTaxFormSourceRow(SourceName(s), CurrencyInfo.FormatAmount(s.Amount, currency))).ToList();

    private static string SourceName(SalesTaxFormSource source)
    {
        bool named = !string.IsNullOrEmpty(source.Name);
        return source.Kind switch
        {
            SalesTaxFormSourceKind.Sales => named ? "Sales with {0}".TranslateFormat(source.Name) : "Sales without a tax code".Translate(),
            SalesTaxFormSourceKind.Refunds => named ? "Refunds on sales with {0}".TranslateFormat(source.Name) : "Refunds".Translate(),
            SalesTaxFormSourceKind.BadDebts => "Unpaid invoices written off".Translate(),
            SalesTaxFormSourceKind.Purchases or SalesTaxFormSourceKind.ReverseChargeClaimed => named ? "Purchases with {0}".TranslateFormat(source.Name) : "Purchases without a tax code".Translate(),
            SalesTaxFormSourceKind.NotClaimable => "The part you can't claim back on purchases with {0}".TranslateFormat(source.Name),
            SalesTaxFormSourceKind.ReverseCharge => "Tax you charge yourself on purchases with {0}".TranslateFormat(source.Name),
            SalesTaxFormSourceKind.WithoutCode => "Tax without a tax code".Translate(),
            SalesTaxFormSourceKind.QuickMethodAmount => "Quick Method rate on your sales".Translate(),
            SalesTaxFormSourceKind.QuickMethodCredit => "Quick Method 1% credit".Translate(),
            SalesTaxFormSourceKind.Rounding => "Rounding difference".Translate(),
            SalesTaxFormSourceKind.EarlierRefunds => named ? "Refunds on earlier sales with {0}".TranslateFormat(source.Name) : "Refunds on earlier sales".Translate(),
            SalesTaxFormSourceKind.Correction => SalesTaxForms.CorrectedPeriod(source.Name) is { } corrected
                ? "Correction to the GST F5 for {0}".TranslateFormat(PeriodText(corrected))
                : "Correction to an earlier GST F5".Translate(),
            SalesTaxFormSourceKind.CorrectedLater => "Already put right in a later GST F5".Translate(),
            _ => "Quick Method credit on sales with GST only".Translate()
        };
    }

    private static IEnumerable<string> NotesFor(SalesTaxForm form, string agency, string? fileButton)
    {
        yield return fileButton != null
            ? "Argo Books doesn't send this return. Copy each amount into your return on the {0} website, then click {1} on the Sales Tax page."
                .TranslateFormat(agency, fileButton)
            : Footer;

        if (form.Pending)
            yield return "Some amounts wait for an exchange rate, so what this period owes may change.".Translate();

        List<SalesTaxFormLine> lines = form.Sections.SelectMany(s => s.Lines).ToList();
        bool earlierRefunds = lines.SelectMany(l => l.Sources).Any(s => s.Kind == SalesTaxFormSourceKind.EarlierRefunds);
        switch (form.Kind)
        {
            case SalesTaxFormKind.QuebecGstHstQst:
                yield return "Check the QST line names against Revenu Québec's return before you copy them.".Translate();
                break;
            case SalesTaxFormKind.AustraliaBas when form.FullReporting:
                yield return "Only G1, G2, G3, G10, G11, 1A and 1B go on your BAS. The other labels are the ATO's GST calculation worksheet, which you keep with your records.".Translate();
                if (earlierRefunds || lines.SelectMany(l => l.Sources).Any(s => s.Kind == SalesTaxFormSourceKind.BadDebts))
                    yield return "Refunds on sales from earlier periods and unpaid invoices written off are adjustments, so they go in G18.".Translate();
                if (lines.Any(l => l.Number == "G4" && l.Amount != 0))
                    yield return "Your books don't show which purchases you use to make input-taxed sales. Put them in G13 yourself.".Translate();
                yield return "PAYG amounts on the same statement aren't covered here.".Translate();
                break;
            case SalesTaxFormKind.AustraliaBas:
                yield return "If you use full reporting, choose Full reporting above to see G2, G3, G10, G11 and the ATO's calculation worksheet.".Translate();
                if (earlierRefunds)
                    yield return "Refunds on sales from earlier periods are adjustments, so their GST is added to 1B instead of being taken off G1 and 1A.".Translate();
                yield return "PAYG amounts on the same statement aren't covered here.".Translate();
                break;
            case SalesTaxFormKind.PakistanStr7:
                yield return "Rows 9, 15, 16 and 23a come from the invoices FBR loads into your Annex-C; see Annex-C to check them line by line before you submit it.".Translate();
                yield return "Row 25 is the least of row 8 less capital goods, 90% of row 15, and row 17, as section 8B(1) allows. Capital goods are added back when the first is the smallest.".Translate();
                yield return "Further tax on sales to unregistered buyers can't be set off against input tax, so row 23a adds straight to row 32.".Translate();
                break;
            case SalesTaxFormKind.SingaporeGstF5:
                yield return "Boxes 6 and 7 are in dollars and cents. Every other box is in whole dollars, as myTax Portal asks.".Translate();
                yield return "Purchases whose GST you can't claim, such as motor car costs, and purchases from suppliers not registered for GST stay out of Boxes 5 and 7.".Translate();
                if (form.Result != 0 && Math.Abs(form.Result) < 5m)
                    yield return "Net GST under S$5 is neither paid nor refunded, and it doesn't carry to the next return.".Translate();
                break;
            case SalesTaxFormKind.NewZealandGst:
                yield return "Boxes 9 and 13 hold tax on imported services, the part of entertainment you can't claim, and unpaid invoices written off. They also hold any rounding difference, so box 15 matches the Sales Tax page. When refunds or supplier credits are larger than the period's sales or purchases, their GST goes in these boxes too, because no box can show less than zero. Add any other adjustments yourself.".Translate();
                if (earlierRefunds)
                    yield return "Refunds on sales from earlier periods go in box 11, as Inland Revenue asks, instead of being taken off box 5.".Translate();
                break;
        }
    }
}

/// <summary>A day one part of the return is due, such as Annex-C by the 10th.</summary>
public sealed record SalesTaxFormDate(string Label, string Date);

/// <summary>A part of the return under the government's heading.</summary>
public sealed class SalesTaxFormSectionViewModel(string title, IReadOnlyList<SalesTaxFormLineViewModel> lines)
{
    public string Title { get; } = title;

    public bool HasTitle => !string.IsNullOrEmpty(Title);

    public IReadOnlyList<SalesTaxFormLineViewModel> Lines { get; } = lines;
}

/// <summary>One amount behind a line, named in the user's language.</summary>
public sealed record SalesTaxFormSourceRow(string Name, string Amount);

/// <summary>One line of the return, which opens to show what makes it up.</summary>
public partial class SalesTaxFormLineViewModel : ObservableObject
{
    private readonly Func<SalesTaxFormLineViewModel, Task> _copy;

    public SalesTaxFormLineViewModel(SalesTaxFormLine line, string amount, IReadOnlyList<SalesTaxFormSourceRow> sources, Func<SalesTaxFormLineViewModel, Task> copy)
    {
        _copy = copy;
        Number = line.Number;
        Label = line.Label;
        Answer = line.Answer;
        IsTotal = line.IsTotal;
        Formula = line.Formula is { } formula ? "= " + formula : string.Empty;
        Sources = sources;
        Amount = amount;
        CopyText = line.Amount.ToString(line.WholeDollars ? "0" : "0.00", CultureInfo.InvariantCulture);
    }

    public string Number { get; }

    public string Label { get; }

    /// <summary>The box to tick on a question line, shown in place of an amount.</summary>
    public string? Answer { get; }

    public bool HasAnswer => Answer != null;

    public bool HasAmount => Answer == null;

    public bool IsTotal { get; }

    public string Formula { get; }

    public bool HasFormula => !string.IsNullOrEmpty(Formula);

    public string Amount { get; }

    /// <summary>The value the tax is on, for a return that prints it beside the tax; empty on a line without one.</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>True on every line of a return with a value column, so the columns line up.</summary>
    public bool ShowsValue { get; init; }

    /// <summary>On a correction, what the filed return put in the box when the corrected total differs.</summary>
    public string FiledText { get; init; } = string.Empty;

    public bool HasFiledText => !string.IsNullOrEmpty(FiledText);

    /// <summary>The amount as the government's site takes it: digits with a dot for cents and no currency sign.</summary>
    public string CopyText { get; }

    public IReadOnlyList<SalesTaxFormSourceRow> Sources { get; }

    public bool HasSources => Sources.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsOpen), nameof(ShowsClosed))]
    private bool _isExpanded;

    public bool ShowsOpen => HasSources && IsExpanded;

    public bool ShowsClosed => HasSources && !IsExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = HasSources && !IsExpanded;

    [RelayCommand]
    private Task Copy() => _copy(this);
}
