using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.TaxReturn;
using ArgoBooks.Tests.Services.Payroll.Us;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>A US pay run in the books: $2,000 gross with a 5% 401(k), so $100 to the plan, on the engine with a fake California.</summary>
public class UsPayrollBooksTests
{
    private static readonly DateTime PayDate = new(2026, 8, 14);

    private static readonly ReportFilters Year2026 = new()
    {
        StartDate = new DateTime(2026, 1, 1),
        EndDate = new DateTime(2026, 12, 31)
    };

    private static AccountingTableData Report(CompanyData data, AccountingReportType type) =>
        new AccountingReportDataService(data, Year2026).GetReportData(type);

    private static decimal Amount(AccountingTableData data, string label)
    {
        var formatted = data.Rows.Single(r => r.Label == label).Values[0];
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') ? -value : value;
    }

    private static (CompanyData Data, PayRun Run) ApprovedUsRun()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Localization.Currency = "USD";
        data.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Casey Jones", Province = "CA", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly,
            Us = new UsEmployee
            {
                Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 5m, IsPercentOfGross = true }],
            },
        });

        var service = UsTestPayroll.Service();
        var run = service.CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);
        return (data, run);
    }

    [Fact]
    public void UsRunCountsItsEmployerTaxesAndKeepsTheBalanceSheetBalanced()
    {
        var (data, _) = ApprovedUsRun();

        var income = Report(data, AccountingReportType.IncomeStatement);
        Assert.Equal(2000m, Amount(income, "Wages and Salaries"));

        // Social Security 124.00 + Medicare 29.00 + FUTA 0.6% of 2,000 = 12.00 + the fake 3% unemployment rate on 2,000 = 60.00.
        Assert.Equal(225m, Amount(income, "Employer Payroll Contributions"));
        Assert.Equal(2225m, Amount(income, "Total Operating Expenses"));

        // Employee taxes 373.15 (federal 144.15, Social Security 124.00, Medicare 29.00, California 76.00) + employer 225.00 + the 401(k)'s 100.
        var before = Report(data, AccountingReportType.BalanceSheet);
        Assert.Equal(698.15m, Amount(before, "Payroll Remittances Owing"));

        // Federal on 1,900 x 26 - 8,600 = 40,800 is (1,240 + 20,900 x 12%) / 26 = 144.15; California is 4% of 1,900 = 76.00; 2,000 - 100 - 373.15 = 1,526.85.
        Assert.Equal(-1526.85m, Amount(before, "Cash (Estimated)"));
        Assert.Equal(Amount(before, "TOTAL ASSETS"), Amount(before, "TOTAL LIABILITIES & EQUITY"));

        foreach (var owed in UsRemittances.Owed(data, PayDate))
            UsRemittances.Record(data, owed, PayDate.AddDays(5));

        // The 401(k) money is owed to the plan rather than an agency, so it is all that stays owing.
        var after = Report(data, AccountingReportType.BalanceSheet);
        Assert.Equal(100m, Amount(after, "Payroll Remittances Owing"));

        // 1,526.85 net plus 373.15 + 225.00 to the agencies.
        Assert.Equal(-2125m, Amount(after, "Cash (Estimated)"));
        Assert.Equal(Amount(after, "TOTAL ASSETS"), Amount(after, "TOTAL LIABILITIES & EQUITY"));
        Assert.Equal(2225m, Amount(Report(data, AccountingReportType.IncomeStatement), "Total Operating Expenses"));
    }

    /// <summary>
    /// An approved run of one $2,000 line that includes the tips given, with federal 150.00 withheld and Social Security
    /// 124.00 + 124.00, Medicare 29.00 + 29.00 and FUTA 12.00 on all 2,000, so the employer's 165.00 covers the tips too.
    /// </summary>
    private static (CompanyData Data, PayRun Run) ApprovedRunWithTips(decimal cardTips, decimal cashTips, decimal collectedForEarlier = 0m)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Localization.Currency = "USD";

        UsTaxLine Tax(string code, decimal employee, decimal employer) => new()
        {
            Code = code, Name = code, AgencyId = "irs", AgencyName = "IRS", Employee = employee, Employer = employer,
            TaxableWages = 2000m, TipWages = cardTips + cashTips,
        };
        var socialSecurity = Tax(UsTaxCodes.SocialSecurity, 124m + collectedForEarlier, 124m);
        socialSecurity.CollectedForEarlier = collectedForEarlier;
        var us = new UsPayLine
        {
            CardTips = cardTips, CashTips = cashTips, TaxedCardTips = cardTips, TaxedCashTips = cashTips,
            Taxes = [Tax(UsTaxCodes.Federal, 150m, 0m), socialSecurity, Tax(UsTaxCodes.Medicare, 29m, 29m), Tax(UsTaxCodes.Futa, 0m, 12m)],
        };
        var line = new PayRunLine
        {
            EmployeeId = "EMP-001", EmployeeName = "Casey Jones", Province = "CA", PayPeriodsPerYear = 26,
            BasePay = 2000m - cardTips - cashTips, GrossPay = 2000m,
            NetPay = 2000m - cashTips - us.Taxes.Sum(t => t.Employee), Us = us,
        };
        var run = new PayRun { Id = "PR-001", PayDate = PayDate, PeriodStart = PayDate.AddDays(-13), PeriodEnd = PayDate, Lines = [line] };
        data.PayRuns.Add(run);
        new PayrollService().ApproveAndRecord(data, run);
        return (data, run);
    }

    [Fact]
    public void CardTipsAreBookedToTipsPaidOut()
    {
        var (data, run) = ApprovedRunWithTips(cardTips: 300m, cashTips: 0m);

        var income = Report(data, AccountingReportType.IncomeStatement);
        Assert.Equal(1700m, Amount(income, "Wages and Salaries"));
        Assert.Equal(300m, Amount(income, "Tips paid out"));
        Assert.Equal(165m, Amount(income, "Employer Payroll Contributions"));
        Assert.Equal(2165m, Amount(income, "Total Operating Expenses"));

        var category = data.Categories.Single(c => c.Id == data.Settings.TipsCategoryId);
        Assert.Equal(("Tips paid out", CategoryType.Expense), (category.Name, category.Type));

        // The card tips leave the bank with the net pay: 2,000 - 303.00 withheld.
        var wages = data.Expenses.Single(e => e.Id == run.Lines[0].ExpenseId);
        Assert.Equal(1697m, wages.Total);
        Assert.Contains("including $300.00 card tips", wages.Notes);
        Assert.Equal(2165m, run.TotalCost);
    }

    [Fact]
    public void CashTipsBookOnlyTheEmployerTax()
    {
        var (data, run) = ApprovedRunWithTips(cardTips: 0m, cashTips: 300m);

        var income = Report(data, AccountingReportType.IncomeStatement);
        Assert.Equal(1700m, Amount(income, "Wages and Salaries"));
        Assert.DoesNotContain(income.Rows, r => r.Label == "Tips paid out");
        Assert.Null(data.Settings.TipsCategoryId);

        // The 165.00 includes Social Security 18.60, Medicare 4.35 and FUTA 1.80 on the 300 of cash tips.
        Assert.Equal(165m, Amount(income, "Employer Payroll Contributions"));
        Assert.Equal(1700m + run.TotalEmployerShare, run.TotalCost);
        Assert.Equal(1865m, Amount(income, "Total Operating Expenses"));
    }

    [Fact]
    public void BalanceSheetBalancesWithTips()
    {
        var (data, run) = ApprovedRunWithTips(cardTips: 300m, cashTips: 300m, collectedForEarlier: 10m);

        // Net pay is 2,000 - 300 cash tips - 313.00 withheld (federal 150.00, Social Security 124.00 + 10.00 for earlier, Medicare 29.00).
        var sheet = Report(data, AccountingReportType.BalanceSheet);
        Assert.Equal(-1387m, Amount(sheet, "Cash (Estimated)"));
        Assert.Equal(478m, Amount(sheet, "Payroll Remittances Owing"));
        Assert.Equal(Amount(sheet, "TOTAL ASSETS"), Amount(sheet, "TOTAL LIABILITIES & EQUITY"));

        // The books balance without help: the 1,865.00 of expenses is the 1,387.00 paid plus the 478.00 owed.
        Assert.Equal(0m, Amount(sheet, "Owner's Equity"));
        Assert.Equal(1865m, run.TotalCost);
    }

    [Fact]
    public void RunWithoutTipsMakesNoTipsCategory()
    {
        var (data, run) = ApprovedUsRun();

        Assert.Null(data.Settings.TipsCategoryId);
        Assert.DoesNotContain(data.Categories, c => c.Name == "Tips paid out");

        var income = Report(data, AccountingReportType.IncomeStatement);
        Assert.Equal(2000m, Amount(income, "Wages and Salaries"));
        Assert.Equal(225m, Amount(income, "Employer Payroll Contributions"));
        Assert.Equal(2225m, Amount(income, "Total Operating Expenses"));
        Assert.EndsWith($"({run.Id}).", data.Expenses.Single().Notes);
    }

    [Fact]
    public void TipsPaidOutGoesOnTheWagesLine()
    {
        var (data, _) = ApprovedRunWithTips(cardTips: 300m, cashTips: 300m);

        var summary = TaxSummaryService.Build(data, TaxForm.ScheduleC, 2026);

        Assert.Equal("C26", summary.Categories.Single(c => c.Name == "Tips paid out").Line);
        // 1,400 of wages and 300 of card tips; the cash tips never were the business's to deduct.
        Assert.Equal(1700m, summary.Sections.SelectMany(s => s.Lines).Single(l => l.Line.Code == "C26").Amount);
    }

    [Fact]
    public void UsRemittancePaidAfterTheReportDateIsStillOwing()
    {
        var (data, _) = ApprovedUsRun();
        foreach (var owed in UsRemittances.Owed(data, PayDate))
            UsRemittances.Record(data, owed, new DateTime(2027, 1, 10));

        Assert.Equal(698.15m, Amount(Report(data, AccountingReportType.BalanceSheet), "Payroll Remittances Owing"));
    }

    [Fact]
    public void UsTaxesStayOutOfTheCanadianRemittances()
    {
        var (data, run) = ApprovedUsRun();

        Assert.Equal(0m, run.CraRemittance);
        Assert.Equal(0m, run.QuebecRemittance);
        Assert.Equal(0m, PayrollBooks.Owed(data, PayrollBooks.Agency.Cra, PayDate));
        Assert.Empty(PayrollBooks.RecordRemittance(data, PayDate));
    }

    [Fact]
    public void TotalRemittanceIsWhatTheAgenciesAreOwed()
    {
        var (data, run) = ApprovedUsRun();

        Assert.Equal(UsRemittances.Owed(data, PayDate).Sum(o => o.Amount), run.TotalRemittance);
        // 373.15 withheld and 225.00 of employer taxes, as worked out above.
        Assert.Equal(598.15m, run.TotalRemittance);
        Assert.Equal(373.15m, run.TotalWithheld);
        Assert.Equal(225m, run.TotalEmployerShare);
        Assert.Equal(2225m, run.TotalCost);
    }

    [Fact]
    public void CanadianRunFiguresAreUnchanged()
    {
        var ontario = new PayRunLine
        {
            Province = "ON", GrossPay = 1000m, CppEmployee = 50m, CppEmployer = 50m, EiEmployee = 16m, EiEmployer = 22.4m,
            FederalTax = 80m, ProvincialTax = 40m, NetPay = 814m,
        };
        var quebec = new PayRunLine
        {
            Province = "QC", GrossPay = 1000m, CppEmployee = 60m, CppEmployer = 60m, EiEmployee = 13m, EiEmployer = 18.2m,
            QpipEmployee = 4.9m, QpipEmployer = 6.86m, FederalTax = 70m, ProvincialTax = 90m, NetPay = 762.1m,
        };
        var run = new PayRun { Lines = [ontario, quebec] };

        Assert.Equal((258.4m, 258.4m, 0m, 72.4m, 1072.4m),
            (ontario.TotalRemittance, ontario.CraRemittance, ontario.QuebecRemittance, ontario.EmployerShare, ontario.TotalCost));
        Assert.Equal((322.96m, 101.2m, 221.76m, 85.06m, 1085.06m),
            (quebec.TotalRemittance, quebec.CraRemittance, quebec.QuebecRemittance, quebec.EmployerShare, quebec.TotalCost));
        Assert.Equal((581.36m, 359.6m, 221.76m, 157.46m, 423.9m, 2157.46m),
            (run.TotalRemittance, run.CraRemittance, run.QuebecRemittance, run.TotalEmployerShare, run.TotalWithheld, run.TotalCost));
    }
}
