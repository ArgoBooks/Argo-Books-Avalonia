using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>The 2027 Irish edition built in code from the official sources, so the engine is tested without the edition built into the app.</summary>
internal static class IeTestRates
{
    private static readonly DateTime Checked = new(2026, 12, 31);

    private const string Tdm35A = "https://www.revenue.ie/en/tax-professionals/tdm/income-tax-capital-gains-tax-corporation-tax/part-42/42-04-35a.pdf";
    private const string EmployerNotice = "https://www.revenue.ie/en/employing-people/employers-notices/2026/employer-notice.pdf";
    private const string FinanceBill = "https://data.oireachtas.ie/ie/oireachtas/bill/2026/98/eng/ver_c/b98c26d.pdf";
    private const string SocialWelfareBill = "https://data.oireachtas.ie/ie/oireachtas/bill/2026/105/eng/initiated/b10526d.pdf";
    private const string Sw14 = "https://assets.gov.ie/static/documents/cb168977/PRSI_C20260116_Contribution_Rates_and_User_Guide_-_SW_14_-_English_Version_-_January_2026_.pdf-web.pdf";
    private const string CarBenefit = "https://www.revenue.ie/en/employing-people/benefit-in-kind-for-employers/private-use-company-cars/";

    /// <summary>A fresh copy of the whole 2027 edition on every call, so a test can change it freely.</summary>
    public static IePayrollRateTable Edition2027() => new()
    {
        EditionId = "IE-2027",
        Revision = 1,
        FormatVersion = IePayrollRateTable.CurrentFormatVersion,
        EffectiveFrom = new DateTime(2027, 1, 1),
        EffectiveTo = new DateTime(2027, 12, 31),
        CheckedOn = Checked,
        Sources =
        [
            Source("Finance (No. 2) Act 2026, signed 22 December 2026", "https://president.ie/media-library/news-releases/president-connolly-signs-the-finance-no-2-bill-2026"),
            Source("Social Welfare Act 2026, signed 23 December 2026", "https://president.ie/media-library/news-releases/president-connolly-signs-the-social-welfare-bill-2026"),
            Source("Budget 2027 tax policy changes", "https://assets.gov.ie/static/documents/c6792805/20261012_Budget_2027_Tax_Policy_Changes_Book.pdf"),
        ],
        IncomeTax = IncomeTax(),
        Usc = Usc(),
        Prsi = Prsi(),
        MyFutureFund = MyFutureFund(),
        Benefits = Benefits(),
        Pensions = Pensions(),
        Wages = Wages(),
        Holidays = Holidays(),
        HolidaySources =
        [
            Source("The ten public holidays of 2027", "https://www.citizensinformation.ie/en/employment/employment-rights-and-conditions/leave-and-holidays/public-holidays/"),
        ],
        Deadlines = Deadlines(),
    };

    private static IeIncomeTaxRates IncomeTax() => new()
    {
        StandardRatePercent = 20m,
        HigherRatePercent = 40m,
        SinglePersonCutOff = 46_500m,
        Emergency =
        [
            new IeEmergencyPeriods { Frequency = IeRateFrequency.Weekly, PeriodsWithCutOff = 4 },
            new IeEmergencyPeriods { Frequency = IeRateFrequency.Fortnightly, PeriodsWithCutOff = 4 },
            new IeEmergencyPeriods { Frequency = IeRateFrequency.FourWeekly, PeriodsWithCutOff = 2 },
            new IeEmergencyPeriods { Frequency = IeRateFrequency.Monthly, PeriodsWithCutOff = 1 },
        ],
        PeriodRounding = IePeriodRounding.Up,
        Sources =
        [
            Source("20% and 40%, single person standard rate band 46,500 (section 3, amending TCA section 15)", FinanceBill),
            Source("Emergency basis by frequency: 4 weeks, 4 fortnights, 2 four-week periods, 1 month (9.5.2, page 65); weekly and monthly figures rounded up to the cent (9.3.1)", Tdm35A),
            Source("Emergency tax with a PPSN: cut-off for the first four weeks", "https://www.revenue.ie/en/employing-people/paying-an-employee/methods-of-calculating-tax/emergency-basis.aspx"),
        ],
    };

