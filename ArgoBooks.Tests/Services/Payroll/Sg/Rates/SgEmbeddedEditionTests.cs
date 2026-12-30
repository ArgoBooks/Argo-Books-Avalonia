using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg.Rates;

/// <summary>The editions built into the app, read through the service the app shares, give the figures the wave 1 tests check against their typed-in rates.</summary>
public class SgEmbeddedEditionTests
{
    private static SgPayrollRateTable Edition(int year) =>
        SgPayrollRateService.Shared.GetEmbedded($"SG-{year}") ?? throw new Xunit.Sdk.XunitException($"No built-in SG-{year} edition.");

    private static decimal D(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    private static SgEmployee Citizen(DateTime born) => new() { Citizenship = SgCitizenship.Citizen, DateOfBirth = born };

    private static readonly Dictionary<string, SgEmployee> Staff = new()
    {
        ["Farah"] = Citizen(new DateTime(1978, 3, 14)),
        ["Tan"] = Citizen(new DateTime(1980, 6, 2)),
        ["Nurul"] = Citizen(new DateTime(1988, 9, 21)),
        ["Arjun"] = Citizen(new DateTime(1966, 11, 20)),
        ["Daniel"] = Citizen(new DateTime(2004, 2, 9)),
        ["Chen"] = new()
        {
            Citizenship = SgCitizenship.PermanentResident,
            PrSince = new DateTime(2025, 8, 10),
            PrRates = SgPrRates.Graduated,
            DateOfBirth = new DateTime(1990, 3, 3),
        },
    };

    [Theory]
    [InlineData(2026)]
    [InlineData(2027)]
    public void TheBuiltInEditionLoadsThroughTheSharedServiceWithNoProblems(int year)
    {
        SgPayrollRateTable edition = Edition(year);

        Assert.Equal($"SG-{year}", edition.EditionId);
        Assert.Equal(new DateTime(year, 1, 1), edition.EffectiveFrom);
        Assert.Equal(new DateTime(year, 12, 31), edition.EffectiveTo);
        Assert.Equal($"SG-{year}", SgPayrollRateService.Shared.GetForDate(new DateTime(year, 6, 15))?.EditionId);
        Assert.Empty(SgPayrollRateValidator.Problems(edition));
    }

    [Theory]
    [InlineData(2026, "12.5", "12.5")]
    [InlineData(2027, "13", "13")]
    public void Table1Above60To65(int year, string employer, string employee)
    {
        SgCpfBand band = Edition(year).Cpf.Tables.Single(t => t.Id == "1").Bands.Single(b => b.Label == "Above 60 to 65");

        Assert.Equal(D(employer), band.Employer);
        Assert.Equal(D(employee), band.Employee);
    }

    [Theory]
    [InlineData(2026)]
    [InlineData(2027)]
    public void TheHolidaysAreMomsElevenOnMomsDates(int year)
    {
        List<SgPublicHoliday> holidays = Edition(year).Holidays;

        Assert.Equal(11, holidays.Count);
        Assert.Equal(SgWorkCalendarTests.Holidays(year).Select(h => (h.Date, h.Name)), holidays.Select(h => (h.Date, h.Name)));
    }

    // SgCpfTests: the band examples of design 10.1.
    [Theory]
    [InlineData(2026, 0, "50.00", 0, 0, 0)]
    [InlineData(2026, 0, "50.01", 9, 0, 9)]
    [InlineData(2026, 0, "600", 162, 60, 102)]
    [InlineData(2026, 0, "750", 278, 150, 128)]
    [InlineData(2026, 55, "700", 220, 108, 112)]
    [InlineData(2027, 55, "700", 230, 114, 116)]
    [InlineData(2026, 60, "633.33", 129, 49, 80)]
    [InlineData(2027, 60, "633.33", 134, 51, 83)]
    [InlineData(2026, 65, "600", 77, 22, 55)]
    [InlineData(2026, 70, "700", 83, 30, 53)]
    [InlineData(2026, 0, "5123.45", 1_896, 1_024, 872)]
    [InlineData(2027, 60, "8000", 2_080, 1_040, 1_040)]
    public void CpfBandExamples(int year, int ageAbove, string wages, int total, int employee, int employer)
    {
        SgCpfRates cpf = Edition(year).Cpf;
        SgCpfBand band = cpf.Tables.Single(t => t.Id == "1").Bands.Single(b => b.AgeAbove == ageAbove);

        SgCpfAmount result = SgCpf.Contribution(cpf, new SgCpfRate("1", band.Label, band.Employer, band.Employee, band.PhaseIn), D(wages), 0m, 0m);

        Assert.Equal((total, employee, employer), ((int)result.Total, (int)result.Employee, (int)result.Employer));
    }

    // SgCpfTests: the sample staff's CPF in design 3.2 and 3.3, Arjun in January 2027, and Chen's 1st PR year months (SG1's finding 3).
    [Theory]
    [InlineData("Farah", 2026, 12, "9000", "9000", "88000", 5_180, 2_800, "1", "55 and below")]
    [InlineData("Tan", 2026, 12, "5200", "5200", "57200", 3_848, 2_080, "1", "55 and below")]
    [InlineData("Nurul", 2026, 12, "3350", "3200", "36850", 2_424, 1_310, "1", "55 and below")]
    [InlineData("Arjun", 2026, 10, "2400", "0", "0", 816, 432, "1", "Above 55 to 60")]
    [InlineData("Arjun", 2026, 12, "2588.90", "2400", "26400", 1_247, 623, "1", "Above 60 to 65")]
    [InlineData("Arjun", 2027, 1, "2400", "0", "0", 624, 312, "1", "Above 60 to 65")]
    [InlineData("Chen", 2026, 8, "4000", "0", "0", 360, 200, "2", "55 and below")]
    [InlineData("Chen", 2026, 10, "4000", "0", "0", 960, 600, "3", "55 and below")]
    [InlineData("Chen", 2026, 12, "4000", "0", "0", 960, 600, "3", "55 and below")]
    [InlineData("Daniel", 2026, 12, "1200", "0", "0", 444, 240, "1", "55 and below")]
    public void TheSampleStaffsCpf(string who, int year, int month, string ow, string aw, string owSubjectEarlier, int total, int employee, string table, string band)
    {
        SgCpfRates cpf = Edition(year).Cpf;
        var wageMonth = new DateTime(year, month, 1);
        SgCpfRate rate = SgCpfTables.RateFor(cpf, Staff[who], wageMonth) ?? throw new Xunit.Sdk.XunitException("No CPF rate.");
        decimal left = SgAwCeiling.Estimate(cpf, D(owSubjectEarlier), Math.Min(D(ow), cpf.OwCeiling), 13 - month, 0m);

        SgCpfAmount result = SgCpf.Contribution(cpf, rate, D(ow), D(aw), left);

        Assert.Equal((table, band), (rate.TableId, rate.Band));
        Assert.Equal((total, employee), ((int)result.Total, (int)result.Employee));
    }

    // SgCpfTablesTests: which table a permanent resident's month uses.
    [Theory]
    [InlineData(2026, 8, "2")]
    [InlineData(2026, 9, "3")]
    [InlineData(2027, 8, "3")]
    [InlineData(2027, 9, "1")]
    public void ChensTableByMonth(int year, int month, string table)
    {
        Assert.Equal(table, SgCpfTables.RateFor(Edition(year).Cpf, Staff["Chen"], new DateTime(year, month, 1))?.TableId);
    }

    // SgAwCeilingTests: the estimates in CPF Board's AW ceiling examples.
    [Theory]
    [InlineData("0", "9000", 12, "0", "6000")]
    [InlineData("0", "4500", 12, "0", "48000")]
    [InlineData("9000", "4500", 10, "5000", "43000")]
    [InlineData("8000", "10000", 11, "2850.60", "3149.40")]
    [InlineData("3000", "500", 6, "95900", "100")]
    [InlineData("88000", "8000", 1, "0", "6000")]
    public void AwCeilingEstimates(string owSubjectEarlier, string owThisMonth, int monthsLeft, string awSubjectEarlier, string left)
    {
        Assert.Equal(D(left), SgAwCeiling.Estimate(Edition(2026).Cpf, D(owSubjectEarlier), D(owThisMonth), monthsLeft, D(awSubjectEarlier)));
    }

    // SgSdlTests: the SDL rows of design 10.1.
    [Theory]
    [InlineData("609.50", "2.00")]
    [InlineData("2000", "5.00")]
    [InlineData("4500", "11.25")]
    [InlineData("4502.03", "11.25")]
    [InlineData("10000", "11.25")]
    [InlineData("150.80", "2.00")]
    [InlineData("2003", "5.01")]
    [InlineData("3350", "8.38")]
    [InlineData("2345.67", "5.86")]
    [InlineData("0", "0")]
    public void SdlRows(string wages, string levy)
    {
        Assert.Equal(D(levy), SgSdl.ForEmployee(Edition(2026).Sdl, D(wages)));
    }

    [Fact]
    public void TheSampleMonthsSdlTotals()
    {
        SgSdlRates sdl = Edition(2026).Sdl;

        Assert.Equal(54.38m, SgFundTestRates.Staff.Values.Sum(s => SgSdl.ForEmployee(sdl, s.October)));
        Assert.Equal(63.55m, SgFundTestRates.Staff.Values.Sum(s => SgSdl.ForEmployee(sdl, s.December)));
    }

    // SgFundsTests: the fund rows of design 10.1.
    [Theory]
    [InlineData(SgFund.Cdac, "2000", "0.50", "0")]
    [InlineData(SgFund.Cdac, "2000.01", "1.00", "0")]
    [InlineData(SgFund.Ecf, "1000", "2.00", "0")]
    [InlineData(SgFund.Ecf, "10000.01", "20.00", "0")]
    [InlineData(SgFund.Mbmf, "1000", "3.00", "1.25")]
    [InlineData(SgFund.Mbmf, "10000.01", "26.00", "8.50")]
    [InlineData(SgFund.Sinda, "15000.01", "30.00", "0")]
    public void FundRows(SgFund fund, string wages, string amount, string mendaki)
    {
        SgEmployee payer = fund switch
        {
            SgFund.Cdac => SgFundTestRates.Person("S8023456B", SgCitizenship.Citizen, SgRace.Chinese),
            SgFund.Ecf => SgFundTestRates.Person("T0412345F", SgCitizenship.Citizen, SgRace.Eurasian),
            SgFund.Mbmf => SgFundTestRates.Person("S7812345A", SgCitizenship.Citizen, SgRace.Malay, muslim: true),
            _ => SgFundTestRates.Person("S6612345F", SgCitizenship.Citizen, SgRace.Indian),
        };

        SgFundAmount result = Assert.Single(SgFunds.For(Edition(2026).Funds, payer, D(wages)));

        Assert.Equal((fund, D(amount), D(mendaki)), (result.Fund, result.Amount, result.Mendaki));
    }

    [Fact]
    public void TheSampleMonthsFundTotals()
    {
        SgFundRates funds = Edition(2026).Funds;
        List<SgFundAmount> december = SgFundTestRates.Staff.Values.SelectMany(s => SgFunds.For(funds, s.Sg, s.December)).ToList();

        Assert.Equal(56.00m, SgFundTestRates.Staff.Values.SelectMany(s => SgFunds.For(funds, s.Sg, s.October)).Sum(f => f.Amount));
        Assert.Equal(72.00m, december.Sum(f => f.Amount));
        Assert.Equal(6.50m, december.Where(f => f.AgencyId == SgAgencies.Muis).Sum(f => f.Amount));
    }

    // SgEmploymentActTests: MOM's overtime examples and Arjun's and Rizal's December.
    [Theory]
    [MemberData(nameof(SgEmploymentActTests.OvertimeCases), MemberType = typeof(SgEmploymentActTests))]
    public void Overtime(decimal basic, bool workman, decimal hours, decimal hourlyBasic, decimal pay)
    {
        SgEmploymentActRates ea = Edition(2026).EmploymentAct;

        decimal hourly = SgEmploymentAct.HourlyBasic(ea, basic, workman);

        Assert.Equal((hourlyBasic, pay), (hourly, SgEmploymentAct.OvertimePay(ea, hourly, hours)));
    }

    // SgWorkCalendarTests: MOM's working days table for every month of 2026 and 2027.
    [Theory]
    [MemberData(nameof(SgWorkCalendarTests.MomTable), MemberType = typeof(SgWorkCalendarTests))]
    public void WorkingDays(int year, int month, decimal fiveDays, decimal fiveAndHalfDays, decimal sixDays)
    {
        var wageMonth = new DateTime(year, month, 1);
        List<SgPublicHoliday> holidays = Edition(year).Holidays;

        Assert.Equal(fiveDays, SgWorkCalendar.WorkingDays(SgWorkWeek.FiveDays, DayOfWeek.Sunday, wageMonth, holidays));
        Assert.Equal(fiveAndHalfDays, SgWorkCalendar.WorkingDays(SgWorkWeek.FiveAndHalfDays, DayOfWeek.Sunday, wageMonth, holidays));
        Assert.Equal(sixDays, SgWorkCalendar.WorkingDays(SgWorkWeek.SixDays, DayOfWeek.Sunday, wageMonth, holidays));
    }

    [Fact]
    public void TheHolidaysMoveOffTheRestDay()
    {
        List<SgPublicHoliday> holidays2026 = Edition(2026).Holidays;
        List<SgPublicHoliday> holidays2027 = Edition(2027).Holidays;

        Assert.True(SgWorkCalendar.IsHoliday(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 8, 10), holidays2026));
        Assert.True(SgWorkCalendar.IsHoliday(SgWorkWeek.SixDays, DayOfWeek.Sunday, new DateTime(2027, 2, 8), holidays2027));
        Assert.Equal(23m, SgWorkCalendar.WorkingDaysBetween(SgWorkWeek.SixDays, DayOfWeek.Sunday, new DateTime(2027, 2, 1), new DateTime(2027, 2, 26), holidays2027));
        Assert.Equal(new DateTime(2026, 12, 31), SgWorkCalendar.LastWorkingDay(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 12, 1), holidays2026));
    }

    // SgDueDaysTests: CPF due dates for every wage month of 2026 and 2027.
    [Theory]
    [InlineData(2026, 1, "2026-02-16")]
    [InlineData(2026, 2, "2026-03-16")]
    [InlineData(2026, 3, "2026-04-14")]
    [InlineData(2026, 4, "2026-05-14")]
    [InlineData(2026, 5, "2026-06-15")]
    [InlineData(2026, 6, "2026-07-14")]
    [InlineData(2026, 7, "2026-08-14")]
    [InlineData(2026, 8, "2026-09-14")]
    [InlineData(2026, 9, "2026-10-14")]
    [InlineData(2026, 10, "2026-11-16")]
    [InlineData(2026, 11, "2026-12-14")]
    [InlineData(2026, 12, "2027-01-14")]
    [InlineData(2027, 1, "2027-02-15")]
    [InlineData(2027, 2, "2027-03-15")]
    [InlineData(2027, 3, "2027-04-14")]
    [InlineData(2027, 4, "2027-05-14")]
    [InlineData(2027, 5, "2027-06-14")]
    [InlineData(2027, 6, "2027-07-14")]
    [InlineData(2027, 7, "2027-08-16")]
    [InlineData(2027, 8, "2027-09-14")]
    [InlineData(2027, 9, "2027-10-14")]
    [InlineData(2027, 10, "2027-11-15")]
    [InlineData(2027, 11, "2027-12-14")]
    [InlineData(2027, 12, "2028-01-14")]
    public void CpfDueDates(int year, int month, string due)
    {
        List<SgPublicHoliday> holidays = [.. Edition(2026).Holidays, .. Edition(2027).Holidays];

        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture), SgDueDays.CpfDue(Edition(year).Cpf, new DateTime(year, month, 1), holidays));
    }

    [Fact]
    public void LateInterest()
    {
        List<SgPublicHoliday> holidays = [.. Edition(2026).Holidays, .. Edition(2027).Holidays];
        SgCpfRates cpf = Edition(2026).Cpf;

        Assert.Equal(28m, SgDueDays.LateInterest(cpf, 3_000m, new DateTime(2026, 10, 1), new DateTime(2026, 11, 20), holidays));
        Assert.Equal(129m, SgDueDays.LateInterest(cpf, 14_103m, new DateTime(2026, 12, 1), new DateTime(2027, 1, 20), holidays));
        Assert.Equal(5m, SgDueDays.LateInterest(cpf, 100m, new DateTime(2026, 12, 1), new DateTime(2027, 1, 20), holidays));
    }
}
