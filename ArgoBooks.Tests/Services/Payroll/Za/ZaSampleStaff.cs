using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The sample company Fynbos Bakery and its six employees, as section 3 of the design gives them, before any pay run.</summary>
internal static class ZaSampleStaff
{
    /// <summary>Payroll in Argo Books starts with the 2026/27 tax year, which is also the day the leave balances are given for.</summary>
    public static readonly DateTime PayrollStart = new(2026, 3, 1);

    public static CompanyData Company()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Fynbos Bakery (Pty) Ltd";
        company.Address = "14 Kloof Street, Gardens";
        company.City = "Cape Town";
        company.ProvinceState = "Western Cape";
        company.PostalCode = "8001";
        company.Country = "South Africa";
        company.Phone = "0214620188";
        company.Email = "accounts@fynbosbakery.co.za";
        data.Settings.Localization.Currency = "ZAR";
        data.Settings.Localization.DateFormat = "YYYY-MM-DD";
        company.ZaPayroll = Setup();

        Employee naledi = Person("001", "Naledi", "Mokoena", "8206140231080", new DateTime(1982, 6, 14), "0123456782", "Director",
            new DateTime(2019, 2, 1), PayType.Salary, PayFrequency.Monthly, 65_000m * 12, 45m, Home("7", "Upper Orange Street", "Oranjezicht", "8001"),
            new Bank(ZaBankAccountType.Current, "Standard Bank", "051001", "10045678901", "N Mokoena"),
            "naledi@fynbosbakery.co.za", "0825550101");
        naledi.Za!.Director = true;
        naledi.Za.Allowances.Add(new ZaFixedAllowance { Kind = ZaAllowanceKind.Travel, Name = "Travel allowance", MonthlyAmount = 6_000m });
        naledi.Za.Funds.Add(new ZaFundMembership { FundId = "pension", Basis = ZaFundBasis.PercentOfSalary, Employee = 7.5m, Employer = 7.5m });
        naledi.Za.MedicalAid = new ZaMedicalAid { FundId = "medical", Members = 3, MonthlyContribution = 6_900m, EmployerMonthly = 3_450m };

        Employee pieter = Person("002", "Pieter", "van der Merwe", "6003145107080", new DateTime(1960, 3, 14), "0305678120", "Head baker",
            new DateTime(2015, 6, 1), PayType.Salary, PayFrequency.Monthly, 28_000m * 12, 45m, Home("31", "Kloofnek Road", "Tamboerskloof", "8001"),
            new Bank(ZaBankAccountType.Current, "Absa", "632005", "4078123456", "P van der Merwe"),
            "pieter.vdm@example.co.za", "0825550112");
        pieter.Za!.PayChanges.Add(new ZaPayChange { From = new DateTime(2025, 3, 1), Rate = 26_500m * 12 });
        pieter.Za.PayChanges.Add(new ZaPayChange { From = PayrollStart, Rate = 28_000m * 12 });
        pieter.Za.Funds.Add(new ZaFundMembership { FundId = "provident", Basis = ZaFundBasis.PercentOfSalary, Employee = 5m, Employer = 5m });
        pieter.Za.MedicalAid = new ZaMedicalAid { FundId = "medical", Members = 2, MonthlyContribution = 3_100m };
        pieter.Za.Loans.Add(new ZaStaffLoan { Id = "LOAN-001", Name = "Staff loan", LentOn = PayrollStart, Amount = 27_000m, RepaymentPerPay = 1_000m });

        Employee ayesha = Person("003", "Ayesha", "Patel", "9509020449089", new DateTime(1995, 9, 2), "1044567897", "Café manager",
            new DateTime(2023, 5, 2), PayType.Salary, PayFrequency.Monthly, 22_000m * 12, 45m, Home("22", "Rose Street", "Bo-Kaap", "8001"),
            new Bank(ZaBankAccountType.Current, "FNB", "250655", "62012345678", "A Patel"),
            "ayesha.p@example.co.za", "0825550134");
        ayesha.Za!.Allowances.Add(new ZaFixedAllowance { Kind = ZaAllowanceKind.CellPhone, Name = "Cell phone allowance", MonthlyAmount = 500m });
        ayesha.Za.LeaveDaysAtStart = 0.75m;

