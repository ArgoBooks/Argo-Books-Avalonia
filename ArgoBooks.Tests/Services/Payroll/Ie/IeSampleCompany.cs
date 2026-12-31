using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Corrib Bakehouse Limited from design section 3: six staff with their RPNs and AEPN entries as imported on Friday 29 January 2027, and its January pay runs.</summary>
internal static class IeSampleCompany
{
    public const string AoifeId = "EMP-AOIFE";
    public const string CianId = "EMP-CIAN";
    public const string SiobhanId = "EMP-SIOBHAN";
    public const string DarraghId = "EMP-DARRAGH";
    public const string TomasId = "EMP-TOMAS";
    public const string NiamhId = "EMP-NIAMH";
    public const string CianPrsaId = "PEN-CIAN-PRSA";

    public static readonly DateTime RpnImported = new(2027, 1, 29, 8, 40, 0);
    public static readonly DateTime AepnDownloaded = new(2027, 1, 29, 8, 45, 0);
    public static readonly DateTime January29 = new(2027, 1, 29);

    /// <summary>The Fridays of weeks 1 to 5; week 1's pay was released on Thursday 31 December and is reported on the bank holiday.</summary>
    public static readonly DateTime[] WeeklyPayDates = [new(2027, 1, 1), new(2027, 1, 8), new(2027, 1, 15), new(2027, 1, 22), January29];

