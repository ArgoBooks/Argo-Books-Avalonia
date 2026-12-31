using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Irish employees, pay run lines, payroll setup and filing records survive a save and a reopen with every member they hold.</summary>
public class IeModelPersistenceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"argo-ie-payroll-{Guid.NewGuid():N}.argo");

    private readonly List<string> _temps = [];

    private static FileService Service() => new(new CompressionService(), new FooterService(), new EncryptionService());

    private async Task<string> Open(FileService service)
    {
        string temp = await service.OpenCompanyAsync(_file);
        _temps.Add(temp);
        return temp;
    }

    public void Dispose()
    {
        foreach (string temp in _temps.Where(Directory.Exists))
        {
            Directory.Delete(temp, recursive: true);
        }

        if (File.Exists(_file))
        {
            File.Delete(_file);
        }

        GC.SuppressFinalize(this);
    }

    private static IeRpn Rpn() => new()
    {
        RpnNumber = "3",
        TaxYear = 2027,
        Ppsn = "0000001B",
        EmploymentId = "1",
        EmployerReference = "ARGO-1",
        FirstName = "Aoife",
        FamilyName = "Brennan",
        PreviousPpsn = "0000002D",
        EffectiveDate = new DateTime(2027, 1, 1),
        EndDate = new DateTime(2027, 12, 31),
        IssueDate = new DateTime(2026, 12, 7),
        Basis = IeTaxBasis.Week1,
        ExclusionOrder = true,
        YearlyTaxCredits = 4_250m,
        TaxRates = [new IeRateBand { Rate = 20m, YearlyCutOff = 46_500m }, new IeRateBand { Rate = 40m, YearlyCutOff = 999_999m }],
        PayForIncomeTaxToDate = 1_000m,
        IncomeTaxDeductedToDate = 100m,
        UscStatus = IeUscStatus.Reduced,
        UscRates = [new IeRateBand { Rate = 0.5m, YearlyCutOff = 12_012m }, new IeRateBand { Rate = 2m, YearlyCutOff = 30_300m }],
        PayForUscToDate = 1_000m,
        UscDeductedToDate = 20m,
        LptToDeduct = 540m,
        PrsiExempt = true,
        PrsiClass = "S1",
        StatePensionContributory = true,
        EmploymentStartDate = new DateTime(2019, 3, 4),
        EmploymentCessationDate = new DateTime(2027, 6, 30),
        ImportedAt = new DateTime(2027, 1, 29, 8, 40, 0),
        SourceFileName = "RPN-1234567FA-2027.json",
    };

    // Aoife Brennan from the design's sample company, with every field filled so a member the file leaves out fails here.
    private static Employee AoifeBrennan() => new()
    {
        Id = "EMP-001",
        Name = "Aoife Brennan",
        PayType = PayType.Salary,
        PayFrequency = PayFrequency.FourWeekly,
        PayRate = 60_000m,
        StartDate = new DateTime(2019, 3, 4),
        Address = new Address { Street = "14 Dominick Street Lower", City = "Galway", ZipCode = "H91 X2R4" },
        Ie = new IeEmployee
        {
            FirstName = "Aoife",
            FamilyName = "Brennan",
            Ppsn = "0000001B",
            EmploymentId = "1",
            EmployerReference = "ARGO-1",
            DateOfBirth = new DateTime(1984, 5, 9),
            JobTitle = "Managing director",
            Director = IeDirector.NonProprietary,
            AddressLines = ["14 Dominick Street Lower", "Galway"],
            County = "Galway",
            Eircode = "H91 X2R4",
            Country = "IRL",
            Email = "aoife@corribbakehouse.ie",
            Mobile = "+353 87 123 4567",
            PaymentMethod = IePaymentMethod.Cheque,
            Iban = "IE29AIBK93115212345678",
            Bic = "AIBKIE2D",
            Salaries = [new IeSalary { From = new DateTime(2026, 1, 1), Amount = 58_000m }, new IeSalary { From = new DateTime(2027, 1, 1), Amount = 60_000m }],
            ContractedHoursPerWeek = 39m,
            WorkingDaysPerWeek = 4m,
            OvertimeRate = 40m,
            AnnualLeaveDays = 25m,
            LeaveYear = IeLeaveYear.AprilToMarch,
            Board = true,
            Lodging = true,
            Rpn = Rpn(),
            PreviousRpn = Rpn(),
            PrsiClass = IePrsiClass.S,
            PrsiExempt = true,
            PrsiExemptReason = IePrsiExemptReason.CertificateOfCoverage,
            Pensions =
            [
                new IePension
                {
                    Id = "pension-1", Type = IePensionType.Prsa, Provider = "Irish Life", TracingNumber = "PB123456",
                    EmployeeKind = IeAmountKind.Fixed, EmployeeAmount = 187.50m, EmployerKind = IeAmountKind.Fixed, EmployerAmount = 112.50m,
                    From = new DateTime(2027, 1, 1), To = new DateTime(2027, 12, 31),
                },
            ],
            CompanyCar = new IeCompanyCar
            {
                Fuel = IeCarFuel.Diesel, Co2GramsPerKm = 120, Co2Category = IeCo2Category.B, OriginalMarketValue = 42_000m,
                AvailableFrom = new DateTime(2027, 1, 1), AvailableTo = new DateTime(2027, 12, 31),
                BusinessKm = IeBusinessKm.From26001To39000, LowKmRelief = true, EmployeePaysYearly = 600m,
            },
            MedicalInsurance = new IeMedicalInsurance { YearlyPremium = 1_800m, PolicyStart = new DateTime(2027, 2, 1) },
            OtherBenefits =
            [
                new IeOtherBenefit
                {
                    Kind = IeOtherBenefitKind.PreferentialLoan, Description = "Home loan", YearlyValue = 1_200m, SpreadOverYear = true,
                    From = new DateTime(2027, 1, 1), To = new DateTime(2027, 12, 31), LoanKind = IeLoanKind.QualifyingHomeLoan,
                    LoanBalance = 50_000m, InterestPaid = 800m,
                },
            ],
            SmallBenefits = [new IeSmallBenefit { Date = new DateTime(2027, 12, 18), Description = "Christmas voucher", Amount = 500m, IsCash = true }],
            Aepn = new IeAepnEntry
            {
                AepnNumber = "1001", Ppsn = "0000001B", EmploymentId = "1", EnrolmentDate = new DateTime(2026, 1, 1), Status = "Active",
                ChangeEvent = "Enrolled", IssueDate = new DateTime(2027, 1, 28), EmployeeRate = 1.5m, EmployerRate = 1.5m,
                DownloadedAt = new DateTime(2027, 1, 29, 8, 45, 0), ExitDate = new DateTime(2027, 6, 30),
            },
            EarlierThisYear = [new IeEarlierThisYear { TaxYear = 2027, PayForIncomeTax = 1_000m, IncomeTax = 100m, PayForUsc = 1_000m, Usc = 20m, Lpt = 45m, MyFutureFundGross = 1_000m }],
            Leaving = new IeLeaving { LastDay = new DateTime(2027, 6, 30), Reason = IeLeavingReason.Died, DateOfDeath = new DateTime(2027, 6, 30), UntakenLeaveDays = 3m, DailyRate = 230.77m },
        },
    };

    private static PayrollStatutoryLine Statutory(string code, string agency, decimal employee, decimal employer) =>
        new() { Code = code, Name = code, AgencyId = agency, AgencyName = IeAgencies.Name(agency), Employee = employee, Employer = employer, Wages = 5_337.50m };

    // Aoife's January with every entry box and every working figure filled in.
    private static IePayLine EveryField() => new()
    {
        Statutory =
        [
            Statutory(IeStatutoryCodes.IncomeTax, IeAgencies.Revenue, 1_005.83m, 0m),
            Statutory(IeStatutoryCodes.Prsi, IeAgencies.Revenue, 232.18m, 10m),
        ],
        DaysPaid = 15m,
        WorkingDays = 21m,
        Hours = 4m,
        OvertimeHours = 2m,
        OtherPay =
        [
            new IeOtherPayItem { Kind = IeOtherPayKind.TravelAndSubsistence, Description = "Dublin trip", Amount = 50m, Days = 1m, Weeks = 1m, Category = IeTravelCategory.SubsistenceVouched, Sacrifice = IeSacrificeKind.CycleToWork },
        ],
        SickDays = 1m,
        UntakenLeaveDays = 3m,
        UntakenLeavePay = 336m,
        IsFinal = true,
        Frequency = PayFrequency.FourWeekly,
        TaxYear = 2027,
        PeriodNumber = 1,
        PeriodsInYear = 13,
        WeekNumber = 4,
        IsWeek53 = true,
        PayrollRunReference = "FOURWEEKLY-2027-P01",
        RunSequence = 2,
        Items =
        [
            new IePayItemLine { Kind = IePayItemKind.Benefit, Name = "Company car", Amount = 337.50m, IsNotional = true },
            new IePayItemLine { Kind = IePayItemKind.Salary, Name = "Salary", Amount = 5_000m },
        ],
        CashPay = 5_000m,
        NotionalPay = 337.50m,
        GrossPay = 5_337.50m,
        PayForIncomeTax = 5_337.50m,
        PayForUsc = 5_337.50m,
        PayForPrsi = 5_337.50m,
        Rpn = Rpn(),
        Basis = IeTaxBasis.Emergency,
        EmergencyReason = IeEmergencyReason.NoRpnReturned,
        Tax = new IeTaxWorking
        {
            PeriodCredits = 354.17m, PeriodCutOff = 3_875m, CumulativeCredits = 354.17m, CumulativeCutOff = 3_875m, PayToDate = 5_337.50m,
            TaxToDateBeforeCredits = 1_360m, TaxAlreadyDeducted = 1m, TaxAtStandardRate = 775m, TaxAtHigherRate = 585m, Tax = 1_005.83m, IsRefund = true,
        },
        Usc = new IeUscWorking
        {
            Status = IeUscStatus.Exempt,
            Bands = [new IeUscBandLine { Rate = 0.5m, CutOff = 1_001m, Pay = 1_001m, Amount = 5.01m }],
            PayToDate = 5_337.50m, UscToDate = 119.87m, AlreadyDeducted = 1m, Usc = 119.87m,
        },
        Prsi = new IePrsiWorking
        {
            Class = IePrsiClass.S,
            Weeks = [new IePrsiWeekLine { Subclass = "S1", Weeks = 5, Pay = 5_337.50m, Employee = 232.18m, Employer = 10m, Credit = 1m }],
            Employee = 232.18m, Employer = 10m, Exempt = true, ExemptReason = IePrsiExemptReason.Under16, RatePeriodId = "2027-01",
        },
        Lpt = 45m,
        Pensions = [new IePensionLine { PensionId = "pension-1", Type = IePensionType.Prsa, Provider = "Irish Life", TracingNumber = "PB123456", Employee = 187.50m, Employer = 112.50m, ReliefAllowed = 187.50m }],
        MyFutureFund = new IeMffLine
        {
            AepnNumber = "1001", AepnDownloadedAt = new DateTime(2027, 1, 29, 8, 45, 0), EmployeeRate = 1.5m, EmployerRate = 1.5m, Gross = 650m,
            Employee = 9.75m, Employer = 9.75m, Shortfall = 1m, ExitDate = new DateTime(2027, 1, 29), ReasonCode = "PAADJ",
            LinkTaxYear = 2027, LinkPayrollRunReference = "WEEKLY-2027-W04", LinkLineItemId = "WEEKLY-2027-W04-4-1",
        },
        Benefits = [new IeBenefitLine { Kind = IeBenefitKind.CompanyCar, Name = "Company car", Amount = 337.50m }],
        Deductions = [new IeDeductionLine { Kind = IeOtherPayKind.Union, Name = "SIPTU", Amount = 12m }],
        OwedByEmployee = 3m,
        Recovered = 2m,
        NetPay = 3_642.12m,
        LineItemId = "FOURWEEKLY-2027-P01-R2-1-2",
        SubmissionCount = 2,
        PreviousLineItemId = "FOURWEEKLY-2027-P01-R2-1-1",
        MffLineItemId = "MFF-FOURWEEKLY-2027-P01-1",
        Reported = new IeReportedDetails
        {
            Ppsn = "0000001B", EmploymentId = "1", EmployerReference = "ARGO-1", FirstName = "Aoife", FamilyName = "Brennan",
            StartDate = new DateTime(2027, 1, 4), LeaveDate = new DateTime(2027, 1, 29), Director = IeDirector.Proprietary, SendsDirector = true,
        },
    };

    private static IePayrollSetup Setup() => new()
    {
        EmployerRegistrationNumber = "1234567FA",
        AgentTain = "12345R",
        PayDays =
        [
            new IePayDays { Frequency = PayFrequency.Weekly, On = true, Weekday = DayOfWeek.Thursday, FirstPayDate = new DateTime(2027, 1, 7), MonthlyRule = IeMonthlyPayDay.DayOfMonth, DayOfMonth = 28 },
        ],
        SendPayroll = IeSendPayroll.ConnectToRos,
        PayRevenue = IePayRevenue.Quarterly,
        MffSending = IeMffSending.TypeIntoPortal,
        PayNaersa = IePayNaersa.Card,
        ErrTiming = IeErrTiming.EachPaymentDate,
        HasOccupationalScheme = true,
        NextEmploymentId = 9,
        RosCertificatePath = "C:/Certificates/corrib.p12",
    };

    private static IePayrollFilingRecords Filings() => new()
    {
        Payments = [new PayrollPayment { Id = "PAY-1", AgencyId = IeAgencies.Revenue, PeriodStart = new DateTime(2027, 1, 1), PeriodEnd = new DateTime(2027, 1, 31), PaidOn = new DateTime(2027, 2, 23), Amount = 5_020.13m, Reference = "ROS-1", ExpenseId = "EXP-REV", Interest = 1.23m, InterestExpenseId = "EXP-REV-INT" }],
        Returns = [new PayrollFiledReturn { Kind = IeFilingKinds.MonthlyStatement, Key = "2027-01", FiledOn = new DateTime(2027, 2, 10), Reference = "STMT-1" }],
        RpnImports = [new IeRpnImport { ImportedAt = new DateTime(2027, 1, 29, 8, 40, 0), FileName = "rpns.json", TaxYear = 2027, Rpns = 6, Matched = 5, NotFound = 1, Skipped = 1 }],
        AepnImports = [new IeAepnImport { ImportedAt = new DateTime(2027, 1, 29, 8, 45, 0), FileName = "aepn.json", Entries = 2, Matched = 2, Skipped = 1 }],
        Submissions =
        [
            new IeSubmission
            {
                RunId = "PR-0006", RunReference = "MONTHLY-2027-M01", SubmissionId = "MONTHLY-2027-M01-2", Kind = IeSubmissionKind.Correction,
                MadeAt = new DateTime(2027, 1, 29, 9, 0, 0), FileName = "Payroll-1234567FA-MONTHLY-2027-M01-2.json", Status = IeSubmissionStatus.CompletedWithWarnings,
                SentAt = new DateTime(2027, 1, 29, 9, 5, 0), LineItemIds = ["MONTHLY-2027-M01-1-2"], LineItemIdsToDelete = ["MONTHLY-2027-M01-1-1"],
                Response = new IeSubmissionResponse
                {
                    ImportedAt = new DateTime(2027, 1, 29, 9, 10, 0), Tax = 1_792.73m, Prsi = 1_112.09m, Usc = 363.54m, Lpt = 45m, Payslips = 3,
                    Errors = [new IeSubmissionMessage { LineItemId = "MONTHLY-2027-M01-8-2", Code = "E001", Description = "Bad PPSN", Path = "payslips[2].employeeID" }],
                    Warnings = [new IeSubmissionMessage { LineItemId = "MONTHLY-2027-M01-1-2", Code = "W001", Description = "Check the class", Path = "payslips[0].prsiClassDetails" }],
                },
            },
        ],
        MffFiles = [new IeMffFile { RunId = "PR-0005", SubmissionId = "MFF-WEEKLY-2027-W05-1", FileName = "mff.json", MadeAt = new DateTime(2027, 1, 29, 9, 0, 0), UploadedAt = new DateTime(2027, 1, 29, 10, 0, 0) }],
        ErrFiles = [new IeErrFile { Month = new DateTime(2027, 1, 1), PaymentDate = new DateTime(2027, 1, 29), SubmissionId = "ERR-2027-01-1", FileName = "err.json", MadeAt = new DateTime(2027, 2, 1), SentAt = new DateTime(2027, 2, 2),
            Items =
            [
                new IeErrItem
                {
                    LineItemId = "ERR-2027-01-4-1-1", Key = "pay/PR-0005/EMP-001/0", EmployeeId = "EMP-001", Ppsn = "0000003F", EmploymentId = "4",
                    Category = "TRAVEL_AND_SUBSISTENCE", SubCategory = "TRAVEL_UNVOUCHED", PaymentDate = new DateTime(2027, 1, 29), Days = 2, Amount = 45m,
                },
            ],
            LineItemIdsToDelete = ["ERR-2027-01-4-1-0"] }],
        StatementsAccepted = [new IeStatementAccepted { Month = new DateTime(2027, 1, 1), AcceptedOn = new DateTime(2027, 2, 10) }],
    };

    [Fact]
    public async Task EmployeesLineSetupAndFilings_SurviveASaveAndReopen()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Corrib Bakehouse Limited");
        string temp = await Open(service);
        CompanyData data = await service.LoadCompanyDataAsync(temp);

        data.Employees.Add(AoifeBrennan());
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0006",
            PayDate = new DateTime(2027, 1, 29),
            PeriodStart = new DateTime(2027, 1, 1),
            PeriodEnd = new DateTime(2027, 1, 31),
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { EmployeeId = "EMP-001", EmployeeName = "Aoife Brennan", GrossPay = 5_337.50m, NetPay = 3_642.12m, Ie = EveryField() }],
            IeRemittanceExpenseIds = new Dictionary<string, string> { [IeAgencies.Revenue] = "EXP-REV", [IeAgencies.Pension("pension-1")] = "EXP-PEN" },
        });
        data.Settings.Company.IePayroll = Setup();
        data.IePayrollFilings = Filings();

        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        FileService reopened = Service();
        CompanyData loaded = await reopened.LoadCompanyDataAsync(await Open(reopened));

        Employee aoife = loaded.Employees.Single(e => e.Id == "EMP-001");
        AssertSame(AoifeBrennan().Ie, aoife.Ie, "Aoife");
        Assert.Equal(PayFrequency.FourWeekly, aoife.PayFrequency);
        PayRun run = Assert.Single(loaded.PayRuns);
        AssertSame(EveryField(), Assert.Single(run.Lines).Ie, "Line");
        Assert.Equal("EXP-PEN", run.IeRemittanceExpenseIds!["pension:pension-1"]);
        AssertSame(Setup(), loaded.Settings.Company.IePayroll, "Setup");
        AssertSame(Filings(), loaded.IePayrollFilings, "Filings");

        string path = Path.Combine(temp, "iePayrollFilings.json");
        Assert.True(File.Exists(path));

        data.IePayrollFilings = null;
        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        Assert.False(File.Exists(path));
        FileService third = Service();
        CompanyData again = await third.LoadCompanyDataAsync(await Open(third));
        Assert.Null(again.IePayrollFilings);
    }

    [Fact]
    public void TheFixtures_FillEveryStoredMember()
    {
        AssertFilled(AoifeBrennan().Ie!, "Aoife");
        AssertFilled(EveryField(), "Line");
        AssertFilled(Setup(), "Setup");
        AssertFilled(Filings(), "Filings");
    }

    [Fact]
    public void EveryStoredMember_IsAPropertyWithItsJsonName()
    {
        Type[] types = typeof(IeEmployee).Assembly.GetTypes()
            .Where(t => t.Namespace == "ArgoBooks.Core.Models.Payroll.Ie" && t.IsClass && !t.IsAbstract && t.IsPublic)
            .ToArray();
        Assert.Contains(typeof(IePayLine), types);
        Assert.Contains(typeof(IePayrollFilingRecords), types);

        foreach (Type type in types)
        {
            Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.Instance));
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
            {
                Assert.True(property.GetCustomAttribute<JsonPropertyNameAttribute>() != null, $"{type.Name}.{property.Name} has no JSON name.");
            }
        }
    }

    [Fact]
    public void EnumsAreStoredByName_AndNullsAreLeftOut()
    {
        string json = JsonSerializer.Serialize(new IePayLine { Basis = IeTaxBasis.Week1, Frequency = PayFrequency.FourWeekly }, FileService.JsonOptions);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement line = document.RootElement;

        Assert.Equal("Week1", line.GetProperty("basis").GetString());
        Assert.Equal("FourWeekly", line.GetProperty("frequency").GetString());
        Assert.False(line.TryGetProperty("rpn", out _));
        Assert.False(line.TryGetProperty("myFutureFund", out _));
        Assert.False(line.TryGetProperty("totalStatutory", out _));
    }

    [Fact]
    public void Copies_AreTheirOwn()
    {
        IeEmployee employee = AoifeBrennan().Ie!;
        IeEmployee employeeCopy = employee.Copy();
        employeeCopy.Salaries[0].Amount = 1m;
        employeeCopy.Rpn!.TaxRates[0].Rate = 1m;
        employeeCopy.AddressLines.Add("Ireland");
        employeeCopy.CompanyCar!.OriginalMarketValue = 1m;
        employeeCopy.Aepn!.Status = "Opted Out";
        AssertSame(AoifeBrennan().Ie, employee, "Employee");

        IePayrollSetup setup = Setup();
        setup.Copy().PayDays[0].DayOfMonth = 1;
        AssertSame(Setup(), setup, "Setup");

        IePayrollFilingRecords filings = Filings();
        IePayrollFilingRecords filingsCopy = filings.Copy();
        filingsCopy.Submissions[0].LineItemIds.Clear();
        filingsCopy.Submissions[0].Response!.Errors.Clear();
        filingsCopy.RpnImports[0].Matched = 0;
        filingsCopy.Payments.Clear();
        AssertSame(Filings(), filings, "Filings");
    }

    [Fact]
    public void FilingRecords_AreEmptyUntilSomethingIsRecorded()
    {
        var records = new IePayrollFilingRecords();
        Assert.True(records.IsEmpty);

        records.StatementsAccepted.Add(new IeStatementAccepted { Month = new DateTime(2027, 1, 1), AcceptedOn = new DateTime(2027, 2, 10) });
        Assert.False(records.IsEmpty);
        Assert.False(Filings().IsEmpty);
    }

    [Fact]
    public void Negated_FlipsWhatWasPaidAndKeepsThePeriodAndWorking()
    {
        IePayLine line = EveryField();

        IePayLine negated = line.Negated();

        Assert.Equal((-5_000m, -337.50m, -5_337.50m, -3_642.12m), (negated.CashPay, negated.NotionalPay, negated.GrossPay, negated.NetPay));
        Assert.Equal((-5_337.50m, -5_337.50m, -5_337.50m), (negated.PayForIncomeTax, negated.PayForUsc, negated.PayForPrsi));
        Assert.Equal(-line.TotalStatutory, negated.TotalStatutory);
        Assert.Equal((-1_005.83m, -119.87m, -232.18m, -10m, -45m), (negated.Tax.Tax, negated.Usc.Usc, negated.Prsi.Employee, negated.Prsi.Employer, negated.Lpt));
        Assert.Equal((-5, -5_337.50m), (negated.Prsi.Weeks[0].Weeks, negated.Prsi.Weeks[0].Pay));
        Assert.Equal((-187.50m, -112.50m, -187.50m), (negated.Pensions[0].Employee, negated.Pensions[0].Employer, negated.Pensions[0].ReliefAllowed));
        Assert.Equal((-9.75m, -9.75m, -650m), (negated.MyFutureFund!.Employee, negated.MyFutureFund.Employer, negated.MyFutureFund.Gross));
        Assert.Equal((-50m, -1m, -1m), (negated.OtherPay[0].Amount, negated.OtherPay[0].Days, negated.OtherPay[0].Weeks));
        Assert.Equal((-337.50m, -12m), (negated.Benefits[0].Amount, negated.Deductions[0].Amount));
        Assert.Equal((-4m, -2m, -1m, -3m, -336m), (negated.Hours, negated.OvertimeHours, negated.SickDays, negated.UntakenLeaveDays, negated.UntakenLeavePay));
        Assert.Equal(-15m, negated.DaysPaid);
        Assert.Equal((-337.50m, -5_000m), (negated.Items[0].Amount, negated.Items[1].Amount));

        Assert.Equal((PayFrequency.FourWeekly, 2027, 1, 13, 4, "FOURWEEKLY-2027-P01"), (negated.Frequency, negated.TaxYear, negated.PeriodNumber, negated.PeriodsInYear, negated.WeekNumber, negated.PayrollRunReference));
        Assert.Equal((354.17m, 3_875m, 5_337.50m), (negated.Tax.CumulativeCredits, negated.Tax.CumulativeCutOff, negated.Tax.PayToDate));
        Assert.Equal(line.LineItemId, negated.LineItemId);
        Assert.Equal("3", negated.Rpn!.RpnNumber);
        Assert.NotSame(line.Rpn, negated.Rpn);
        Assert.Equal(5_337.50m, line.GrossPay);
    }

    [Fact]
    public void TheSums_ComeFromTheStatutoryLines()
    {
        IePayLine line = EveryField();

        Assert.Equal((1_248.01m, 1_238.01m, 10m), (line.TotalStatutory, line.EmployeeShare, line.EmployerShare));
    }

    [Fact]
    public void SalaryOn_TakesTheLatestFromOnOrBeforeTheDay()
    {
        IeEmployee aoife = AoifeBrennan().Ie!;

        Assert.Equal(0m, aoife.SalaryOn(new DateTime(2025, 12, 31)));
        Assert.Equal(58_000m, aoife.SalaryOn(new DateTime(2026, 12, 31)));
        Assert.Equal(60_000m, aoife.SalaryOn(new DateTime(2027, 1, 1)));
        Assert.Equal(1_000m, aoife.EarlierIn(2027)!.PayForIncomeTax);
        Assert.Null(aoife.EarlierIn(2026));
    }

    [Fact]
    public void TheYearlyStandardRateCutOff_IsTheFirstBandsCutOff()
    {
        Assert.Equal(46_500m, Rpn().YearlyStandardRateCutOff);
        Assert.Equal(0m, new IeRpn().YearlyStandardRateCutOff);
    }

    [Fact]
    public void PayDaysFor_FindsTheFrequency()
    {
        Assert.Equal(DayOfWeek.Thursday, Setup().PayDaysFor(PayFrequency.Weekly)!.Weekday);
        Assert.Null(Setup().PayDaysFor(PayFrequency.Monthly));
    }

    [Fact]
    public void StatutoryCodesAgenciesAndFilingKinds_HaveTheirFixedValues()
    {
        Assert.Equal(
            ["income-tax", "usc", "lpt", "prsi", "myfuturefund", "pension"],
            new[] { IeStatutoryCodes.IncomeTax, IeStatutoryCodes.Usc, IeStatutoryCodes.Lpt, IeStatutoryCodes.Prsi, IeStatutoryCodes.MyFutureFund, IeStatutoryCodes.Pension });
        Assert.Equal(("revenue", "naersa", "pension:prsa-1"), (IeAgencies.Revenue, IeAgencies.Naersa, IeAgencies.Pension("prsa-1")));
        Assert.Equal(("Revenue", "NAERSA"), (IeAgencies.Name(IeAgencies.Revenue), IeAgencies.Name(IeAgencies.Naersa)));
        Assert.True(IeAgencies.IsPension("pension:prsa-1"));
        Assert.False(IeAgencies.IsPension(IeAgencies.Revenue));
        Assert.Equal(
            ["monthly-statement", "payroll-submission", "myfuturefund-file", "enhanced-reporting"],
            new[] { IeFilingKinds.MonthlyStatement, IeFilingKinds.PayrollSubmission, IeFilingKinds.MyFutureFundFile, IeFilingKinds.EnhancedReporting });
    }

    // Every stored member of the Irish types holds something other than its default, so the round trip covers them all; enums are left out, and a list's first entry stands for the rest.
    private static void AssertFilled(object value, string path)
    {
        foreach (PropertyInfo property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always))
        {
            object? member = property.GetValue(value);
            string at = $"{path}.{property.Name}";
            Assert.True(member != null, $"{at} is null.");
            switch (member)
            {
                case string text:
                    Assert.True(text.Length > 0, $"{at} is empty.");
                    break;
                case bool flag:
                    Assert.True(flag, $"{at} is false.");
                    break;
                case decimal or int or long:
                    Assert.True(Convert.ToDecimal(member) != 0m, $"{at} is zero.");
                    break;
                case DateTime date:
                    Assert.True(date != default, $"{at} is unset.");
                    break;
                case IList list:
                    Assert.True(list.Count > 0, $"{at} is empty.");
                    if (list[0]?.GetType().Namespace == typeof(IeEmployee).Namespace)
                        AssertFilled(list[0]!, $"{at}[0]");
                    break;
                default:
                    if (member.GetType().Namespace == typeof(IeEmployee).Namespace && !member.GetType().IsEnum)
                        AssertFilled(member, at);
                    break;
            }
        }
    }

    // Compares every stored property, so a member the file leaves out fails here even where a JSON comparison of both sides would agree.
    private static void AssertSame(object? expected, object? actual, string path)
    {
        if (expected is null || actual is null)
        {
            Assert.True(expected is null && actual is null, $"{path}: expected {expected ?? "null"}, got {actual ?? "null"}.");
            return;
        }

        Type type = expected.GetType();
        if (type.IsPrimitive || type.IsEnum || expected is string or decimal or DateTime)
        {
            Assert.True(expected.Equals(actual), $"{path}: expected {expected}, got {actual}.");
            return;
        }

        if (expected is IList expectedList)
        {
            var actualList = (IList)actual;
            Assert.True(expectedList.Count == actualList.Count, $"{path}: expected {expectedList.Count} entries, got {actualList.Count}.");
            for (int i = 0; i < expectedList.Count; i++)
            {
                AssertSame(expectedList[i], actualList[i], $"{path}[{i}]");
            }

            return;
        }

        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always))
        {
            AssertSame(property.GetValue(expected), property.GetValue(actual), $"{path}.{property.Name}");
        }
    }
}