        Employee sipho = Person("004", "Sipho", "Dlamini", "0204205822081", new DateTime(2002, 4, 20), "2013987652", "Baker's assistant",
            PayrollStart, PayType.Salary, PayFrequency.Monthly, 5_400m * 12, 40m, Home("45", "Mew Way", "Khayelitsha", "7784"),
            new Bank(ZaBankAccountType.Savings, "Capitec", "470010", "1452367890", "S Dlamini"),
            "sipho.d@example.co.za", "0835550145");

        Employee thabo = Person("005", "Thabo", "Nkosi", "9911055390081", new DateTime(1999, 11, 5), "3120045673", "Delivery driver",
            new DateTime(2025, 8, 1), PayType.Salary, PayFrequency.Monthly, 7_200m * 12, 45m, Home("12", "Klipfontein Road", "Athlone", "7764"),
            new Bank(ZaBankAccountType.Current, "Nedbank", "198765", "1187654321", "T Nkosi"),
            "thabo.n@example.co.za", "0845550156");
        thabo.Za!.Eti.MonthsBeforeArgo = 7;
        thabo.Za.LeaveDaysAtStart = 6m;

        ZaAddress leratoHome = Home("9", "Main Road", "Sea Point", "8005") with { Unit = "4", Complex = "Milkwood Court" };
        Employee lerato = Person("006", "Lerato", "Khumalo", "0501220688086", new DateTime(2005, 1, 22), "0228713400", "Barista",
            new DateTime(2026, 6, 29), PayType.Hourly, PayFrequency.Weekly, 32.00m, 40m, leratoHome,
            new Bank(ZaBankAccountType.Savings, "TymeBank", "678910", "51012345678", "L Khumalo"),
            "lerato.k@example.co.za", "0765550167");

        data.Employees.AddRange([naledi, pieter, ayesha, sipho, thabo, lerato]);
        return data;
    }

    private static ZaPayrollSetup Setup() => new()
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
        MonthlyPayDay = 25,
        WeeklyPayDay = DayOfWeek.Friday,
        PayDayMoves = ZaPayDayMove.WorkingDayBefore,
        SdlRegistered = true,
        ClaimEti = true,
        Funds =
        [
            new ZaFund { Id = "pension", Name = "Protea Umbrella Pension Fund", Kind = ZaFundKind.Pension, Number = "PUPF-10482", DueDay = 7 },
            new ZaFund { Id = "provident", Name = "Protea Umbrella Provident Fund", Kind = ZaFundKind.Provident, Number = "PUPV-10482", DueDay = 7 },
            new ZaFund { Id = "medical", Name = "Protea Medical Scheme", Kind = ZaFundKind.MedicalAid, Number = "PMS-55031", DueDay = 7 },
        ],
    };

    private sealed record Bank(ZaBankAccountType Type, string Name, string Branch, string Account, string Holder);

    private static ZaAddress Home(string number, string street, string suburb, string postalCode) => new()
    {
        StreetNumber = number,
        Street = street,
        Suburb = suburb,
        City = "Cape Town",
        PostalCode = postalCode,
        Country = "ZA",
    };

    private static Employee Person(
        string number, string firstNames, string surname, string idNumber, DateTime born, string taxNumber, string jobTitle,
        DateTime joined, PayType payType, PayFrequency frequency, decimal payRate, decimal hoursPerWeek, ZaAddress home, Bank bank, string email, string cell) => new()
    {
        Id = "EMP-" + number,
        EmployeeNumber = number,
        Name = firstNames + " " + surname,
        Province = string.Empty,
        PayType = payType,
        PayRate = payRate,
        PayFrequency = frequency,
        StandardHoursPerWeek = hoursPerWeek,
        StartDate = joined,
        Za = new ZaEmployee
        {
            FirstNames = firstNames,
            Surname = surname,
            Initials = firstNames[..1],
            Identity = ZaIdentityKind.SaId,
            IdNumber = idNumber,
            DateOfBirth = born,
            IncomeTaxNumber = taxNumber,
            JobTitle = jobTitle,
            Email = email,
            CellNumber = cell,
            Residential = home,
            BankAccountType = bank.Type,
            BankName = bank.Name,
            BranchCode = bank.Branch,
            BankAccountNumber = bank.Account,
            AccountHolder = bank.Holder,
            HolderRelationship = ZaHolderRelationship.Own,
            LeaveStartDate = PayrollStart,
        },
    };
}
