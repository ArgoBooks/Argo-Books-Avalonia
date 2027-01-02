using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A line of the DAS window: a figure and where it comes from.</summary>
public sealed record SimplesFigureLine(string Label, string Value, string Detail = "")
{
    public bool HasDetail => Detail.Length > 0;
}

/// <summary>One tax's row in the DAS window's split.</summary>
public sealed record SimplesTaxLine(string Tax, string Share, string Rate, string Base, string Amount);

/// <summary>The DAS window: how a month's DAS follows from the twelve months, the band and the month's revenue, the way the PGDAS-D works it out.</summary>
public partial class SimplesDasModalViewModel : ViewModelBase
{
    private readonly Func<DateTime> _today;
    private CompanyData? _data;
    private SimplesMonth? _month;

    public SimplesDasModalViewModel() : this(() => DateTime.Today)
    {
    }

    public SimplesDasModalViewModel(Func<DateTime> today)
    {
        _today = today;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    public ObservableCollection<SimplesFigureLine> TwelveMonths { get; } = [];

    [ObservableProperty]
    private string _rateWorking = string.Empty;

    public ObservableCollection<SimplesFigureLine> MonthFigures { get; } = [];

    public ObservableCollection<SimplesTaxLine> Taxes { get; } = [];

    [ObservableProperty]
    private string _totalAmount = string.Empty;

    [ObservableProperty]
    private string _totalDetail = string.Empty;

    [ObservableProperty]
    private string _reformNote = string.Empty;

    [ObservableProperty]
    private bool _canMarkPaid;

    [ObservableProperty]
    private string? _message;

    public bool HasReformNote => ReformNote.Length > 0;

    partial void OnReformNoteChanged(string value) => OnPropertyChanged(nameof(HasReformNote));

    public void Open(int year, int month)
    {
        if (App.CompanyManager?.CompanyData is { } data)
            Open(data, year, month);
    }

    public void Open(CompanyData data, int year, int month)
    {
        _data = data;
        _month = SimplesNacional.For(data, year, month);
        Message = null;
        Fill(data, _month);
        IsOpen = true;
    }

    private void Fill(CompanyData data, SimplesMonth m)
    {
        var currency = data.Settings.Localization.Currency;
        string Money(decimal amount) => SimplesNacionalPageViewModel.Money(amount, currency);
        var period = SimplesNacionalPageViewModel.MonthName(m.Period);
        var paid = SimplesNacional.Paid(data, m.Year, m.Month);

        Title = "DAS for {0}".TranslateFormat(period);
        Subtitle = paid != null
            ? "Paid on {0} · {1}".TranslateFormat(DateFormatService.Format(paid.PaidOn), Money(paid.Amount))
            : "Estimate from your books · due {0}".TranslateFormat(DateFormatService.Format(m.Due));

        var window = "{0} to {1}".TranslateFormat(SimplesNacionalPageViewModel.MonthName(m.WindowFrom), SimplesNacionalPageViewModel.MonthName(m.WindowTo));
        var bands = m.Annex == SimplesAnnex.III ? SimplesNacional.AnnexIII : SimplesNacional.AnnexV;
        var from = m.Band.Number == 1 ? 0m : bands[m.Band.Number - 2].UpTo + 0.01m;
        var payrollCategories = (data.Settings.Company.Brazil?.PayrollCategories ?? [])
            .Select(id => data.GetCategory(id)?.Name).Where(n => !string.IsNullOrEmpty(n));

        TwelveMonths.Clear();
        var rbt12Detail = m.MissingBeforeArgo
            ? "{0}. The months before your books in Argo are left out: enter them on the Simples Nacional page.".TranslateFormat(window)
            : m.MonthsBeforeBooks > 0
                ? "{0}, with {1} months from your revenue before Argo".TranslateFormat(window, m.MonthsBeforeBooks)
                : window;
        TwelveMonths.Add(new SimplesFigureLine("Revenue (RBT12)".Translate(), Money(m.Rbt12), rbt12Detail));
        TwelveMonths.Add(new SimplesFigureLine("Payroll (folha de salários)".Translate(), Money(m.Payroll12), string.Join(", ", payrollCategories)));
        TwelveMonths.Add(new SimplesFigureLine("Fator R".Translate(), SimplesNacionalPageViewModel.Percent(m.FatorR),
            m.FatorR >= SimplesNacional.FatorRThreshold ? "28% or more, so Anexo III".Translate() : "Below 28%, so Anexo V".Translate()));
        TwelveMonths.Add(new SimplesFigureLine("Band".Translate(), "Anexo {0}, faixa {1}".TranslateFormat(m.Annex, m.Band.Number),
            "{0} to {1}".TranslateFormat(Money(from), Money(m.Band.UpTo))));
        RateWorking = "({0} × {1} − {2}) ÷ {0} = {3}".TranslateFormat(Money(m.Rbt12), Nominal(m.Band.Rate), Money(m.Band.Deduction),
            (m.EffectiveRate * 100m).ToString("0.0000", CultureInfo.CurrentCulture) + "%");

        MonthFigures.Clear();
        MonthFigures.Add(new SimplesFigureLine("Revenue of {0}".TranslateFormat(period), Money(m.Revenue),
            m.Invoices == 1 ? "1 NFS-e".Translate() : "{0} NFS-e".TranslateFormat(m.Invoices)));
        if (m.RevenueIssWithheld > 0)
            MonthFigures.Add(new SimplesFigureLine("Of which ISS withheld by customers".Translate(), Money(m.RevenueIssWithheld),
                m.InvoicesIssWithheld == 1 ? "1 NFS-e, so no ISS on it in the DAS".Translate() : "{0} NFS-e, so no ISS on them in the DAS".TranslateFormat(m.InvoicesIssWithheld)));
        foreach (var city in m.IssCities.Where(c => c.CityCode != BrazilCompany.HomeCity(data)))
            MonthFigures.Add(new SimplesFigureLine("Of which ISS due to {0}".TranslateFormat(BrazilCities.Find(city.CityCode)?.Name ?? city.CityCode), Money(city.Revenue),
                "Declared apart in the PGDAS-D, which passes the ISS to that city".Translate()));

        Taxes.Clear();
        foreach (var tax in m.Taxes)
        {
            var onAmount = tax.Tax == "ISS" ? m.RevenueIssInDas : m.Revenue;
            Taxes.Add(new SimplesTaxLine(tax.Tax, tax.Share.ToString("0.00", CultureInfo.CurrentCulture) + "%",
                (tax.EffectivePercent * 100m).ToString("0.0000", CultureInfo.CurrentCulture) + "%", Money(onAmount), Money(tax.Amount)));
        }
        TotalAmount = Money(m.Total);
        TotalDetail = paid != null
            ? "Paid on {0}.".TranslateFormat(DateFormatService.Format(paid.PaidOn))
            : "Due {0}. Declare the month in the PGDAS-D, which issues the DAS to pay at any bank or by Pix.".TranslateFormat(DateFormatService.Format(m.Due));
        ReformNote = m.ReformShares
            ? "From March 2027 the DAS carries CBS and IBS in place of PIS and Cofins, and the twelve months end a month earlier.".Translate()
            : m.Period < SimplesNacional.ReformStart && m.Year >= 2026
                ? "Until February 2027 the DAS still carries PIS and Cofins. CBS and IBS join it from March 2027.".Translate()
                : string.Empty;
        CanMarkPaid = paid == null && m.Period.AddMonths(1) <= _today().Date;
    }

    private static string Nominal(decimal rate) => (rate * 100m).ToString("0.##", CultureInfo.CurrentCulture) + "%";

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private static void OpenPortal() => UrlHelper.SafeOpenUrl(SimplesNacionalPageViewModel.PortalUrl);

    [RelayCommand]
    private void MarkPaid()
    {
        if (_data == null || _month == null || !CanMarkPaid)
            return;
        SimplesNacionalPageViewModel.ChangePayment(_data, new DasPayment { Year = _month.Year, Month = _month.Month, PaidOn = _today().Date, Amount = _month.Total }, add: true);
        Fill(_data, _month);
        Message = "Marked as paid.".Translate();
    }
}
