using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.Tests.Services.Payroll.India.Rates;

internal static class IndiaRateTestData
{
    public static IndiaPayrollRateTable Table(string id = "IN-2098-99", int revision = 1, params string[] states)
    {
        int start = int.Parse(id[3..7]);
        var table = new IndiaPayrollRateTable
        {
            EditionId = id,
            Revision = revision,
            FormatVersion = IndiaPayrollRateTable.CurrentFormatVersion,
            EffectiveFrom = new DateTime(start, 4, 1),
            EffectiveTo = new DateTime(start + 1, 3, 31),
            IncomeTax = IndiaTaxTestData.IncomeTax(),
            ProvidentFund = ProvidentFund(start),
            Esi = Esi(),
            Wages = Wages(),
            Leaving = Leaving(),
        };
        foreach (string state in states)
        {
            table.ProfessionalTax[state] = [Pt(state)];
        }

        return table;
    }

    /// <summary>A valid Professional Tax version: nil up to 10,000 a month, then 200.</summary>
    public static IndiaProfessionalTaxRates Pt(string state, DateTime? from = null) => new()
    {
        State = state,
        EffectiveFrom = from,
        Shape = IndiaPtShape.MonthlyBands,
        Bands = [new IndiaPtBand { UpTo = 10_000m, Amount = 0m }, new IndiaPtBand { Amount = 200m }],
        Sources = [Source()],
        Dues = [new IndiaLevyDue { Task = IndiaDueTask.PayAndFile, Form = "Form 5", MonthsAfter = 1, Day = 15, Sources = [Source()] }],
    };

    /// <summary>A valid Labour Welfare Fund version: 25 and 75 from June and December pay.</summary>
    public static IndiaLabourWelfareFundRates Lwf(string state, DateTime? from = null) => new()
    {
        State = state,
        EffectiveFrom = from,
        Shape = IndiaLwfShape.HalfYearlyFlat,
        Employee = 25m,
        Employer = 75m,
        DeductionMonths = [6, 12],
        Sources = [Source()],
        Dues = [new IndiaLevyDue { Task = IndiaDueTask.Pay, PeriodEndMonths = [6, 12], MonthsAfter = 1, Day = 14, Sources = [Source()] }],
    };

    public static IndiaStateSource Source() => new() { Title = "State notification", Url = "https://example.gov.in/notification.pdf" };

    /// <summary>The 2026-27 PF figures moved to the edition's year: a ₹15,000 ceiling, then ₹25,000 from 17 September.</summary>
    public static IndiaProvidentFundRates ProvidentFund(int start = 2026) => new()
    {
        EmployeeRate = 0.12m,
        EmployerRate = 0.12m,
        PensionRate = 0.0833m,
        EdliRate = 0.005m,
        AdminRate = 0.005m,
        AdminMinimum = 500m,
        PensionEndAge = 58,
        WageCeilings =
        [
            new IndiaDatedAmount { From = new DateTime(start, 4, 1), Amount = 15_000m },
            new IndiaDatedAmount { From = new DateTime(start, 9, 17), Amount = 25_000m },
        ],
    };

    public static IndiaEsiRates Esi() => new()
    {
        EmployeeRate = 0.0075m,
        EmployerRate = 0.0325m,
        WageCeiling = 21_000m,
        DisabilityWageCeiling = 25_000m,
        NoEmployeeShareDailyWage = 176m,
        PeriodStartMonths = [4, 10],
    };

    /// <summary>The 2026-27 bonus, gratuity and final pay figures.</summary>
    public static IndiaLeavingRules Leaving() => new()
    {
        BonusWageCeiling = 21_000m,
        BonusCalculationCeiling = 7_000m,
        BonusMinimumDays = 30,
        BonusMinimumPercent = 8.333333m,
        BonusMaximumPercent = 20m,
        BonusPayWithinMonths = 8,
        BonusRequiredAtStaff = 20,
        GratuityDaysPerYear = 15m,
        GratuityDaysPerMonth = 26m,
        GratuityMinimumYears = 5,
        GratuityFixedTermYears = 1,
        GratuityCeiling = 20_00_000m,
        GratuityPayWithinDays = 30,
        GratuityRequiredAtStaff = 10,
        FinalPayWorkingDays = 2,
        MonthlyPayByDay = 7,
        LeaveDaysPerMonth = 26m,
        NoticeDaysPerMonth = 30m,
        RetrenchmentDaysPerYear = 15m,
        RetrenchmentDaysPerMonth = 30m,
        RetrenchmentMinimumYears = 1,
        RetrenchmentAverageMonths = 3,
        ReskillingFundDays = 15m,
        GratuityTaxFreeLimit = 20_00_000m,
        LeaveTaxFreeLimit = 25_00_000m,
        LeaveTaxFreeDaysPerYear = 30m,
        LeaveTaxFreeMonths = 10,
        RetrenchmentTaxFreeLimit = 5_00_000m,
    };

    public static IndiaWageRules Wages() => new()
    {
        ExcludedShareLimit = 0.5m,
        OvertimeMultiplier = 2m,
        OvertimeDaysPerMonth = 26m,
        OvertimeHoursPerDay = 8m,
    };

    public static byte[] Bytes(IndiaPayrollRateTable table) => IndiaRateFile.Write(table);

    public static Func<IEnumerable<(string Name, Func<Stream?> Open)>> Embedded(params IndiaPayrollRateTable[] tables) =>
        () => tables.Select(t => (IndiaPayrollRateService.ResourcePrefix + t.EditionId + ".json.gz", (Func<Stream?>)(() => new MemoryStream(Bytes(t)))));
}
