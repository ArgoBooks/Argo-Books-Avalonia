using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Tests.Services.Payroll.Ie;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Corrib Bakehouse (design section 3) for the Irish pages and windows: its six staff, and January 2027's five weekly runs and monthly run with the design's totals.</summary>
internal static class IeSampleCompany
{
    internal static readonly DateTime AsOf = new(2027, 1, 29);

    internal static void Fill(CompanyData data, bool withRuns = true)
    {
        data.Settings.Company.Name = "Corrib Bakehouse Limited";
        data.Settings.Company.Country = "Ireland";
        data.Settings.Localization.Currency = "EUR";
        data.Settings.Company.IePayroll = new IePayrollSetup { EmployerRegistrationNumber = "1234567FA" };

        data.Employees.AddRange(
        [
            Staff(IePayStaff.Aoife(), "0000001B", "Managing director"),
            Staff(IePayStaff.Cian(), "0000002D", "Head baker"),
            Staff(IePayStaff.Siobhan(), "0000003F", "Baker"),
            Staff(IePayStaff.Darragh(), "0000004H", "Counter staff"),
            Staff(IePayStaff.Tomas(), "1234567T", "Delivery driver"),
            Staff(IePayStaff.Niamh(), string.Empty, "Pastry chef"),
        ]);

        if (!withRuns)
            return;

        for (int week = 1; week <= 4; week++)
        {
            bool odd = week % 2 == 1;
            decimal net = odd ? 1_403.25m : 1_403.26m;
            decimal revenue = odd ? 319.98m : 319.97m;
            data.PayRuns.Add(Run($"PR-IE-{week}", new DateTime(2027, 1, 1).AddDays(7 * (week - 1)),
                Line("EMP-SIOBHAN", "Siobhán Walsh", PayFrequency.Weekly, week, 650.00m, 553.50m, 160.85m, mff: 9.75m),
                Line("EMP-DARRAGH", "Darragh O'Connor", PayFrequency.Weekly, week, 372.00m, 360.51m, 45.53m),
                Line("EMP-TOMAS", "Tomás Byrne", PayFrequency.Weekly, week, 560.00m, net - 914.01m, revenue - 206.38m, mff: 8.40m)));
        }

        data.PayRuns.Add(Run("PR-IE-5", AsOf,
            Line("EMP-SIOBHAN", "Siobhán Walsh", PayFrequency.Weekly, 5, 650.00m, 553.50m, 160.85m, mff: 9.75m),
            Line("EMP-DARRAGH", "Darragh O'Connor", PayFrequency.Weekly, 5, 372.00m, 360.51m, 45.53m),
            Line("EMP-TOMAS", "Tomás Byrne", PayFrequency.Weekly, 5, 896.00m, 744.05m, 220.49m, mff: 13.44m)));

        PayRunLine cian = Line("EMP-CIAN", "Cian Murphy", PayFrequency.Monthly, 1, 3_750.00m, 2_923.80m, 1_066.20m);
        cian.Ie!.Statutory.Add(new PayrollStatutoryLine
        {
            Code = "PRSA", Name = "PRSA", AgencyId = IeAgencies.Pension("prsa"), AgencyName = "Pension provider", Employee = 187.50m, Employer = 112.50m,
        });
        data.PayRuns.Add(Run("PR-IE-6", AsOf,
            Line("EMP-AOIFE", "Aoife Brennan", PayFrequency.Monthly, 1, 5_337.50m, 3_642.12m, 1_357.88m),
            cian,
            Line("EMP-NIAMH", "Niamh Kelly", PayFrequency.Monthly, 1, 2_142.86m, 1_449.65m, 889.28m)));

        data.IePayrollFilings = new IePayrollFilingRecords
        {
            Submissions = [.. Enumerable.Range(1, 4).Select(week => new IeSubmission
            {
                RunId = $"PR-IE-{week}",
                SubmissionId = $"S{week}",
                MadeAt = new DateTime(2027, 1, 1).AddDays(7 * (week - 1)),
                Status = IeSubmissionStatus.Completed,
            })],
        };
    }

    private static Employee Staff(Employee employee, string ppsn, string job)
    {
        employee.Ie!.Ppsn = ppsn;
        employee.Ie.JobTitle = job;
        return employee;
    }

    private static PayRun Run(string id, DateTime payDate, params PayRunLine[] lines)
    {
        var run = new PayRun
        {
            Id = id,
            PayDate = payDate,
            PeriodStart = payDate.AddDays(-6),
            PeriodEnd = payDate,
            Status = PayRunStatus.Approved,
            RateEditionId = "IE-2027",
        };
        run.Lines.AddRange(lines);
        return run;
    }

    private static PayRunLine Line(string id, string name, PayFrequency frequency, int period, decimal gross, decimal net, decimal revenue, decimal mff = 0m) => new()
    {
        EmployeeId = id,
        EmployeeName = name,
        GrossPay = gross,
        NetPay = net,
        Ie = new IePayLine
        {
            Frequency = frequency,
            TaxYear = 2027,
            PeriodNumber = period,
            GrossPay = gross,
            CashPay = gross,
            NetPay = net,
            Statutory =
            [
                new PayrollStatutoryLine { Code = "PAYE", Name = "Income tax, USC and PRSI", AgencyId = IeAgencies.Revenue, AgencyName = "Revenue", Employee = revenue },
                .. mff == 0m
                    ? Array.Empty<PayrollStatutoryLine>()
                    : new[] { new PayrollStatutoryLine { Code = "MFF", Name = "MyFutureFund", AgencyId = IeAgencies.Naersa, AgencyName = "NAERSA", Employee = mff, Employer = mff } },
            ],
        },
    };
}