    private static IeUscRates Usc() => new()
    {
        Bands = [Usc(12_012m, 0.5m), Usc(30_300m, 2m), Usc(70_044m, 3m), Usc(null, 8m)],
        ExemptionLimit = 13_000m,
        ReducedRateLimit = 60_000m,
        ReducedBands = [Usc(12_012m, 0.5m), Usc(null, 2m)],
        EmergencyPercent = 8m,
        Sources =
        [
            Source("USC bands for 2027: 12,012 at 0.5%, the next 18,288 at 2%, the next 39,744 at 3%, the rest at 8% (section 2)", FinanceBill),
            Source("Exemption at 13,000 (1); reduced rate for 70 or over or a full medical card up to 60,000 (4.1)", "https://www.revenue.ie/en/tax-professionals/tdm/income-tax-capital-gains-tax-corporation-tax/part-18d/18D-00-01.pdf"),
            Source("2027 USC: the 2% band to 30,300 and the reduced rate to 60,000 (section 10)", EmployerNotice),
            Source("Emergency USC 8% on all pay (9.5.1)", Tdm35A),
        ],
    };

    private static IePrsiRates Prsi() => new()
    {
        RatePeriods =
        [
            new IePrsiRatePeriod
            {
                Id = "2027-01",
                From = new DateTime(2027, 1, 1),
                To = new DateTime(2027, 9, 30),
                ClassAEmployeePercent = 4.35m,
                ClassAEmployerLowPercent = 9.15m,
                ClassAEmployerHighPercent = 11.40m,
                ClassSEmployeePercent = 4.35m,
                ClassJEmployerPercent = 0.85m,
            },
            new IePrsiRatePeriod
            {
                Id = "2027-10",
                From = new DateTime(2027, 10, 1),
                To = new DateTime(2027, 12, 31),
                ClassAEmployeePercent = 4.50m,
                ClassAEmployerLowPercent = 9.30m,
                ClassAEmployerHighPercent = 11.55m,
                ClassSEmployeePercent = 4.50m,
                ClassJEmployerPercent = 0.85m,
            },
        ],
        Frequencies =
        [
            Frequency(IeRateFrequency.Weekly, 1, classAFrom: 38m, a0UpTo: 352m, axUpTo: 424m, step: 600m, credit: 12m, jsUpTo: 500m),
            Frequency(IeRateFrequency.Fortnightly, 2, classAFrom: 76m, a0UpTo: 704m, axUpTo: 848m, step: 1_200m, credit: 24m, jsUpTo: 1_000m),
            Frequency(IeRateFrequency.FourWeekly, 4, classAFrom: 152m, a0UpTo: 1_408m, axUpTo: 1_696m, step: 2_400m, credit: 48m, jsUpTo: 2_000m),
            Frequency(IeRateFrequency.Monthly, null, classAFrom: 165m, a0UpTo: 1_525m, axUpTo: 1_837m, step: 2_600m, credit: 52m, jsUpTo: 2_167m),
        ],
        YearStart = new DateTime(2027, 1, 1),
        CreditTaperDivisor = 6m,
        ClassMUnderAge = 16,
        Sources =
        [
            Source("Class A 4.35%, 9.15% and 11.40% in force since 1 October 2026", "https://www.gov.ie/en/department-of-social-protection/publications/prsi-class-a-rates/"),
            Source("Employer threshold 552 raised to 600 a week from 1 January 2027 (section 3)", SocialWelfareBill),
            Source("Class A rises to 4.50%, 9.30% and 11.55% from 1 October 2027 (section 9)", EmployerNotice),
            Source("Weekly, fortnightly and monthly bands, the PRSI credit and its taper, Classes J and S (pages 2 to 3, 11, 15 to 17)", Sw14),
            Source("Insurable weeks, the rate in force on the pay date, Class M for under 16s (pages 9, 13 to 17)", "https://assets.gov.ie/static/documents/338359b5/20260122_PRSI_Employer_Guide_-_January_2026_-_English_Version_copy.pdf.final.pdf"),
        ],
    };

    // The fortnightly and monthly bands are SW14's with the employer step moved from 552 to 600 a week, and four-weekly is four times the weekly figures.
    private static IePrsiFrequencyRates Frequency(IeRateFrequency frequency, int? weeks, decimal classAFrom, decimal a0UpTo, decimal axUpTo, decimal step, decimal credit, decimal jsUpTo) => new()
    {
        Frequency = frequency,
        InsurableWeeks = weeks,
        ClassA =
        [
            Band("A0", classAFrom, a0UpTo, employeePays: false),
            Band("AX", a0UpTo + 0.01m, axUpTo, employeePays: true, creditApplies: true),
            Band("AL", axUpTo + 0.01m, step, employeePays: true),
            Band("A1", step + 0.01m, null, employeePays: true),
        ],
        Credit = new IePrsiCredit { Maximum = credit, TaperFrom = a0UpTo + 0.01m },
        EmployerStep = step,
        ClassJ = [Band("J0", 0m, jsUpTo, employeePays: false), Band("J1", jsUpTo + 0.01m, null, employeePays: false)],
        ClassS = [Band("S0", 0m, jsUpTo, employeePays: true), Band("S1", jsUpTo + 0.01m, null, employeePays: true)],
    };

