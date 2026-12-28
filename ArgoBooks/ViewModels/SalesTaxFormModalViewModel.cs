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

    public ObservableCollection<SalesTaxFormSectionViewModel> Sections { get; } = [];

    public ObservableCollection<string> Notes { get; } = [];

    /// <summary>Whether the app has the government's return for a registration, which is when its periods show "See the form".</summary>
    public static bool HasForm(TaxRegistration registration) => SalesTaxForms.KindFor(registration) != null;

    /// <summary>Opens the window on a period of a registration, laid out from the books as they are now; <paramref name="fileButton"/> names the period's button that files it, or is null when it has none.</summary>
    public void Open(CompanyData data, TaxRegistration registration, SalesTaxPeriods.Period period, string? fileButton)
    {
        if (SalesTaxForms.For(data, registration, period, _rules) is not { } form)
            return;

        _form = form;
        Title = $"{ReturnName(form)} · {PeriodText(period)}";
        Subtitle = "Amounts in {0}, from your books as they are now.".TranslateFormat(form.Currency);

        Sections.Clear();
        foreach (SalesTaxFormSection section in form.Sections)
        {
            Sections.Add(new SalesTaxFormSectionViewModel(section.Title,
                section.Lines.Select(line => new SalesTaxFormLineViewModel(line, line.Answer ?? Money(line.Amount, form.Currency, line.WholeDollars),
                    SourceRows(line, form.Currency), CopyAsync)).ToList()));
        }

        IsRefund = form.Result < 0;
        ResultLabel = form.Result switch
        {
            > 0 => "You owe".Translate(),
            < 0 => "Refund due".Translate(),
            _ => "Nothing to pay".Translate()
        };
        ResultAmount = Money(Math.Abs(form.Result), form.Currency, form.Sections.SelectMany(s => s.Lines).Where(l => l.Answer == null).All(l => l.WholeDollars));

        Notes.Clear();
        string agency = SalesTaxRegistrations.RulesOf(registration, _rules)?.Agency(registration.AgencyId)?.Name ?? registration.AgencyId;
        foreach (string note in NotesFor(form, agency, fileButton))
        {
            Notes.Add(note);
        }

        StatusMessage = string.Empty;
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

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

        switch (form.Kind)
        {
            case SalesTaxFormKind.QuebecGstHstQst:
                yield return "Check the QST line names against Revenu Québec's return before you copy them.".Translate();
                break;
            case SalesTaxFormKind.AustraliaBas:
                yield return "If you use full reporting, the ATO also asks for G2, G3, G10 and G11, which aren't shown here.".Translate();
                yield return "PAYG amounts on the same statement aren't covered here.".Translate();
                break;
            case SalesTaxFormKind.NewZealandGst:
                yield return "Boxes 9 and 13 hold tax on imported services, the part of entertainment you can't claim, and unpaid invoices written off. They also hold any rounding difference, so box 15 matches the Sales Tax page. When refunds or supplier credits are larger than the period's sales or purchases, their GST goes in these boxes too, because no box can show less than zero. Add any other adjustments yourself.".Translate();
                break;
        }
    }
}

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
