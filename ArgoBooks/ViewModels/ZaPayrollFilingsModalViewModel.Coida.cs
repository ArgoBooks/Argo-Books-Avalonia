using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The COIDA tab: the Return of Earnings figures so far for the assessment year, to type into CompEasy.</summary>
public partial class ZaPayrollFilingsModalViewModel
{
    private int _coidaYear;

    [ObservableProperty]
    private string _coidaTitle = string.Empty;

    [ObservableProperty]
    private string _coidaDue = string.Empty;

    [ObservableProperty]
    private string _coidaEmployeesCount = string.Empty;

    [ObservableProperty]
    private string _coidaEmployeesEarnings = string.Empty;

    [ObservableProperty]
    private string _coidaDirectorsCount = string.Empty;

    [ObservableProperty]
    private string _coidaDirectorsEarnings = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCoidaError))]
    private string _coidaError = string.Empty;

    public bool HasCoidaError => CoidaError.Length > 0;

    private void FillCoida(CompanyData data, int year)
    {
        _coidaYear = year;
        DateTime start = ZaTaxYear.Start(year);
        DateTime end = ZaTaxYear.End(year);
        CoidaTitle = "Return of Earnings {0} ({1} to {2})".TranslateFormat(ZaTaxYear.Label(year), ZaPayText.LongDate(start), ZaPayText.LongDate(end));

        if (_editionFor(end) is not { } edition)
        {
            CoidaError = "Argo Books doesn't have the South African payroll rates for {0}.".TranslateFormat(ZaTaxYear.Label(year));
            CoidaDue = CoidaEmployeesCount = CoidaEmployeesEarnings = CoidaDirectorsCount = CoidaDirectorsEarnings = string.Empty;
            return;
        }

        CoidaError = string.Empty;
        ZaCoidaReturn figures = ZaCoida.Return(data, year, edition, Today);
        CoidaDue = edition.Due.CoidaCloses is { } closes ? "Due {0}".TranslateFormat(ZaPayText.LongDate(closes)) : string.Empty;
        CoidaEmployeesCount = People(figures.Employees.Count);
        CoidaEmployeesEarnings = "{0} so far".TranslateFormat(Rand(figures.EmployeesTotal));
        CoidaDirectorsCount = People(figures.Directors.Count);
        CoidaDirectorsEarnings = "{0} so far (each person counts up to R{1})"
            .TranslateFormat(Rand(figures.DirectorsTotal), edition.Coida.MaximumEarnings.ToString("#,##0", CultureInfo.InvariantCulture));
    }

    [RelayCommand]
    private async Task PrintCoida()
    {
        if (_company() is { } data && await ZaPayrollFiles.SaveCoidaPdfAsync(data, _coidaYear) is { } message)
            StatusMessage = message;
    }

    private static string People(int count) =>
        count == 1 ? "1 person".Translate() : "{0} people".TranslateFormat(count.ToString(CultureInfo.InvariantCulture));
}