    private static IeMyFutureFundRates MyFutureFund() => new()
    {
        EmployeePercent = 1.5m,
        EmployerPercent = 1.5m,
        StatePercent = 0.5m,
        EarningsCap = 80_000m,
        MinimumAge = 23,
        MaximumAge = 60,
        EligibleEarnings = 20_000m,
        PayDateDeadline = new TimeSpan(18, 30, 0),
        Sources =
        [
            Source("Rates 1.5%, 1.5% and the State's 0.5% for 2026 to 2028; ages 23 to 60; earnings 20,000; no contributions on gross pay over 80,000", "https://www.gov.ie/en/publication/12d1c-auto-enrolment-retirement-savings-system-for-employers"),
            Source("The 80,000 threshold per calendar year, with the crossing period in full", "https://www.gov.ie/en/department-of-social-protection/publications/auto-enrolment-your-questions-answered/"),
            Source("Contributions sent and paid by 18:30 on the pay date", "https://assets.gov.ie/static/documents/e245c4dc/MyFutureFund_Employer_Handbook.pdf"),
        ],
    };

    private static IeBenefitRates Benefits() => new()
    {
        Car = new IeCarRates
        {
            KmBands =
            [
                new IeKmBand { From = 0, UpTo = 26_000 },
                new IeKmBand { From = 26_001, UpTo = 39_000 },
                new IeKmBand { From = 39_001, UpTo = 48_000 },
                new IeKmBand { From = 48_001 },
            ],
            Categories =
            [
                Car("A1", 0, 15m, 12m, 9m, 6m),
                Car("A", 59, 22.5m, 18m, 13.5m, 9m),
                Car("B", 99, 26.25m, 21m, 15.75m, 10.5m),
                Car("C", 139, 30m, 24m, 18m, 12m),
                Car("D", 179, 33.75m, 27m, 20.25m, 13.5m),
                Car("E", null, 37.5m, 30m, 22.5m, 15m),
            ],
            CategoryReduction = 5_000m,
            ElectricReduction = 10_000m,
            LowKmRelief = new IeLowKmRelief
            {
                ReductionPercent = 20m,
                MaxBusinessKm = 24_000,
                MinBusinessKm = 8_000,
                MinHoursPerWeek = 20,
                MinTimeAwayPercent = 70m,
            },
        },
        TaxableFromPay = 1_905m,
        SmallBenefitsMaxCount = 5,
        SmallBenefitsMaxTotal = 1_500m,
        QualifyingHomeLoanPercent = 4m,
        OtherLoanPercent = 13.5m,
        RemoteWorkingDailyTaxFree = 3.20m,
        Sources =
        [
            Source("Car categories A1 to E by CO2, Table A by business kilometres, 5,000 reduction for 2027 except category E", CarBenefit + "calculate-value-benefit.aspx"),
            Source("Electric car reduction 10,000 for 2027, battery electric only", CarBenefit + "exemptions.aspx"),
            Source("Low business kilometres relief: 20%, up to 24,000 km, at least 8,000 km, 20 hours a week, 70% away", CarBenefit + "employees-low-business-kilometres.aspx"),
            Source("Benefits taxable from total pay of 1,905 a year, directors always (3.4.1)", Tdm35A),
            Source("Up to five small benefits worth 1,500 together", "https://www.revenue.ie/en/employing-people/benefit-in-kind-for-employers/valuation-of-benefits/small-benefit-exemption.aspx"),
            Source("Specified loan rates 4% and 13.5%", "https://www.revenue.ie/en/employing-people/benefit-in-kind-for-employers/other-benefits/preferential-loans.aspx"),
            Source("Remote working daily allowance up to 3.20 tax free (section 16)", EmployerNotice),
        ],
    };

    private static IePensionRates Pensions() => new()
    {
        AgeLimits =
        [
            new IePensionAgeLimit { FromAge = 0, Percent = 15m },
            new IePensionAgeLimit { FromAge = 30, Percent = 20m },
            new IePensionAgeLimit { FromAge = 40, Percent = 25m },
            new IePensionAgeLimit { FromAge = 50, Percent = 30m },
            new IePensionAgeLimit { FromAge = 55, Percent = 35m },
            new IePensionAgeLimit { FromAge = 60, Percent = 40m },
        ],
        EarningsCap = 115_000m,
        IncomeContinuancePercent = 10m,
        EmployerPrsaLimitPercent = 100m,
        Sources =
        [
            Source("Age-related limits 15% to 40%, earnings ceiling 115,000, employer PRSA limit, income continuance 10% (3.2)", Tdm35A),
        ],
    };

