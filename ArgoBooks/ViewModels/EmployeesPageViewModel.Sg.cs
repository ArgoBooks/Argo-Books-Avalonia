using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The Employees page's Singapore parts, kept in their own file so that country's branch owns them.</summary>
public partial class EmployeesPageViewModel
{
    /// <summary>The Singapore table's columns: job, citizenship, CPF table, monthly pay and fund in place of pay type, rate and frequency.</summary>
    public SgEmployeesTableColumnWidths SgColumnWidths { get; } = new();

    /// <summary>Sets the region column's label and the empty list's message for a Singapore company.</summary>
    private void ApplySgText()
    {
        EmptyMessage = "Add the people you pay, then run payroll to work out their CPF, SDL and self-help group funds.".Translate();
    }

    /// <summary>What active Singapore employees are paid in a month, as the card shows it: salaries in force today, and hourly staff at their last month's pay.</summary>
    private string SgMonthlyPayroll(CompanyData? data)
    {
        DateTime today = DateTime.Today;
        decimal total = _all
            .Where(e => !e.IsArchived)
            .Sum(e => e.PayType == PayType.Hourly ? EmployeeDisplayItem.SgLastMonthPay(data, e, today) : EmployeeDisplayItem.SgMonthlyPay(e, today));
        return CurrencyService.Format(total);
    }

    /// <summary>The name shown for a Singapore employee's region code.</summary>
    private string SgRegionName(string code) => code;
}

public partial class EmployeeDisplayItem
{
    /// <summary>Citizen, permanent resident, or a foreigner's work pass.</summary>
    [ObservableProperty]
    private string _citizenship = string.Empty;

    /// <summary>The CPF table and age band for the month, such as "Table 3, 55 and below", or "None".</summary>
    [ObservableProperty]
    private string _cpf = string.Empty;

    /// <summary>The self-help group funds and Community Chest taken from the employee's pay, or "None".</summary>
    [ObservableProperty]
    private string _fund = string.Empty;

    /// <summary>A row for a Singapore company: job, citizenship, this month's CPF table and band, monthly pay, fund, and the last day once a leaving is set.</summary>
    public static EmployeeDisplayItem ForSg(Employee e, string region, DateTime today)
    {
        EmployeeDisplayItem item = From(e, region);
        item.MonthlyPay = e.PayType == Core.Models.Payroll.PayType.Hourly
            ? "{0} an hour".TranslateFormat(CurrencyService.Format(e.PayRate))
            : CurrencyService.Format(SgMonthlyPay(e, today));
        item.Status = e.IsArchived
            ? "Archived".Translate()
            : SgEarnings.LastDay(e) is { } last && last >= today.Date
                ? "Leaving {0}".TranslateFormat(last.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture))
                : "Active".Translate();

        if (e.Sg is { } sg)
        {
            item.Job = sg.JobTitle;
            item.Citizenship = SgCitizenshipText(sg);
            item.Cpf = SgCpfText(sg, today);
            item.Fund = SgFundText(sg);
        }

        return item;
    }

    /// <summary>The monthly total of the salary in force on the day, or of the first salary for someone who hasn't started yet.</summary>
    public static decimal SgMonthlyPay(Employee e, DateTime day) =>
        e.Sg is { } sg
            ? (SgEarnings.SalaryOn(sg, day) ?? sg.Salaries.OrderBy(s => s.From).FirstOrDefault())?.Items.Sum(i => i.MonthlyAmount) ?? 0m
            : 0m;

    /// <summary>What the employee was paid for the latest wage month a standing run paid them by the day; 0 before their first run.</summary>
    public static decimal SgLastMonthPay(CompanyData? data, Employee e, DateTime day) =>
        data?.PayRuns
            .Where(r => SgPayrollService.Stands(r) && r.PayDate.Date <= day.Date && r.Lines.Any(l => l.EmployeeId == e.Id && l.Sg != null))
            .GroupBy(SgPayrollService.WageMonthOf)
            .MaxBy(g => g.Key)?
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == e.Id))
            .Sum(l => l.GrossPay) ?? 0m;

    private static string SgCitizenshipText(SgEmployee sg) => sg.Citizenship switch
    {
        SgCitizenship.Citizen => "Citizen".Translate(),
        SgCitizenship.PermanentResident => "Permanent resident".Translate(),
        _ => sg.Pass switch
        {
            SgPass.EmploymentPass => "Employment Pass".Translate(),
            SgPass.SPass => "S Pass".Translate(),
            SgPass.WorkPermit => "Work Permit".Translate(),
            _ => "Foreigner".Translate(),
        },
    };

    private static string SgCpfText(SgEmployee sg, DateTime today)
    {
        if (sg.Citizenship == SgCitizenship.Foreigner)
            return "None".Translate();
        if (sg.DateOfBirth == null)
            return "Needs date of birth".Translate();
        if (sg.Citizenship == SgCitizenship.PermanentResident && sg.PrSince == null)
            return "Needs PR date".Translate();

        var month = new DateTime(today.Year, today.Month, 1);
        try
        {
            if (SgPayrollRateService.Shared.GetForDate(month) is not { } table)
                return string.Empty;
            return SgCpfTables.RateFor(table.Cpf, sg, month) is { } rate
                ? "Table {0}, {1}".TranslateFormat(rate.TableId, SgBandText(rate.Band))
                : "None".Translate();
        }
        catch (SgPayrollNotSupportedException)
        {
            return string.Empty;
        }
    }

    // The edition names a band as a heading ("Above 60 to 65"); inside the cell it follows a comma, so it starts in lower case.
    private static string SgBandText(string band) =>
        (band.StartsWith("Above ", StringComparison.Ordinal) ? "above " + band["Above ".Length..] : band).Translate();

    private static string SgFundText(SgEmployee sg)
    {
        List<string> names = SgFunds.Applies(sg)
            .Where(f => sg.Funds.FirstOrDefault(c => c.Fund == f)?.Mode != SgFundMode.OptedOut)
            .Select(f => f switch
            {
                SgFund.Cdac => SgPayrollEngine.CdacName,
                SgFund.Ecf => SgPayrollEngine.EcfName,
                SgFund.Mbmf => SgPayrollEngine.MbmfName,
                SgFund.Sinda => SgPayrollEngine.SindaName,
                _ => SgPayrollEngine.CommunityChestName,
            })
            .ToList();
        return names.Count == 0 ? "None".Translate() : string.Join(", ", names);
    }
}
