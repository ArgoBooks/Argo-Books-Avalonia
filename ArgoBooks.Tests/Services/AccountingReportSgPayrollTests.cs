using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The Payroll Summary and Payroll Remittance reports for the bakery's December 2026 run (design 3.3).</summary>
public class AccountingReportSgPayrollTests
{
    private static ReportFilters December() => new() { StartDate = new DateTime(2026, 12, 1), EndDate = new DateTime(2026, 12, 31) };

    private static string[] Row(AccountingTableData d, string label) => d.Rows.Single(r => r.Label == label).Values.ToArray();

    // The report shows Singapore dollars only once exchange rates for them are loaded, so the amounts are kept in US dollars to read the same on every machine.
    private static CompanyData Bakery()
    {
        CompanyData data = SgSampleRuns.Company();
        data.Settings.Localization.Currency = "USD";
        return data;
    }

    private static AccountingTableData Report(CompanyData data, AccountingReportType type) => new AccountingReportDataService(data, December()).GetReportData(type);

    [Fact]
    public void Summary_HasCpfThenTheFundsByName_WithSdlUnderEmployerOnly()
    {
        AccountingTableData d = Report(Bakery(), AccountingReportType.PayrollSummary);

        Assert.Equal(["Employee", "Gross", "CPF", "CDAC", "ECF", "MBMF", "SINDA", "Net", "Employer only"], d.ColumnHeaders);
        Assert.Equal(d.ColumnHeaders.Count, d.ColumnWidthRatios.Count);
        Assert.Equal(["$18,000.00", "$2,800.00", "$0.00", "$0.00", "$26.00", "$0.00", "$15,174.00", ""], Row(d, "Farah Rahman"));
        Assert.Equal(["$4,988.90", "$623.00", "$0.00", "$0.00", "$0.00", "$9.00", "$4,356.90", ""], Row(d, "Arjun s/o Ramasamy"));
        Assert.Equal(["$2,221.66", "$0.00", "$0.00", "$0.00", "$6.50", "$0.00", "$2,215.16", ""], Row(d, "Rizal bin Hamzah"));
        Assert.Equal(["$47,360.56", "$7,653.00", "$4.50", "$4.00", "$54.50", "$9.00", "$39,635.56", ""], Row(d, "Total"));

        // The employer's CPF sits under CPF, and the SDL of 63.55 less its rounding of 0.55 under Employer only.
        Assert.Equal(["", "$6,450.00", "", "", "", "", "", "$63.00"], Row(d, "Employer contributions"));
        Assert.Equal("$53,873.56", Row(d, "Total payroll cost")[0]);
        Assert.Equal("From 1 pay run.", d.Footnote);
    }

    [Fact]
    public void Summary_KeepsItsColumns_WhateverOrderTheStaffAreIn()
    {
        CompanyData data = Bakery();
        data.PayRuns.Single(r => r.Id == "PR-0003").Lines.Reverse();

        AccountingTableData d = Report(data, AccountingReportType.PayrollSummary);

        Assert.Equal(["Employee", "Gross", "CPF", "CDAC", "ECF", "MBMF", "SINDA", "Net", "Employer only"], d.ColumnHeaders);
        Assert.Equal(["$10,400.00", "$2,080.00", "$3.00", "$0.00", "$0.00", "$0.00", "$8,317.00", ""], Row(d, "Tan Wei Ming"));
        Assert.Equal(["", "$6,450.00", "", "", "", "", "", "$63.00"], Row(d, "Employer contributions"));
    }

    [Fact]
    public void Remittance_OwesCpfBoardAndMuis()
    {
        AccountingTableData d = Report(Bakery(), AccountingReportType.PayrollRemittance);

        Assert.Equal(["Agency", "Withheld", "Employer", "Total"], d.ColumnHeaders);
        Assert.Equal(["$7,718.50", "$6,513.00", "$14,231.50"], Row(d, "CPF Board"));
        Assert.Equal(["$6.50", "$0.00", "$6.50"], Row(d, "MUIS"));
        Assert.Equal(["$7,725.00", "$6,513.00", "$14,238.00"], Row(d, "Total to remit"));
        Assert.Contains(d.Rows, r => r.Label == "Pay runs included: 1");
    }
}