    public static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Ireland";
        data.Settings.Localization.Currency = "EUR";
        data.Settings.Company.IePayroll = new IePayrollSetup
        {
            EmployerRegistrationNumber = "1234567FA",
            PayDays =
            [
                new IePayDays { Frequency = PayFrequency.Weekly, On = true, Weekday = DayOfWeek.Friday },
                new IePayDays { Frequency = PayFrequency.Monthly, On = true, MonthlyRule = IeMonthlyPayDay.LastFriday },
            ],
        };
        data.IePayrollFilings = new IePayrollFilingRecords
        {
            RpnImports = [new IeRpnImport { ImportedAt = RpnImported, FileName = "RPN-1234567FA-2027.json", TaxYear = 2027, Rpns = 5, Matched = 5 }],
            AepnImports = [new IeAepnImport { ImportedAt = AepnDownloaded, FileName = "AEPN-1234567FA.json", Entries = 2, Matched = 2 }],
        };
        data.Employees.AddRange([Aoife(), Cian(), Siobhan(), Darragh(), Tomas(), Niamh()]);
        return data;
    }

    public static Employee Employee(CompanyData data, string id) => data.Employees.Single(e => e.Id == id);

    /// <summary>A cumulative RPN at 2027's single person figures with ordinary USC, nothing from earlier employments.</summary>
    public static IeRpn Rpn(string number, string ppsn, string employmentId, IeTaxBasis basis = IeTaxBasis.Cumulative, decimal lpt = 0m, DateTime? importedAt = null)
    {
        IeRpn rpn = IeTaxTestRpns.Rpn(basis);
        rpn.RpnNumber = number;
        rpn.Ppsn = ppsn;
        rpn.EmploymentId = employmentId;
        rpn.LptToDeduct = lpt;
        rpn.ImportedAt = importedAt ?? RpnImported;
        rpn.SourceFileName = "RPN-1234567FA-2027.json";
        return rpn;
    }

    /// <summary>Runs weeks 1 to 5, each with Darragh's 24 hours, approving each one.</summary>
    public static List<PayRun> RunWeeks(IePayrollService service, CompanyData data, int weeks = 5)
    {
        var runs = new List<PayRun>();
        foreach (DateTime payDate in WeeklyPayDates.Take(weeks))
            runs.Add(Approve(service, data, Weekly(service, data, payDate)));
        return runs;
    }

    /// <summary>A weekly draft with Darragh's 24 hours typed in.</summary>
    public static PayRun Weekly(IePayrollService service, CompanyData data, DateTime payDate)
    {
        PayRun run = service.CreateDraft(data, PayFrequency.Weekly, payDate)!;
        if (run.Lines.FirstOrDefault(l => l.EmployeeId == DarraghId)?.Ie is { } darragh)
        {
            darragh.Hours = 24m;
            service.Recalculate(data, run);
        }

        return run;
    }

    public static PayRun January(IePayrollService service, CompanyData data) => Approve(service, data, service.CreateDraft(data, PayFrequency.Monthly, January29)!);

    public static PayRun Approve(IePayrollService service, CompanyData data, PayRun run)
    {
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);
        return run;
    }

    private static Employee Aoife()
    {
        Employee aoife = IePayStaff.Aoife();
        IeEmployee ie = aoife.Ie!;
        Identify(ie, "0000001B", "1");
        ie.JobTitle = "Managing director";
        ie.PrsiClass = IePrsiClass.S;
        ie.Rpn = Rpn("3", ie.Ppsn, ie.EmploymentId);
        ie.CompanyCar = new IeCompanyCar
        {
            Fuel = IeCarFuel.BatteryElectric,
            Co2GramsPerKm = 0,
            OriginalMarketValue = 42_000m,
            AvailableFrom = new DateTime(2027, 1, 1),
            BusinessKm = IeBusinessKm.UpTo26000,
        };
        return aoife;
    }

    private static Employee Cian()
    {
        Employee cian = IePayStaff.Cian();
        IeEmployee ie = cian.Ie!;
        Identify(ie, "0000002D", "2");
        ie.JobTitle = "Head baker";
        ie.Rpn = Rpn("5", ie.Ppsn, ie.EmploymentId, lpt: 540m);
        ie.Pensions =
        [
            new IePension
            {
                Id = CianPrsaId,
                Type = IePensionType.Prsa,
                Provider = "Galway Bay PRSA",
                TracingNumber = "PB123456",
                EmployeeKind = IeAmountKind.Percent,
                EmployeeAmount = 5m,
                EmployerKind = IeAmountKind.Percent,
                EmployerAmount = 3m,
            },
        ];
        return cian;
    }

    private static Employee Siobhan()
    {
        Employee siobhan = IePayStaff.Siobhan();
        IeEmployee ie = siobhan.Ie!;
        Identify(ie, "0000003F", "4");
        ie.JobTitle = "Baker";
        ie.Rpn = Rpn("2", ie.Ppsn, ie.EmploymentId);
        ie.Aepn = Aepn("AE1000003", ie, new DateTime(2026, 1, 1));
        return siobhan;
    }

    private static Employee Darragh()
    {
        Employee darragh = IePayStaff.Darragh();
        IeEmployee ie = darragh.Ie!;
        Identify(ie, "0000004H", "7");
        ie.JobTitle = "Counter staff";
        ie.Rpn = Rpn("1", ie.Ppsn, ie.EmploymentId, IeTaxBasis.Week1);
        return darragh;
    }

    private static Employee Tomas()
    {
        Employee tomas = IePayStaff.Tomas();
        IeEmployee ie = tomas.Ie!;
        Identify(ie, "1234567T", "5");
        ie.JobTitle = "Delivery driver";
        ie.Rpn = Rpn("4", ie.Ppsn, ie.EmploymentId);
        ie.Aepn = Aepn("AE1000005", ie, new DateTime(2026, 7, 1));
        return tomas;
    }

    private static Employee Niamh()
    {
        Employee niamh = IePayStaff.Niamh();
        IeEmployee ie = niamh.Ie!;
        Identify(ie, "0000009R", "8");
        ie.JobTitle = "Pastry chef";
        return niamh;
    }

    private static void Identify(IeEmployee ie, string ppsn, string employmentId)
    {
        ie.Ppsn = ppsn;
        ie.EmploymentId = employmentId;
    }

    private static IeAepnEntry Aepn(string number, IeEmployee ie, DateTime enrolled) => new()
    {
        AepnNumber = number,
        Ppsn = ie.Ppsn,
        EmploymentId = ie.EmploymentId,
        EnrolmentDate = enrolled,
        Status = "ENROLLED",
        EmployeeRate = 1.5m,
        EmployerRate = 1.5m,
        DownloadedAt = AepnDownloaded,
    };
}
