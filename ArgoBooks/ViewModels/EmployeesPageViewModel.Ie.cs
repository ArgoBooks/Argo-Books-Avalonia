using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The Employees page's Irish parts, kept in their own file so that country's branch owns them.</summary>
public partial class EmployeesPageViewModel
{
    public bool IsIreland => Region == PayrollRegion.Ireland;

    /// <summary>The Irish table's columns: job, masked PPSN, frequency and pay in place of region, pay type and rate.</summary>
    public IeEmployeesTableColumnWidths IeColumnWidths { get; } = new();

    /// <summary>Sets the empty list's message for an Irish company.</summary>
    private void ApplyIeText()
    {
        EmptyMessage = "Add the people you pay, then run payroll to work out their income tax, USC, PRSI and MyFutureFund.".Translate();
    }

    /// <summary>What active Irish employees are paid in a month: salaries over twelve, and hourly staff at their contracted hours.</summary>
    private string IeMonthlyPayroll()
    {
        DateTime today = DateTime.Today;
        decimal total = _all.Where(e => !e.IsArchived && e.Ie != null).Sum(e => EmployeeDisplayItem.IeMonthlyPay(e, today));
        return CurrencyInfo.FormatAmount(total, "EUR");
    }

    // Every Irish employee window needs the plan, so without it the page asks the shell for the upgrade window instead.
    private void IeOpen(Action open)
    {
        if (!HasPayroll)
        {
            UpgradeRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        open();
    }
}

public partial class EmployeeDisplayItem
{
    /// <summary>The PPSN with all but its last three characters hidden, or "None" for someone who has none yet.</summary>
    [ObservableProperty]
    private string _ppsn = string.Empty;

    /// <summary>A row for an Irish company: job, masked PPSN, frequency, pay for the period, and the last day once a leaving is set.</summary>
    public static EmployeeDisplayItem ForIe(Employee e, string region, DateTime today)
    {
        EmployeeDisplayItem item = From(e, region);
        item.Frequency = IeFrequencies.IsIrish(e.PayFrequency) ? IeFrequencies.DisplayName(e.PayFrequency).Translate() : item.Frequency;
        item.PayRate = IePayText(e, today);
        item.Status = e.IsArchived
            ? "Archived".Translate()
            : IeWorkCalendar.LastDay(e) is { } last && last >= today.Date
                ? "Leaving {0}".TranslateFormat(last.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))
                : "Active".Translate();

        if (e.Ie is { } ie)
        {
            item.Job = ie.JobTitle;
            item.Ppsn = string.IsNullOrWhiteSpace(ie.Ppsn) ? "None".Translate() : IeIds.MaskPpsn(ie.Ppsn);
        }

        return item;
    }

    /// <summary>A month's pay: a twelfth of the salary, or the hourly rate for the contracted hours over a year's weeks.</summary>
    public static decimal IeMonthlyPay(Employee e, DateTime day)
    {
        decimal rate = IeRate(e, day);
        return e.PayType == Core.Models.Payroll.PayType.Hourly
            ? Math.Round(rate * (e.Ie?.ContractedHoursPerWeek ?? 0m) * 52m / 12m, 2)
            : Math.Round(rate / 12m, 2);
    }

    // The rate in force on the day, or the first one for someone who hasn't started yet.
    private static decimal IeRate(Employee e, DateTime day)
    {
        if (e.Ie is not { } ie)
            return e.PayRate;
        decimal rate = ie.SalaryOn(day);
        return rate != 0m ? rate : ie.Salaries.OrderBy(s => s.From).FirstOrDefault()?.Amount ?? e.PayRate;
    }

    private static string IePayText(Employee e, DateTime day)
    {
        decimal rate = IeRate(e, day);
        if (e.PayType == Core.Models.Payroll.PayType.Hourly)
            return "{0} an hour".TranslateFormat(CurrencyInfo.FormatAmount(rate, "EUR"));

        return e.PayFrequency switch
        {
            PayFrequency.Weekly => "{0} a week".TranslateFormat(CurrencyInfo.FormatAmount(Math.Round(rate / 52m, 2), "EUR")),
            PayFrequency.Biweekly => "{0} a fortnight".TranslateFormat(CurrencyInfo.FormatAmount(Math.Round(rate / 26m, 2), "EUR")),
            PayFrequency.FourWeekly => "{0} every four weeks".TranslateFormat(CurrencyInfo.FormatAmount(Math.Round(rate / 13m, 2), "EUR")),
            _ => "{0} a month".TranslateFormat(CurrencyInfo.FormatAmount(Math.Round(rate / 12m, 2), "EUR")),
        };
    }
}
