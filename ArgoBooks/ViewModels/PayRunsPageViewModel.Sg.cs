using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;

namespace ArgoBooks.ViewModels;

/// <summary>The Pay Runs page's Singapore parts, kept in their own file so that country's branch owns them.</summary>
public partial class PayRunsPageViewModel
{
    private static readonly string[] SgAgencyOrder = [SgAgencies.Cpf, SgAgencies.Muis, SgAgencies.Sinda, SgAgencies.Swda];

    /// <summary>The Singapore rate editions the due dates are read from; tests swap in their own.</summary>
    public SgPayrollRateService SgRates { get; set; } = SgPayrollRateService.Shared;

    /// <summary>The day the Singapore cards and teaser are counted on, today unless a test or the screens tool picks another.</summary>
    public DateTime? SgAsOf { get; set; }

    private DateTime SgToday => (SgAsOf ?? DateTime.Today).Date;

    /// <summary>Sets the buttons', cards' and empty list's text for a Singapore company.</summary>
    private void ApplySgText()
    {
        RecordRemittanceTip = "Record what you paid CPF Board, MUIS and SINDA, so it is no longer shown as owed".Translate();
        RemittanceYearLabel = "Owed to government".Translate();
        YearEndTip = "The CPF EZPay file, IR8A and IR21".Translate();
        EmptyMessage = "Run payroll to work out CPF, SDL and the self-help group funds, produce payslips and record the wages.".Translate();
    }

    /// <summary>The figures the upgrade teaser sits over for a Singapore company: the sample bakery's October to December, moved to the three months ending by today.</summary>
    private void PopulateSgSampleData()
    {
        DateTime tomorrow = SgToday.AddDays(1);
        var firstOfNext = new DateTime(tomorrow.Year, tomorrow.Month, 1);
        string currency = CurrencyService.CurrentCurrencyCode;

        ApprovedCount = 3;
        YearToDateGross = CurrencyService.Format(101_260.56m);
        YearToDateRemittance = CurrencyService.Format(14_238.00m);
        OwedToGovernmentFor = string.Join(", ", SgAgencies.Name(SgAgencies.Cpf), SgAgencies.Name(SgAgencies.Muis));
        RemittanceDue = "CPF and funds".Translate();
        RemittanceDueLabel = "Due next".Translate();
        RemittanceDueQuebec = null;
        DueNextFor = SgShortDate(firstOfNext.AddDays(13));

        PayRuns.Clear();
        for (int back = 1; back <= 3; back++)
        {
            DateTime month = firstOfNext.AddMonths(-back);
            bool withBonus = back == 1;
            PayRuns.Add(new PayRunDisplayItem
            {
                Id = string.Empty,
                PayDate = SgDate(SgLastWeekday(month)),
                Period = SgMonth(month),
                Employees = "7",
                Gross = MoneyFormat.Number(withBonus ? 47_360.56m : 26_950.00m, currency),
                Net = MoneyFormat.Number(withBonus ? 39_635.56m : 22_312.00m, currency),
                Status = "Sample",
                IsApproved = false,
            });
        }

        TotalPages = 1;
        CurrentPage = 1;
        PaginationText = PaginationTextHelper.FormatPaginationText(PayRuns.Count, 1, PageSize, 1, "pay run", "pay runs");
        NotifyPaginationChanged();
    }

    /// <summary>The cards for a Singapore company: the calendar year's runs and gross, what CPF Board and the funds are still owed, and who is paid next.</summary>
    private void UpdateSgStatistics(CompanyData data)
    {
        DateTime today = SgToday;

        // Money totals include voided runs, because their reversals are included too and the pair cancels to zero.
        List<PayRun> thisYear = _all
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Year == today.Year)
            .ToList();

