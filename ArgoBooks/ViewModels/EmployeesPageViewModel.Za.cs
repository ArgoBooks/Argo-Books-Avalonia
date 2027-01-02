using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>The Employees page's South African parts, kept in their own file so that country's branch owns them.</summary>
public partial class EmployeesPageViewModel
{
    /// <summary>The South African table's seven columns line up with India's, so it uses the same widths with its own instance.</summary>
    public IndiaEmployeesTableColumnWidths ZaColumnWidths { get; } = new();

    /// <summary>Sets the region column's label and the empty list's message for a South African company.</summary>
    private void ApplyZaText()
    {
        ProvinceLabel = "Paid".Translate();
        EmptyMessage = "Add the people you pay, then run payroll to work out their PAYE, UIF, SDL and ETI.".Translate();
    }

    /// <summary>What active South African employees are paid in a month, as the card shows it.</summary>
    private string ZaMonthlyPayroll(CompanyData? data) =>
        CurrencyInfo.FormatAmount(
            data?.Employees.Where(e => !e.IsArchived && e.Za != null).Sum(e => EmployeeDisplayItem.ZaMonthlyPay(e, DateTime.Today)) ?? 0m, "ZAR");

    /// <summary>South African staff have no work province, so the column shows how often they are paid instead.</summary>
    private string ZaRegionName(string code) => string.Empty;
}

public partial class EmployeeDisplayItem
{
    /// <summary>A row for a South African company: job, how often they are paid, their pay on the rate in force, and their tax method.</summary>
    public static EmployeeDisplayItem ForZa(Employee e, string region, DateTime today)
    {
        EmployeeDisplayItem item = From(e, region);
        decimal rate = ZaRateOn(e, today);
        item.Province = ZaFrequencyName(e.PayFrequency);
        item.Job = e.Za?.JobTitle ?? string.Empty;
        item.PayRate = e.PayType == Core.Models.Payroll.PayType.Salary
            ? "{0} a month".TranslateFormat(CurrencyInfo.FormatAmount(Math.Round(rate / 12m, 2, MidpointRounding.AwayFromZero), "ZAR"))
            : "{0} an hour".TranslateFormat(CurrencyInfo.FormatAmount(rate, "ZAR"));
        item.TaxRegime = ZaTaxText(e.Za?.Tax ?? new ZaTaxSettings());
        item.Status = e.IsArchived
            ? "Archived".Translate()
            : e.EndDate is { } end && end.Date >= today.Date
                ? "Leaving {0}".TranslateFormat(DateFormatService.Format(end))
                : "Active".Translate();
        return item;
    }

    /// <summary>The regular pay a month: the salary, or the hourly rate over the usual hours, with the fixed allowances.</summary>
    public static decimal ZaMonthlyPay(Employee e, DateTime day)
    {
        decimal rate = ZaRateOn(e, day);
        decimal hours = e.StandardHoursPerWeek is > 0m and var weekly ? weekly : 45m;
        decimal pay = e.PayType == Core.Models.Payroll.PayType.Hourly ? rate * ZaBcea.MonthlyHours(hours) : rate / 12m;
        return Math.Round(pay + (e.Za?.Allowances.Sum(a => a.MonthlyAmount) ?? 0m), 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>How often a South African employee or run is paid; South Africans say fortnightly for every two weeks.</summary>
    public static string ZaFrequencyName(PayFrequency frequency) => frequency switch
    {
        PayFrequency.Weekly => "Weekly".Translate(),
        PayFrequency.Biweekly => "Fortnightly".Translate(),
        PayFrequency.Monthly => "Monthly".Translate(),
        _ => frequency.DisplayName().Translate(),
    };

    private static decimal ZaRateOn(Employee e, DateTime day) =>
        e.Za?.PayChanges.Where(c => c.From.Date <= day.Date).MaxBy(c => c.From)?.Rate ?? e.PayRate;

    private static string ZaTaxText(ZaTaxSettings tax) => tax.Method switch
    {
        ZaTaxMethod.Casual => "Casual 25%".Translate(),
        ZaTaxMethod.DirectivePercent => "Directive {0}%".TranslateFormat(tax.DirectivePercent.ToString("0.##", CultureInfo.InvariantCulture)),
        ZaTaxMethod.DirectiveAmount => "Directive {0}".TranslateFormat(CurrencyInfo.FormatAmount(tax.DirectiveAmount, "ZAR")),
        ZaTaxMethod.NonResidentDirector => "Non-resident director 25%".Translate(),
        _ => "SARS tables".Translate(),
    };
}
