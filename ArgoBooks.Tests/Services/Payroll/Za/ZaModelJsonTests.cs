using System.Collections;
using System.Reflection;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Every South African payroll part survives the company file, and parts left as they start add nothing to it.</summary>
public class ZaModelJsonTests
{
    private static readonly string ZaNamespace = typeof(ZaEmployee).Namespace!;

    private static T RoundTrip<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, FileService.JsonOptions), FileService.JsonOptions)!;

    private static string[] PropertyNames<T>(T value)
    {
        using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(value, FileService.JsonOptions));
        return [.. document.RootElement.EnumerateObject().Select(p => p.Name)];
    }

    [Fact]
    public void AnEmployeeWithEveryFieldSet_ComesBackTheSame()
    {
        var employee = new Employee { Id = "EMP-001", Name = "Naledi Mokoena", Za = EveryEmployeeField() };

        List<Employee> loaded = RoundTrip(new List<Employee> { employee });

        AssertSameAndSet(employee.Za, loaded[0].Za, "Za", mustBeSet: true);
    }

    [Fact]
    public void APayLineWithEveryFieldSet_ComesBackTheSame()
    {
        var line = new PayRunLine { EmployeeId = "EMP-001", GrossPay = 71_000m, NetPay = 45_501.55m, Za = EveryPayLineField() };

        PayRunLine loaded = RoundTrip(line);

        Assert.Equal(5, loaded.Za!.Statutory.Count);
        AssertSameAndSet(line.Za, loaded.Za, "Za", mustBeSet: true);
    }

    [Fact]
    public void ASetupWithTwoFunds_ComesBackTheSame()
    {
        ZaPayrollSetup setup = EverySetupField();

        ZaPayrollSetup loaded = RoundTrip(setup);

        AssertSameAndSet(setup, loaded, "ZaPayroll", mustBeSet: true);
        Assert.Equal("Protea Medical Scheme", loaded.Fund("medical")!.Name);
        Assert.Null(loaded.Fund("union"));
    }

    [Fact]
    public void FilingRecordsWithOneOfEach_ComeBackTheSame()
    {
        ZaPayrollFilingRecords records = OneOfEachFilingRecord();

        ZaPayrollFilingRecords loaded = RoundTrip(records);

        AssertSameAndSet(records, loaded, "ZaPayrollFilings", mustBeSet: true);
    }

    [Fact]
    public void ANewEmployeeAndANewLine_WriteNothingButTheLinesStatutoryList()
    {
        Assert.Empty(PropertyNames(new ZaEmployee()));
        Assert.Equal(new[] { "statutory" }, PropertyNames(new ZaPayLine()));
    }

    [Fact]
    public void AnEmployeeReadFromNothing_HasTheDefaults()
    {
        ZaEmployee za = JsonSerializer.Deserialize<ZaEmployee>("{}", FileService.JsonOptions)!;

        Assert.Equal(5m, za.DaysPerWeek);
        Assert.Equal(ZaHolderRelationship.Own, za.HolderRelationship);
        Assert.True(za.Uif.Contributes);
        Assert.Equal("ZA", za.Residential.Country);
        Assert.Equal(ZaTaxMethod.Tables, za.Tax.Method);
        Assert.Equal(ZaWageMeasureKind.National, za.Minimum.Kind);
        Assert.Empty(za.PayChanges);
        Assert.Empty(za.Funds);

        ZaPayLine line = JsonSerializer.Deserialize<ZaPayLine>("{\"statutory\":[]}", FileService.JsonOptions)!;
        Assert.Empty(line.Items);
        Assert.True(line.Entries.IsEmpty);
        Assert.Equal(0m, line.Tax.Paye);
    }

    [Fact]
    public void FilingRecords_AreEmptyWithOnlyUnmovedCounters_AndCopiesAreTheirOwn()
    {
        var records = new ZaPayrollFilingRecords { NextCertificate = 1, NextUifFile = 1 };
        Assert.True(records.IsEmpty);
        Assert.False(new ZaPayrollFilingRecords { NextUifFile = 4 }.IsEmpty);

        records.Certificates.Add(Certificate());
        Assert.False(records.IsEmpty);

        ZaPayrollFilingRecords copy = records.Copy();
        copy.Certificates[0].Cancelled = true;
        copy.Certificates.Add(Certificate());
        copy.EtiMonths.Add(new ZaEtiMonth { Month = new DateTime(2026, 12, 1), Calculated = 2_085m });
        copy.NextCertificate = 9;

        ZaIssuedCertificate original = Assert.Single(records.Certificates);
        Assert.False(original.Cancelled);
        Assert.Empty(records.EtiMonths);
        Assert.Equal(1L, records.NextCertificate);
    }

    [Fact]
    public void AnEtiCertificateMonth_ReportsAtMost160Hours()
    {
        var month = new ZaEtiCertificateMonth("12", 1, 200m, 6_720m, 30.23m, 32m, 585m);

        Assert.Equal(160m, month.Hours);
        Assert.Equal(160m, (month with { Hours = 173.33m }).Hours);
        Assert.Equal(150.5m, (month with { Hours = 150.5m }).Hours);
    }

    [Fact]
    public void TheSampleCompany_HasSixSouthAfricanStaff_ThreeFunds_AndPietersLoan()
    {
        CompanyData data = ZaSampleStaff.Company();

        Assert.Equal(6, data.Employees.Count);
        Assert.All(data.Employees, e => Assert.NotNull(e.Za));
        Assert.Equal(3, data.Settings.Company.ZaPayroll!.Funds.Count);
        Employee pieter = data.Employees.Single(e => e.Name == "Pieter van der Merwe");
        Assert.Equal(27_000.00m, Assert.Single(pieter.Za!.Loans).Amount);
    }

    #region Fixtures

    private static ZaAddress Street(string country) => new()
    {
        Unit = "4", Complex = "Milkwood Court", StreetNumber = "9", Street = "Main Road", Suburb = "Sea Point", City = "Cape Town",
        PostalCode = "8005", Country = country,
    };

    private static ZaEmployee EveryEmployeeField() => new()
    {
        IdNumber = "8206140231080",
        PassportNumber = "M00012345",
        IncomeTaxNumber = "0123456782",
        BankAccountNumber = "10045678901",
        Surname = "Mokoena",
        FirstNames = "Naledi",
        Initials = "N",
        Identity = ZaIdentityKind.Passport,
        PassportCountry = "BWA",
        PermitNumber = "PTA-2026-0001",
        DateOfBirth = new DateTime(1982, 6, 14),
        Director = true,
        JobTitle = "Director",
        Email = "naledi@example.co.za",
        CellNumber = "0825550101",
        WorkNumber = "0214620188",
        Residential = Street("BW"),
        PostalKind = ZaPostalKind.Street,
        Postal = new ZaPostalAddress
        {
            BoxKind = ZaBoxKind.PrivateBag, BoxNumber = "X15", PostOffice = "Gardens", Unit = "1", Complex = "Kloof Centre", StreetNumber = "14",
            Street = "Kloof Street", Suburb = "Gardens", City = "Cape Town", PostalCode = "8001", Country = "NA",
        },
        BankAccountType = ZaBankAccountType.Savings,
        BranchCode = "051001",
        BankName = "Standard Bank",
        AccountHolder = "N Mokoena",
        HolderRelationship = ZaHolderRelationship.Joint,
        PayChanges = [new ZaPayChange { From = new DateTime(2025, 3, 1), Rate = 720_000m }],
        DaysPerWeek = 6m,
        WorksSundays = true,
        Allowances = [new ZaFixedAllowance { Kind = ZaAllowanceKind.CellPhone, Name = "Cell phone allowance", MonthlyAmount = 500m, MostlyBusiness = true }],
        CompanyCar = new ZaCompanyCar { DeterminedValue = 400_000m, MaintenancePlan = true, MostlyBusiness = true, EmployeePaysMonthly = 1_000m },
        Loans = [new ZaStaffLoan { Id = "LOAN-001", Name = "Staff loan", LentOn = new DateTime(2026, 3, 1), Amount = 27_000m, InterestRate = 0.05m, RepaymentPerPay = 1_000m }],
        Funds = [new ZaFundMembership { FundId = "pension", Basis = ZaFundBasis.AmountPerMonth, Employee = 4_875m, Employer = 4_875m }],
        MedicalAid = new ZaMedicalAid { FundId = "medical", Members = 3, MonthlyContribution = 6_900m, EmployerMonthly = 3_450m },
        Tax = new ZaTaxSettings
        {
            Method = ZaTaxMethod.DirectivePercent, DirectiveNumber = "0123456789ABCDE", DirectivePercent = 18m, DirectiveAmount = 1_200m,
            DirectiveTaxYear = 2027, ExtraPerPay = 100m,
        },
        Uif = new ZaUifSettings { Contributes = false, NotContributingReason = "01" },
        Eti = new ZaEtiSettings { EmployedFrom = new DateTime(2025, 8, 1), MonthsBeforeArgo = 7, Connected = true, DomesticWorker = true },
        Minimum = new ZaWageMeasure { Kind = ZaWageMeasureKind.Own, OwnHourly = 35m, Learnership = true },
        LeaveDaysAtStart = 6m,
        LeaveStartDate = new DateTime(2026, 3, 1),
        BeforeArgo = new ZaBeforeArgo
        {
            TaxYear = 2027, PeriodsPaid = 3, ByCode = new Dictionary<string, decimal> { ["3601"] = 195_000m, ["3701"] = 18_000m },
            Paye = 50_988.99m, UifEmployee = 531.36m, Sdl = 2_051.25m, MedicalCredit = 3_018m, AdditionalMedicalCredit = 843.15m,
        },
        Leaving = new ZaLeaving { LastDay = new DateTime(2027, 1, 29), Status = "06", Notes = "Moving to Durban" },
    };

    private static PayrollStatutoryLine Statutory(string code, string agency, decimal employee, decimal employer, decimal wages) => new()
    {
        Code = code, Name = code, AgencyId = agency, AgencyName = agency, Employee = employee, Employer = employer, Wages = wages,
    };

    private static ZaSeverance Severance() => new() { DirectiveNumber = "0000123456789AB", DirectiveIssuedOn = new DateTime(2027, 1, 20), Amount = 50_000m, Tax = 4_500m };

    private static ZaPayLine EveryPayLineField() => new()
    {
        Statutory =
        [
            Statutory("paye", "sars", 16_996.33m, 0m, 68_375m),
            Statutory("uif", "sars", 177.12m, 177.12m, 17_712m),
            Statutory("sdl", "sars", 0m, 683.75m, 68_375m),
            Statutory("pension", "fund:pension", 4_875m, 4_875m, 65_000m),
            Statutory("medical", "fund:medical", 3_450m, 3_450m, 0m),
        ],
        Frequency = PayFrequency.Monthly,
        PeriodsInYear = 12,
        TaxYear = 2027,
        Period = 10,
        Items =
        [
            new ZaPayItem { Code = "3607", Kind = ZaPayItemKind.Overtime, Name = "Overtime", Hours = 6m, Rate = 55.38m, Amount = 332.31m, Taxable = 332.31m, InGross = false, CoversPeriods = 3 },
        ],
        Recoveries = [new ZaRecovery { Code = ZaRecovery.LoanCode, LoanId = "LOAN-001", Name = "Staff loan", Amount = 1_000m }],
        Tax = new ZaTaxWorking
        {
            Method = ZaTaxMethod.DirectiveAmount, PeriodsInYear = 12, PeriodPortion = 0.5333m, Remuneration = 78_125m, Irregular = 22_000m, RetirementContributions = 9_750m,
            RetirementDeduction = 9_750m, Balance = 68_375m, AnnualEquivalent = 820_500m, AnnualTax = 216_028m, PeriodTax = 18_002.33m,
            IrregularTax = 5_720m, TaxBeforeCredits = 18_002.33m, MedicalCredit = 1_006m, AdditionalMedicalCredit = 281.05m,
            MedicalCreditUsed = 1_006m, AdditionalMedicalCreditUsed = 281.05m, Adjustment = 0.04m, Paye = 16_996.33m,
            DirectiveNumber = "0123456789ABCDE", FinalPeriod = true, EditionRevision = 2, EditionCarriedForward = true,
        },
        UifBase = 78_125m,
        UifCapped = 17_712m,
        SdlBase = 68_375m,
        OrdinaryHours = 195m,
        OvertimeHours = 6m,
        SundayHours = 5m,
        HolidayHours = 8m,
        LeaveTaken = 2m,
        LeaveBuilt = 1.25m,
        LeavePaidOut = 6.5m,
        CoidaEarnings = 65_000m,
        Severance = Severance(),
        BelowMinimumWage = true,
        Entries = new ZaPayEntries
        {
            DaysWithoutPay = 1m, OrdinaryHours = 40m, OvertimeHours = 6m, SundayHours = 5m, HolidayHours = 8m, LeaveDays = 2m,
            OneOffs = [new ZaOneOff { Kind = ZaOneOffKind.Commission, Amount = 13_500m, CoversPeriods = 3 }],
            CasualExempt = true, LeavePayoutDays = 6.5m, RecoverLoan = true, Severance = Severance(),
        },
    };

    private static ZaPayrollSetup EverySetupField() => new()
    {
        PayeReference = "7230767891",
        SdlReference = "L230767891",
        UifReference = "U230767891",
        TradingName = "Fynbos Bakery & Café",
        CompanyRegistration = "2018/123456/07",
        LabourUifReference = "264875/7",
        CoidaNumber = "990001234567",
        Sic7Code = "10710",
        ContactName = "Naledi Mokoena",
        ContactPosition = "Director",
        ContactPhone = "0214620188",
        ContactEmail = "accounts@fynbosbakery.co.za",
        MonthlyPayDay = 0,
        WeeklyPayDay = DayOfWeek.Thursday,
        FortnightFirstPayDay = new DateTime(2026, 3, 6),
        PayDayMoves = ZaPayDayMove.WorkingDayAfter,
        SdlRegistered = false,
        ClaimEti = false,
        Funds =
        [
            new ZaFund { Id = "provident", Name = "Protea Umbrella Provident Fund", Kind = ZaFundKind.Provident, Number = "PUPV-10482", DueDay = 10 },
            new ZaFund { Id = "medical", Name = "Protea Medical Scheme", Kind = ZaFundKind.MedicalAid, Number = "PMS-55031", DueDay = 15 },
        ],
    };

    private static ZaIssuedCertificate Certificate() => new()
    {
        Number = "723076789120270800000000000004", EmployeeId = "EMP-004", TaxYear = 2027, Period = "08", Kind = ZaCertificateKind.It3a,
        From = new DateTime(2026, 3, 1), To = new DateTime(2026, 8, 31), IssuedOn = new DateTime(2026, 10, 20),
    };

    private static ZaPayrollFilingRecords OneOfEachFilingRecord() => new()
    {
        Payments =
        [
            new PayrollPayment
            {
                Id = "PAY-1", AgencyId = "sars", PeriodStart = new DateTime(2026, 11, 1), PeriodEnd = new DateTime(2026, 11, 30),
                PaidOn = new DateTime(2026, 12, 4), Amount = 21_369.37m, Reference = "7230767891L26110043", ExpenseId = "EXP-1",
            },
        ],
        Returns = [new PayrollFiledReturn { Kind = ZaReturnKinds.Emp201, Key = "2026-11", FiledOn = new DateTime(2026, 12, 4), Reference = "7230767891L26110043" }],
        EtiMonths =
        [
            new ZaEtiMonth
            {
                Month = new DateTime(2026, 11, 1), BroughtForward = 10m, Calculated = 3_112.50m, Utilised = 3_100m, CarriedForward = 22.50m,
                Paye = 21_711.49m, Sdl = 1_353.26m, Uif = 1_417.12m,
            },
        ],
        Certificates = [Certificate() with { Cancelled = true }],
        NextCertificate = 7,
        NextUifFile = 10,
    };

    #endregion

    #region Comparing

    private static bool IsValue(Type type) =>
        type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime)
        || type == typeof(DateTimeOffset) || type == typeof(Guid) || type == typeof(TimeSpan);

    /// <summary>Every public settable property is equal after the round trip; on the South African types each must also differ from a new instance's, or the test could not tell a dropped field from a saved one.</summary>
    private static void AssertSameAndSet(object? expected, object? actual, string path, bool mustBeSet)
    {
        if (expected is null)
        {
            Assert.False(mustBeSet, $"{path} is not set, so the test can't tell whether it is saved.");
            Assert.Null(actual);
            return;
        }

        Assert.True(actual is not null, $"{path} did not come back.");
        Type type = expected.GetType();

        if (IsValue(type))
        {
            Assert.True(Equals(expected, actual), $"{path} was {expected} and came back as {actual}.");
            return;
        }

        if (expected is IDictionary dictionary)
        {
            var other = (IDictionary)actual;
            Assert.True(!mustBeSet || dictionary.Count > 0, $"{path} is empty, so the test can't tell whether it is saved.");
            Assert.Equal(dictionary.Count, other.Count);
            foreach (DictionaryEntry entry in dictionary)
                AssertSameAndSet(entry.Value, other[entry.Key], $"{path}[{entry.Key}]", mustBeSet);
            return;
        }

        if (expected is IList list)
        {
            var other = (IList)actual;
            Assert.True(!mustBeSet || list.Count > 0, $"{path} is empty, so the test can't tell whether it is saved.");
            Assert.Equal(list.Count, other.Count);
            for (int i = 0; i < list.Count; i++)
                AssertSameAndSet(list[i], other[i], $"{path}[{i}]", mustBeSet);
            return;
        }

        bool ours = type.Namespace == ZaNamespace;
        object? fresh = ours ? Activator.CreateInstance(type) : null;
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.SetMethod is not { IsPublic: true } || property.GetIndexParameters().Length > 0)
                continue;

            object? value = property.GetValue(expected);
            string at = $"{path}.{property.Name}";
            if (ours && IsValue(Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType))
                Assert.False(Equals(value, property.GetValue(fresh)), $"{at} is left as a new {type.Name} has it, so the test can't tell whether it is saved.");

            AssertSameAndSet(value, property.GetValue(actual), at, ours);
        }
    }

    #endregion
}
