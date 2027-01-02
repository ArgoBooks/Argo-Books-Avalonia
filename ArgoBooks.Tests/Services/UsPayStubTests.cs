using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class UsPayStubTests
{
    private static (CompanyData Data, PayRun Run, PayRunLine Line) Sample(bool sick = true)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Test Company";
        data.Settings.Company.Address = "1 Main Street";
        data.Settings.Company.City = "Austin";
        data.Settings.Company.ProvinceState = "TX";
        data.Settings.Company.PostalCode = "73301";

        data.Employees.Add(new Employee
        {
            Id = "EMP-001",
            Name = "Dana Smith",
            PayType = PayType.Hourly,
            PayRate = 20m,
            Address = new() { Street = "9 Oak Lane", City = "Austin", State = "TX", ZipCode = "73301" },
            Us = new UsEmployee { Ssn = "123-45-6789", SickLeave = sick ? new UsSickLeave() : null },
        });

        var line = new PayRunLine
        {
            EmployeeId = "EMP-001",
            EmployeeName = "Dana Smith",
            HoursWorked = 80m,
            BasePay = 1600m,
            GrossPay = 1700m,
            NetPay = 1400m,
            Us = new UsPayLine
            {
                OvertimeHours = 2m,
                OvertimePay = 60m,
                SickHours = 2m,
                SickPay = 40m,
                SickHoursEarned = 2.5m,
                SickBalanceAfter = 12m,
                Taxes =
                [
                    new() { Code = "FIT", Name = "Federal income tax", Employee = 150m },
                    new() { Code = "SS", Name = "Social Security", Employee = 105m },
                ],
                Deductions = [new() { Kind = UsDeductionKind.Traditional401k, Amount = 45m }],
            },
        };

        var run = new PayRun
        {
            Id = "PR-0002",
            PayDate = new DateTime(2026, 7, 3),
            PeriodStart = new DateTime(2026, 6, 20),
            PeriodEnd = new DateTime(2026, 7, 3),
            RateEditionId = "US-2026-07",
            Status = PayRunStatus.Approved,
            Lines = [line],
        };

        data.PayRuns.Add(run);

        return (data, run, line);
    }

    [Fact]
    public void StubShowsLastFourOfSsn()
    {
        var (data, run, line) = Sample();
        string text = string.Join("\n", UsPayStubPdfRenderer.Lines(data, run, line));

        Assert.Contains("SSN ending 6789", text);
        Assert.DoesNotContain("123456789", text);
        Assert.DoesNotContain("123-45-6789", text);
    }

    [Fact]
    public void StubListsEachTax()
    {
        var (data, run, line) = Sample();
        string text = string.Join("\n", UsPayStubPdfRenderer.Lines(data, run, line));

        Assert.Contains("Federal income tax", text);
        Assert.Contains("Social Security", text);
        Assert.Contains("$150.00", text);
    }

    [Fact]
    public void StubShowsSickLeaveWhenTracked()
    {
        var (data, run, line) = Sample();
        string tracked = string.Join("\n", UsPayStubPdfRenderer.Lines(data, run, line));
        Assert.Contains("SICK LEAVE", tracked);
        Assert.Contains("Available | 12" + "\n", tracked + "\n");
        Assert.DoesNotContain("Available | 12.", tracked);

        var (data2, run2, line2) = Sample(sick: false);
        Assert.DoesNotContain("SICK LEAVE", string.Join("\n", UsPayStubPdfRenderer.Lines(data2, run2, line2)));
    }

    [Fact]
    public void YearToDateCountsOnlyApprovedEarlierRunsOfTheYear()
    {
        var (data, run, line) = Sample();

        PayRun Earlier(string id, DateTime date, PayRunStatus status, string? voids = null) => new()
        {
            Id = id, PayDate = date, Status = status, VoidsPayRunId = voids,
            Lines = [new PayRunLine { EmployeeId = "EMP-001", GrossPay = 1000m }],
        };

        data.PayRuns.Add(Earlier("A", new DateTime(2026, 6, 19), PayRunStatus.Approved));
        data.PayRuns.Add(Earlier("B", new DateTime(2026, 6, 5), PayRunStatus.Void));
        data.PayRuns.Add(Earlier("C", new DateTime(2025, 12, 20), PayRunStatus.Approved));
        data.PayRuns.Add(Earlier("D", new DateTime(2026, 7, 17), PayRunStatus.Approved));
        data.PayRuns.Add(Earlier("E", new DateTime(2026, 6, 6), PayRunStatus.Approved, voids: "B"));

        string text = string.Join("\n", UsPayStubPdfRenderer.Lines(data, run, line));

        Assert.Contains("Gross pay | $1,700.00 | $2,700.00", text);
    }

    private static EarlierThisYear EarlierPay(int year) => new()
    {
        Year = year,
        PaidThrough = new DateTime(year, 5, 31),
        GrossPay = 10000m,
        UsTaxes =
        [
            new() { Code = "FIT", TaxableWages = 10000m, Withheld = 900m },
            new() { Code = "sui:TX", TaxableWages = 9000m, Withheld = 120m },
            new() { Code = "futa", TaxableWages = 7000m, Withheld = 42m },
        ],
        UsDeductions = [new() { Kind = UsDeductionKind.Traditional401k, Amount = 300m }],
    };

    [Fact]
    public void YearToDateIncludesThePayEnteredAsEarlierThisYear()
    {
        var (data, run, line) = Sample();
        data.Employees[0].EarlierThisYear = EarlierPay(2026);

        string text = string.Join("\n", UsPayStubPdfRenderer.Lines(data, run, line));

        Assert.Contains("Earlier pay this year | $10,000.00", text);
        Assert.Contains("Gross pay | $1,700.00 | $11,700.00", text);
        Assert.Contains("Traditional 401(k) | $45.00 | $345.00", text);
        Assert.Contains("Federal income tax | $150.00 | $1,050.00", text);

        // The employer pays state unemployment and FUTA, so neither is taken from the employee's pay.
        Assert.Contains("Total taxes | $255.00 | $1,155.00", text);
        Assert.Contains("NET PAY | $1,400.00 | $10,200.00", text);
    }

    [Fact]
    public void ATaxOrDeductionWithAYearToDateAmountButNoneThisPayHasItsOwnRow()
    {
        var (data, run, line) = Sample();
        data.Employees[0].EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 5, 31),
            GrossPay = 10000m,
            UsTaxes = [new() { Code = "state:NJ", TaxableWages = 10000m, Withheld = 800m }],
            UsDeductions = [new() { Kind = UsDeductionKind.Section125Health, Amount = 200m }],
        };
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001",
            PayDate = new DateTime(2026, 6, 19),
            Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeId = "EMP-001", GrossPay = 1000m, NetPay = 950m,
                    Us = new UsPayLine { Taxes = [new() { Code = "local:PA-510101", Name = "Philadelphia", Employee = 50m }] },
                },
            ],
        });

        string text = string.Join("\n", UsPayStubPdfRenderer.Lines(data, run, line));

        Assert.Contains("New Jersey income tax | $0.00 | $800.00", text);
        Assert.Contains("Philadelphia | $0.00 | $50.00", text);
        Assert.Contains("Total taxes | $255.00 | $1,105.00", text);
        Assert.Contains("Traditional 401(k) | $45.00 | $45.00", text);
        Assert.Contains("Section 125 health | $0.00 | $200.00", text);
    }

    [Fact]
    public void EarlierPayFromAnotherYearIsLeftOutOfTheYearToDate()
    {
        var (data, run, line) = Sample();
        data.Employees[0].EarlierThisYear = EarlierPay(2025);

        string text = string.Join("\n", UsPayStubPdfRenderer.Lines(data, run, line));

        Assert.DoesNotContain("Earlier pay this year", text);
        Assert.Contains("Gross pay | $1,700.00 | $1,700.00", text);
        Assert.Contains("NET PAY | $1,400.00 | $1,400.00", text);
    }

    [Fact]
    public void StubListsBothKindsOfTips()
    {
        var (data, run, line) = Sample();
        line.Us!.CardTips = 100m;
        line.Us.CashTips = 50m;

        IReadOnlyList<string> lines = UsPayStubPdfRenderer.Lines(data, run, line);

        Assert.Contains("Card tips | $100.00 | $100.00", lines);
        Assert.Contains("Cash tips (already received) | $50.00 | $50.00", lines);
    }

    [Fact]
    public void TipsFromEarlierInTheYearKeepTheirRows()
    {
        var (data, run, line) = Sample();
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001",
            PayDate = new DateTime(2026, 6, 19),
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { EmployeeId = "EMP-001", GrossPay = 1000m, NetPay = 800m, Us = new UsPayLine { CardTips = 70m, CashTips = 30m } }],
        });

        IReadOnlyList<string> lines = UsPayStubPdfRenderer.Lines(data, run, line);

        Assert.Contains("Card tips | $0.00 | $70.00", lines);
        Assert.Contains("Cash tips (already received) | $0.00 | $30.00", lines);
        // The earlier run's net pay has its cash tips left out already.
        Assert.Contains("NET PAY | $1,400.00 | $2,200.00", lines);
    }

    [Fact]
    public void TakeHomeLeavesOutCashTips()
    {
        var (data, run, line) = Sample();
        line.BasePay = 500m;
        line.GrossPay = 600m;
        line.NetPay = 454.10m;
        line.Us = new UsPayLine
        {
            CashTips = 100m,
            Taxes =
            [
                new() { Code = "SS", Name = "Social Security", Employee = 37.20m },
                new() { Code = "MED", Name = "Medicare", Employee = 8.70m },
            ],
        };

        IReadOnlyList<string> lines = UsPayStubPdfRenderer.Lines(data, run, line);

        Assert.Contains("Gross pay | $600.00 | $600.00", lines);
        Assert.Contains("NET PAY | $454.10 | $454.10", lines);
    }

    [Fact]
    public void NetPayYearToDateLeavesOutTipsFromEarlierThisYear()
    {
        var (data, run, line) = Sample();
        EarlierThisYear earlier = EarlierPay(2026);
        earlier.UsTipsReported = 2000m;
        data.Employees[0].EarlierThisYear = earlier;

        IReadOnlyList<string> lines = UsPayStubPdfRenderer.Lines(data, run, line);

        // 1,400 on this pay, plus 10,000 gross less 2,000 tips, 300 of 401(k) and 900 of tax.
        Assert.Contains("NET PAY | $1,400.00 | $8,200.00", lines);
    }

    [Fact]
    public void StubShowsUncollectedTax()
    {
        var (data, run, line) = Sample();
        line.Us!.Taxes =
        [
            new() { Code = UsTaxCodes.SocialSecurity, Name = "Social Security", TipShortfall = 43.53m },
            new() { Code = UsTaxCodes.Medicare, Name = "Medicare", TipShortfall = 14.50m },
        ];

        List<string> lines = [.. UsPayStubPdfRenderer.Lines(data, run, line)];
        int total = lines.FindIndex(l => l.StartsWith("Total taxes"));

        Assert.Equal("Uncollected Social Security on tips | $43.53", lines[total + 1]);
        Assert.Equal("Uncollected Medicare on tips | $14.50", lines[total + 2]);
    }

    [Fact]
    public void StubWithoutTipsIsUnchanged()
    {
        var (data, run, line) = Sample();

        Assert.Equal(
        [
            "Test Company",
            "1 Main Street",
            "Austin, TX 73301",
            "Dana Smith",
            "9 Oak Lane",
            "Austin, TX 73301",
            "SSN ending 6789",
            "Pay date: 2026-07-03",
            "Period: 2026-06-20 to 2026-07-03",
            "EARNINGS",
            "Regular pay | 80 | $20.00 | $1,600.00 | $1,600.00",
            "Overtime pay | 2 | $30.00 | $60.00 | $60.00",
            "Sick pay | 2 | $20.00 | $40.00 | $40.00",
            "Gross pay | $1,700.00 | $1,700.00",
            "DEDUCTIONS",
            "Traditional 401(k) | $45.00 | $45.00",
            "TAXES",
            "Federal income tax | $150.00 | $150.00",
            "Social Security | $105.00 | $105.00",
            "Total taxes | $255.00 | $255.00",
            "SICK LEAVE",
            "Earned this period | 2.5",
            "Taken this period | 2",
            "Available | 12",
            "NET PAY | $1,400.00 | $1,400.00",
            "US payroll tables US-2026-07",
        ], UsPayStubPdfRenderer.Lines(data, run, line));
    }

    [Fact]
    public void AddressesHaveNoCommaBeforeZip()
    {
        var (data, run, line) = Sample();
        string text = string.Join("\n", UsPayStubPdfRenderer.Lines(data, run, line));

        Assert.Contains("Austin, TX 73301", text);
        Assert.DoesNotContain("TX, 73301", text);
    }

    [Fact]
    public void OvertimeRateComesFromThePay()
    {
        var (data, run, line) = Sample();
        string text = string.Join("\n", UsPayStubPdfRenderer.Lines(data, run, line));

        Assert.Contains("Overtime pay | 2 | $30.00 | $60.00", text);
    }

    [Fact]
    public void FooterNamesTheTablesTheRunUsed()
    {
        var (data, run, line) = Sample();

        Assert.Equal("US payroll tables US-2026-07", UsPayStubPdfRenderer.Lines(data, run, line).Last());
    }

    [Fact]
    public void RenderProducesPdf()
    {
        var (data, run, line) = Sample();
        byte[] bytes = UsPayStubPdfRenderer.Render(data, run, line);

        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));

        string? path = Environment.GetEnvironmentVariable("US_STUB_SAMPLE_PATH");

        if (!string.IsNullOrEmpty(path))
        {
            File.WriteAllBytes(path, bytes);
        }
    }
}
