using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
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
            RateEditionId = "US-SAMPLE",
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
    public void FooterCarriesTheSharedSampleNote()
    {
        var (data, run, line) = Sample();

        Assert.Equal($"US sample edition. {UsSample.Note}", UsPayStubPdfRenderer.Lines(data, run, line).Last());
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