        ApprovedCount = thisYear.Count(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 });
        YearToDateGross = CurrencyService.Format(thisYear.Sum(r => r.TotalGross));
        RemittanceDueLabel = "Due next".Translate();
        RemittanceDueQuebec = null;
        RemittanceScheduleHint = string.Empty;

        List<SgDue> owing = SgOwing(data, today);
        decimal owed = owing.Sum(d => d.Amount);
        YearToDateRemittance = CurrencyService.Format(owed);
        HasRemittanceOwing = owed > 0m;
        OwedToGovernmentFor = string.Join(", ", owing.Select(d => d.AgencyId).Distinct().OrderBy(SgAgencyRank).Select(SgAgencies.Name));

        if (owing.Count == 0)
        {
            RemittanceDue = "Nothing due".Translate();
            DueNextFor = string.Empty;
            return;
        }

        DateTime next = owing.Min(d => d.DueOn);
        RemittanceDue = SgDueNextText(owing.Where(d => d.DueOn == next).Select(d => d.AgencyId));
        DueNextFor = SgShortDate(next);
    }

    // Every wage month a run paid by the day still owes a body for, including one paid only after the day.
    private List<SgDue> SgOwing(CompanyData data, DateTime today) =>
        data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date <= today)
            .SelectMany(r => r.Lines.Where(l => l.Sg != null).Select(l => SgRemittances.WageMonthOf(r, l).Year))
            .Distinct()
            .SelectMany(year => SgRemittances.Dues(data, year, SgRates))
            .Where(d => d.Runs.Any(r => r.PayDate.Date <= today) && !(d.Paid is { } paid && paid.PaidOn.Date <= today))
            .ToList();

    // CPF Board's payment carries the funds and SDL of everyone with an NRIC, so it stands for all of them.
    private static string SgDueNextText(IEnumerable<string> agencyIds)
    {
        List<string> ids = agencyIds.Distinct().OrderBy(SgAgencyRank).ToList();
        if (ids.Contains(SgAgencies.Cpf))
            return "CPF and funds".Translate();

        List<string> names = ids.Select(id => id switch
        {
            SgAgencies.Muis => SgPayrollEngine.MbmfName,
            SgAgencies.Sinda => SgPayrollEngine.SindaName,
            SgAgencies.Swda => SgPayrollEngine.SdlName,
            _ => SgAgencies.Name(id),
        }).ToList();
        return names.Count == 1 ? names[0] : "{0} and {1}".TranslateFormat(string.Join(", ", names.Take(names.Count - 1)), names[^1]);
    }

    private static int SgAgencyRank(string agencyId)
    {
        int rank = Array.IndexOf(SgAgencyOrder, agencyId);
        return rank >= 0 ? rank : SgAgencyOrder.Length;
    }

    private static DateTime SgLastWeekday(DateTime month)
    {
        DateTime day = month.AddMonths(1).AddDays(-1);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            day = day.AddDays(-1);
        return day;
    }

    /// <summary>A date as the Singapore pages show it, "31-12-2026".</summary>
    internal static string SgDate(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    /// <summary>A wage month as the Singapore page names it, "December 2026".</summary>
    internal static string SgMonth(DateTime month) =>
        $"{CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month.Month).Translate()} {month.Year.ToString(CultureInfo.InvariantCulture)}";

    private static string SgShortDate(DateTime date) => date.ToString("d MMM", CultureInfo.InvariantCulture);
}

public partial class PayRunDisplayItem
{
    /// <summary>A Singapore run in the page's own style: dates as dd-MM-yyyy, the period as its wage month, and amounts without the currency sign under the column headings.</summary>
    private static PayRunDisplayItem FromSg(PayRun run, CompanyData? data)
    {
        string currency = data?.Settings.Localization.Currency is { Length: > 0 } code ? code : "SGD";
        return new PayRunDisplayItem
        {
            Id = run.Id,
            PayDate = PayRunsPageViewModel.SgDate(run.PayDate),
            Period = PayRunsPageViewModel.SgMonth(SgPayrollService.WageMonthOf(run)),
            Employees = run.Lines.Count.ToString(CultureInfo.InvariantCulture),
            Gross = MoneyFormat.Number(run.TotalGross, currency),
            Net = MoneyFormat.Number(run.TotalNetPay + run.TotalMileage, currency),
            Status = run.Status switch
            {
                PayRunStatus.Draft => "Draft",
                PayRunStatus.Void => "Void",
                _ => run.VoidsPayRunId is { Length: > 0 } ? "Reversal" : "Paid",
            },
            IsApproved = run.Status == PayRunStatus.Approved && run.VoidsPayRunId is not { Length: > 0 },
            LockedTooltip = FiledPeriodText.Tooltip(data, run.PayDate),
        };
    }
}