    private static IeWageRates Wages() => new()
    {
        MinimumWage =
        [
            new IeMinimumWageBand { FromAge = 20, Percent = 100m, Hourly = 14.94m },
            new IeMinimumWageBand { FromAge = 19, Percent = 90m, Hourly = 13.45m },
            new IeMinimumWageBand { FromAge = 18, Percent = 80m, Hourly = 11.95m },
            new IeMinimumWageBand { FromAge = 0, Percent = 70m, Hourly = 10.46m },
        ],
        BoardPerHour = 1.34m,
        LodgingPerWeek = 35.28m,
        LodgingPerDay = 5.04m,
        SickPay = new IeSickPayRates { DaysPerYear = 5, Percent = 70m, DailyCap = 110m, ServiceWeeks = 13, AveragingWeeks = 13 },
        AnnualLeaveWeeks = 4,
        Sources =
        [
            Source("Minimum wage 14.94 from 1 January 2027; board 1.34 an hour; lodging 35.28 a week or 5.04 a day", "https://www.irishstatutebook.ie/eli/2026/si/533/made/en/print"),
            Source("Rates under 20: 90% at 19, 80% at 18, 70% under 18", "https://www.citizensinformation.ie/en/employment/employment-rights-and-conditions/pay-and-employment/minimum-wage/"),
            Source("Statutory sick pay: 5 days, 70% up to 110 a day, after 13 weeks, a 13-week average for varying pay", "https://www.citizensinformation.ie/en/employment/employment-rights-and-conditions/leave-and-holidays/sick-leave-and-sick-pay/"),
            Source("Annual leave of 4 working weeks", "https://www.citizensinformation.ie/en/employment/employment-rights-and-conditions/leave-and-holidays/annual-leave/"),
        ],
    };

    private static List<IePublicHoliday> Holidays() =>
    [
        Holiday(1, 1, "New Year's Day"),
        Holiday(2, 1, "Saint Brigid's Day"),
        Holiday(3, 17, "Saint Patrick's Day"),
        Holiday(3, 29, "Easter Monday"),
        Holiday(5, 3, "May public holiday"),
        Holiday(6, 7, "June public holiday"),
        Holiday(8, 2, "August public holiday"),
        Holiday(10, 25, "October public holiday"),
        Holiday(12, 25, "Christmas Day"),
        Holiday(12, 26, "Saint Stephen's Day"),
    ];

    private static IeDeadlines Deadlines() => new()
    {
        StatementDay = 5,
        ReturnDay = 14,
        PaymentDay = 14,
        RosPaymentDay = 23,
        DirectDebitWorkingDayFromEnd = 3,
        QuarterlyLimit = 28_800m,
        LateInterestDailyPercent = 0.0274m,
        LateInterestFromDay = 14,
        EnhancedReportingDay = 14,
        PensionDay = 21,
        Sources =
        [
            Source("Statement by the 5th (14.6), return on the 14th (18.1), payment by the 14th or 23rd on ROS and quarterly up to 28,800 (18.2), Variable Direct Debit (18.2), interest 0.0274% a day from the 14th (18.5)", Tdm35A),
            Source("Return and payment due dates by remitter type", "https://www.revenue.ie/en/employing-people/becoming-an-employer-and-ongoing-obligations/employer-obligations-from-01-01-2019/returns-and-payment-due-dates.aspx"),
            Source("Enhanced Reporting monthly option by the 14th of the next month from 2027 (section 15)", EmployerNotice),
            Source("Pension contributions remitted within 21 days of the end of the month of deduction (Pensions Act sections 58A and 121)", "https://pensionsauthority.ie/web-page/faqs-on-remittance-of-contributions/"),
        ],
    };

    private static IeSource Source(string covers, string url) => new() { Covers = covers, Url = url, Checked = Checked };

    private static IeUscBand Usc(decimal? upTo, decimal percent) => new() { UpTo = upTo, RatePercent = percent };

    private static IePrsiBand Band(string subclass, decimal from, decimal? upTo, bool employeePays, bool creditApplies = false) =>
        new() { Subclass = subclass, From = from, UpTo = upTo, EmployeePays = employeePays, CreditApplies = creditApplies };

    private static IeCarCategory Car(string category, int? co2UpTo, params decimal[] percents) =>
        new() { Category = category, Co2UpTo = co2UpTo, ReductionApplies = category != "E", Percents = [.. percents] };

    private static IePublicHoliday Holiday(int month, int day, string name) => new() { Date = new DateTime(2027, month, day), Name = name };
}
