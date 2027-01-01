using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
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
    public void Open(CompanyData data, TaxRegistration registration, SalesTaxPeriods.Period period, string? fileButton)
    {
        if (SalesTaxForms.For(data, registration, period, _rules) is not { } form)
            return;

        _data = data;
        _registration = registration;
        _period = period;
        _fileButton = fileButton;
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
        Title = $"{ReturnName(form)} · {PeriodText(period)}";
        Subtitle = "Amounts in {0}, from your books as they are now.".TranslateFormat(form.Currency);

        ShowsValues = form.Sections.SelectMany(s => s.Lines).Any(l => l.Value != null);
        Sections.Clear();
        foreach (SalesTaxFormSection section in form.Sections)
        {
            Sections.Add(new SalesTaxFormSectionViewModel(section.Title,
                section.Lines.Select(line => new SalesTaxFormLineViewModel(line, line.Answer ?? Money(line.Amount, form.Currency, line.WholeDollars),
                    SourceRows(line, form.Currency), CopyAsync)
                {
                    ShowsValue = ShowsValues,
                    Value = line.Value is { } value ? Money(value, form.Currency, false) : string.Empty
                }).ToList()));
        }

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
            > 0 => "You owe".Translate(),
            < 0 => "Refund due".Translate(),
            _ => "Nothing to pay".Translate()
        };
        ResultAmount = Money(Math.Abs(form.Result), form.Currency, form.Sections.SelectMany(s => s.Lines).Where(l => l.Answer == null).All(l => l.WholeDollars));

        Notes.Clear();
        string agency = SalesTaxRegistrations.RulesOf(_registration!, _rules)?.Agency(_registration!.AgencyId)?.Name ?? _registration!.AgencyId;
        foreach (string note in NotesFor(form, agency, _fileButton))
        {
            Notes.Add(note);
        }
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
            l.Sources.Select(source => new SalesTaxFormPrintSource(source.Name, source.Amount)).ToList())).ToList())).ToList(),
        ResultLabel,
        ResultAmount,
        Notes.Where(n => n != Footer).ToList(),
        Footer);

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
