using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Us;
using Xunit;
using CompanyInfo = ArgoBooks.Core.Models.CompanyInfo;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Employees and pay runs survive a save and a reopen.
///
/// A round trip is the only shape of test that catches an absent
/// write, because every in-memory assertion passes without it.
/// </summary>
public class PayrollPersistenceTests : IDisposable
{
    private readonly string _file = Path.Combine(
        Path.GetTempPath(), $"argo-payroll-{Guid.NewGuid():N}.argo");

    private readonly List<string> _temps = [];

    private static FileService Service() =>
        new(new CompressionService(), new FooterService(), new EncryptionService());

    private static Employee Person(string id, string name) => new()
    {
        Id = id,
        Name = name,
        Province = "AB",
        PayType = PayType.Salary,
        PayRate = 62_400m,
        PayFrequency = PayFrequency.Biweekly,
        Sin = "046454286",
        StandardHoursPerWeek = 37.5m,
    };

    private async Task<string> Open(FileService service)
    {
        string temp = await service.OpenCompanyAsync(_file);
        _temps.Add(temp);
        return temp;
    }

    [Fact]
    public async Task EmployeesAndPayRuns_SurviveASaveAndReopen()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Payroll Co");

        string temp = await Open(service);
        CompanyData data = await service.LoadCompanyDataAsync(temp);

        data.Employees.Add(Person("EMP-001", "Dana Smith"));
        data.Employees.Add(Person("EMP-002", "Chris Okafor"));

        var payroll = new PayrollService();
        PayRun run = payroll.CreateDraft(
            data, new DateTime(2026, 8, 14), new DateTime(2026, 8, 1), new DateTime(2026, 8, 14))!;

        payroll.Approve(run);
        data.PayRuns.Add(run);

        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        // A second open, which is what closing and reopening the app does.
        FileService reopened = Service();
        string temp2 = await Open(reopened);
        CompanyData loaded = await reopened.LoadCompanyDataAsync(temp2);

        Assert.Equal(2, loaded.Employees.Count);
        Assert.Contains(loaded.Employees, e => e.Name == "Dana Smith");

        PayRun saved = Assert.Single(loaded.PayRuns);
        Assert.Equal(PayRunStatus.Approved, saved.Status);
        Assert.Equal(2, saved.Lines.Count);
    }

    /// <summary>
    /// The figures, not just the records. An approved run's numbers are frozen so a stub
    /// reprinted next year still matches the one the employee was handed, which only holds if
    /// they are stored rather than recalculated on load.
    /// </summary>
    [Fact]
    public async Task AnApprovedRunsFigures_ComeBackUnchanged()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Payroll Co");

        string temp = await Open(service);
        CompanyData data = await service.LoadCompanyDataAsync(temp);
        data.Employees.Add(Person("EMP-001", "Dana Smith"));

        var payroll = new PayrollService();
        PayRun run = payroll.CreateDraft(
            data, new DateTime(2026, 8, 14), new DateTime(2026, 8, 1), new DateTime(2026, 8, 14))!;

        run.Lines[0].Bonus = 5_000m;
        payroll.Recalculate(data, run);
        payroll.Approve(run);
        data.PayRuns.Add(run);

        PayRunLine original = run.Lines[0];

        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        FileService reopened = Service();
        CompanyData loaded = await reopened.LoadCompanyDataAsync(await Open(reopened));

        PayRunLine line = loaded.PayRuns[0].Lines[0];

        Assert.Equal(original.GrossPay, line.GrossPay);
        Assert.Equal(original.Bonus, line.Bonus);
        Assert.Equal(original.CppEmployee, line.CppEmployee);
        Assert.Equal(original.EiEmployee, line.EiEmployee);
        Assert.Equal(original.FederalTax, line.FederalTax);
        Assert.Equal(original.ProvincialTax, line.ProvincialTax);
        Assert.Equal(original.NetPay, line.NetPay);
    }

    /// <summary>
    /// A file written before payroll shipped has neither JSON file in it. That has to open as a
    /// company with no employees rather than throwing.
    /// </summary>
    [Fact]
    public async Task ACompanySavedBeforePayrollExisted_StillOpens()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Old Co");

        string temp = await Open(service);

        File.Delete(Path.Combine(temp, "employees.json"));
        File.Delete(Path.Combine(temp, "payRuns.json"));

        CompanyData loaded = await service.LoadCompanyDataAsync(temp);

        Assert.Empty(loaded.Employees);
        Assert.Empty(loaded.PayRuns);
    }

    [Fact]
    public async Task FiledUsForms_SurviveASaveAndReopen()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Buckeye Bakery");

        string temp = await Open(service);
        CompanyData data = await service.LoadCompanyDataAsync(temp);
        UsFormFigures.MarkFiled(data, UsFormKind.Form941, 2027, 1, null, [new UsFormLine("2", "Wages", 4_000m)]);

        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        FileService reopened = Service();
        CompanyData loaded = await reopened.LoadCompanyDataAsync(await Open(reopened));

        UsFiledForm filed = Assert.Single(loaded.UsFiledForms!);
        Assert.Equal(UsFormKind.Form941, filed.Form);
        Assert.Equal(1, filed.Quarter);
        Assert.Equal(4_000m, filed.Figures["2"]);
    }

    [Fact]
    public async Task DataWithoutFiledForms_WritesNoFile()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Old Co");

        string temp = await Open(service);
        string path = Path.Combine(temp, "usFiledForms.json");
        CompanyData data = await service.LoadCompanyDataAsync(temp);

        Assert.Null(data.UsFiledForms);
        Assert.False(File.Exists(path));

        UsFormFigures.MarkFiled(data, UsFormKind.Form940, 2027, null, null, [new UsFormLine("3", "Payments", 8_000m)]);
        await service.SaveCompanyDataAsync(temp, data);
        Assert.True(File.Exists(path));

        // An undone filing puts the list back to null, and the next save into the same directory has to drop the file.
        data.UsFiledForms = null;
        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        Assert.False(File.Exists(path));
        FileService reopened = Service();
        Assert.Null((await reopened.LoadCompanyDataAsync(await Open(reopened))).UsFiledForms);
    }

    private static PayrollStatutoryLine Statutory(string code, string agency, decimal employee, decimal employer) => new()
    {
        Code = code, Name = code.ToUpperInvariant(), AgencyId = agency, AgencyName = agency.ToUpperInvariant(),
        Employee = employee, Employer = employer, Wages = 6_000m,
    };

    private static PayrollPayment Payment(string agency) => new()
    {
        Id = "PAY-" + agency, AgencyId = agency, PeriodStart = new DateTime(2026, 12, 1), PeriodEnd = new DateTime(2026, 12, 31),
        PaidOn = new DateTime(2027, 1, 7), Amount = 1_234.56m, Reference = "REF-" + agency, ExpenseId = "EXP-" + agency,
        Interest = 12.34m, InterestExpenseId = "EXP-INT-" + agency,
    };

    private static PayrollFiledReturn Filed(string kind, string key) => new()
    {
        Kind = kind, Key = key, FiledOn = new DateTime(2027, 1, 20), Reference = "ACK-" + kind,
    };

    private static string Json(object? value) => JsonSerializer.Serialize(value);

    [Fact]
    public async Task SouthAfricanSingaporeAndIrishPartsSurviveSaveAndReopen()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Three Countries Co");

        string temp = await Open(service);
        CompanyData data = await service.LoadCompanyDataAsync(temp);

        var za = new ZaEmployee { IdNumber = "8001015009087", PassportNumber = "M00012345", IncomeTaxNumber = "0001339050", BankAccountNumber = "62012345678" };
        var sg = new SgEmployee { IdNumber = "S1234567D", BankAccountNumber = "0123456789" };
        data.Employees.Add(new Employee { Id = "EMP-001", Name = "Thandi Nkosi", Za = za });
        data.Employees.Add(new Employee { Id = "EMP-002", Name = "Wei Ling Tan", Sg = sg });
        var ie = new IeEmployee { FirstName = "Siobhán", FamilyName = "Ní Bhriain", Ppsn = "1234567TA", EmploymentId = "1", Iban = "IE29AIBK93115212345678" };
        data.Employees.Add(new Employee { Id = "EMP-003", Name = "Siobhán Ní Bhriain", PayFrequency = PayFrequency.FourWeekly, Ie = ie });

        var zaLine = new ZaPayLine { Statutory = [Statutory("paye", "sars", 950m, 0m), Statutory("uif", "sars", 50m, 50m)] };
        var sgLine = new SgPayLine { Statutory = [Statutory("cpf", "cpf", 600m, 360m), Statutory("cdac", "cpf", 1m, 0m)] };
        var ieLine = new IePayLine
        {
            Frequency = PayFrequency.FourWeekly, TaxYear = 2026, PeriodNumber = 13, PeriodsInYear = 13, CashPay = 6_000m, NetPay = 4_600m,
            Statutory = [Statutory("income-tax", "revenue", 900m, 0m), Statutory("prsi", "revenue", 250m, 670m)],
        };
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001",
            PayDate = new DateTime(2026, 12, 31),
            Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine { EmployeeId = "EMP-001", GrossPay = 6_000m, NetPay = 5_000m, Za = zaLine },
                new PayRunLine { EmployeeId = "EMP-002", GrossPay = 6_000m, NetPay = 5_399m, Sg = sgLine },
                new PayRunLine { EmployeeId = "EMP-003", GrossPay = 6_000m, NetPay = 4_600m, Ie = ieLine },
            ],
            ZaRemittanceExpenseIds = new Dictionary<string, string> { ["sars"] = "EXP-sars" },
            SgRemittanceExpenseIds = new Dictionary<string, string> { ["cpf"] = "EXP-cpf" },
            IeRemittanceExpenseIds = new Dictionary<string, string> { ["revenue"] = "EXP-revenue" },
        });

        var zaSetup = new ZaPayrollSetup { PayeReference = "7000123456", SdlReference = "L000123456", UifReference = "U000123456" };
        var sgSetup = new SgPayrollSetup { Uen = "201912345K", CpfSubmissionNumber = "201912345K-PTE-01" };
        data.Settings.Company.ZaPayroll = zaSetup;
        data.Settings.Company.SgPayroll = sgSetup;
        var ieSetup = new IePayrollSetup { EmployerRegistrationNumber = "1234567TH" };
        data.Settings.Company.IePayroll = ieSetup;

        var zaFilings = new ZaPayrollFilingRecords { Payments = [Payment("sars")], Returns = [Filed("emp201", "2026-12")] };
        var sgFilings = new SgPayrollFilingRecords { Payments = [Payment("cpf")], Returns = [Filed("ir8a", "2026|IR8A")] };
        data.ZaPayrollFilings = zaFilings;
        data.SgPayrollFilings = sgFilings;
        var ieFilings = new IePayrollFilingRecords { Payments = [Payment("revenue")], Returns = [Filed("ie-statement", "2026-12")] };
        data.IePayrollFilings = ieFilings;

        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        FileService reopened = Service();
        CompanyData loaded = await reopened.LoadCompanyDataAsync(await Open(reopened));

        Assert.Equal(Json(za), Json(loaded.Employees.Single(e => e.Id == "EMP-001").Za));
        Assert.Equal(Json(sg), Json(loaded.Employees.Single(e => e.Id == "EMP-002").Sg));
        Assert.Null(loaded.Employees.Single(e => e.Id == "EMP-001").Sg);
        Assert.Null(loaded.Employees.Single(e => e.Id == "EMP-002").Za);
        Employee siobhan = loaded.Employees.Single(e => e.Id == "EMP-003");
        Assert.Equal(Json(ie), Json(siobhan.Ie));
        Assert.Equal(PayFrequency.FourWeekly, siobhan.PayFrequency);
        Assert.Null(siobhan.Sg);

        PayRun run = Assert.Single(loaded.PayRuns);
        Assert.Equal(Json(zaLine), Json(run.Lines[0].Za));
        Assert.Equal(Json(sgLine), Json(run.Lines[1].Sg));
        Assert.Equal(Json(ieLine), Json(run.Lines[2].Ie));
        Assert.Equal(1_820m, run.Lines[2].IeRemittance);
        Assert.Equal("EXP-revenue", run.IeRemittanceExpenseIds!["revenue"]);
        Assert.Equal(1_050m, run.Lines[0].ZaRemittance);
        Assert.Equal(961m, run.Lines[1].SgRemittance);
        Assert.Equal("EXP-sars", Assert.Single(run.ZaRemittanceExpenseIds!).Value);
        Assert.Equal("EXP-cpf", run.SgRemittanceExpenseIds!["cpf"]);

        Assert.Equal(Json(zaSetup), Json(loaded.Settings.Company.ZaPayroll));
        Assert.Equal(Json(sgSetup), Json(loaded.Settings.Company.SgPayroll));
        Assert.Equal(Json(ieSetup), Json(loaded.Settings.Company.IePayroll));

        Assert.Equal(zaFilings.Payments, loaded.ZaPayrollFilings!.Payments);
        Assert.Equal(zaFilings.Returns, loaded.ZaPayrollFilings.Returns);
        Assert.Equal(sgFilings.Payments, loaded.SgPayrollFilings!.Payments);
        Assert.Equal(sgFilings.Returns, loaded.SgPayrollFilings.Returns);
        Assert.Equal(12.34m, loaded.SgPayrollFilings.Payments[0].Interest);
        Assert.Equal("EXP-INT-cpf", loaded.SgPayrollFilings.Payments[0].InterestExpenseId);
        Assert.Equal(ieFilings.Payments, loaded.IePayrollFilings!.Payments);
        Assert.Equal(ieFilings.Returns, loaded.IePayrollFilings.Returns);

        string zaPath = Path.Combine(temp, "zaPayrollFilings.json");
        string sgPath = Path.Combine(temp, "sgPayrollFilings.json");
        string iePath = Path.Combine(temp, "iePayrollFilings.json");
        Assert.True(File.Exists(zaPath));
        Assert.True(File.Exists(sgPath));
        Assert.True(File.Exists(iePath));

        data.ZaPayrollFilings = null;
        data.SgPayrollFilings = null;
        data.IePayrollFilings = null;
        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        Assert.False(File.Exists(zaPath));
        Assert.False(File.Exists(sgPath));
        Assert.False(File.Exists(iePath));
        FileService third = Service();
        CompanyData again = await third.LoadCompanyDataAsync(await Open(third));
        Assert.Null(again.ZaPayrollFilings);
        Assert.Null(again.SgPayrollFilings);
        Assert.Null(again.IePayrollFilings);
    }

    // The file layout before South Africa, Singapore and Ireland is the same contract with every property they added taken out.
    private static readonly Dictionary<Type, string[]> AddedForSouthAfricaAndSingapore = new()
    {
        [typeof(Employee)] = [nameof(Employee.Za), nameof(Employee.Sg), nameof(Employee.Ie)],
        [typeof(PayRunLine)] = [nameof(PayRunLine.Za), nameof(PayRunLine.Sg), nameof(PayRunLine.Ie), nameof(PayRunLine.ZaRemittance), nameof(PayRunLine.SgRemittance), nameof(PayRunLine.IeRemittance), nameof(PayRunLine.NotionalPay)],
        [typeof(PayRun)] = [nameof(PayRun.ZaRemittanceExpenseIds), nameof(PayRun.SgRemittanceExpenseIds), nameof(PayRun.IeRemittanceExpenseIds)],
        [typeof(CompanyInfo)] = [nameof(CompanyInfo.ZaPayroll), nameof(CompanyInfo.SgPayroll), nameof(CompanyInfo.IePayroll)],
    };

    private static JsonSerializerOptions OptionsBeforeSouthAfricaAndSingapore() => new(FileService.JsonOptions)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                info =>
                {
                    if (!AddedForSouthAfricaAndSingapore.TryGetValue(info.Type, out string[]? added))
                    {
                        return;
                    }

                    foreach (JsonPropertyInfo property in info.Properties.Where(p => p.AttributeProvider is MemberInfo m && added.Contains(m.Name)).ToList())
                    {
                        info.Properties.Remove(property);
                    }
                }
            }
        }
    };

    private static void AddPayroll(CompanyData data, string country)
    {
        if (country == "Canada")
        {
            data.Employees.Add(Person("EMP-001", "Dana Smith"));
            var payroll = new PayrollService();
            PayRun canadian = payroll.CreateDraft(data, new DateTime(2026, 8, 14), new DateTime(2026, 8, 1), new DateTime(2026, 8, 14))!;
            payroll.Approve(canadian);
            data.PayRuns.Add(canadian);
            return;
        }

        bool us = country == "United States";
        data.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Sam Lee", PayType = PayType.Salary, PayRate = 52_000m, PayFrequency = PayFrequency.Biweekly,
            Us = us ? new UsEmployee { Ssn = "123456789" } : null,
            India = us ? null : new IndiaEmployee { Pan = "ABCDE1234F", PfMember = true, Uan = "100123456789" },
        });
        if (us)
        {
            data.Settings.Company.UsPayroll = new UsPayrollSetup();
        }
        else
        {
            data.Settings.Company.IndiaPayroll = new IndiaPayrollSetup();
        }

        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = new DateTime(2026, 12, 31), PeriodStart = new DateTime(2026, 12, 1), PeriodEnd = new DateTime(2026, 12, 31),
            Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeId = "EMP-001", GrossPay = 2_000m, NetPay = 1_700m,
                    Us = us ? new UsPayLine { Taxes = [new UsTaxLine { Code = "fit", Name = "Federal income tax", AgencyId = "irs", AgencyName = "IRS", Employee = 300m, TaxableWages = 2_000m }] } : null,
                    India = us ? null : new IndiaPayLine { Statutory = [new IndiaStatutoryLine { Code = "pf", Name = "PF", AgencyId = "epfo", AgencyName = "EPFO", Employee = 240m, Employer = 240m, Wages = 2_000m }] },
                },
            ],
            UsRemittanceExpenseIds = us ? new Dictionary<string, string> { ["irs"] = "EXP-001" } : null,
            IndiaRemittanceExpenseIds = us ? null : new Dictionary<string, string> { ["epfo"] = "EXP-001" },
        });
    }

    [Fact]
    public void TheEarlierLayoutLeavesOutEverySouthAfricanAndSingaporePart()
    {
        JsonSerializerOptions before = OptionsBeforeSouthAfricaAndSingapore();
        var info = new CompanyInfo { ZaPayroll = new ZaPayrollSetup(), SgPayroll = new SgPayrollSetup(), IePayroll = new IePayrollSetup() };
        var employee = new Employee { Id = "EMP-001", Za = new ZaEmployee(), Sg = new SgEmployee(), Ie = new IeEmployee() };
        var run = new PayRun
        {
            Id = "PR-0001",
            Lines = [new PayRunLine { EmployeeId = "EMP-001", Za = new ZaPayLine(), Sg = new SgPayLine(), Ie = new IePayLine() }],
            ZaRemittanceExpenseIds = new Dictionary<string, string> { ["sars"] = "EXP-001" },
            SgRemittanceExpenseIds = new Dictionary<string, string> { ["cpf"] = "EXP-002" },
            IeRemittanceExpenseIds = new Dictionary<string, string> { ["revenue"] = "EXP-003" },
        };

        string json = JsonSerializer.Serialize(info, before) + JsonSerializer.Serialize(employee, before) + JsonSerializer.Serialize(run, before);

        foreach (string name in new[] { "\"za\"", "\"sg\"", "\"ie\"", "\"zaPayroll\"", "\"sgPayroll\"", "\"iePayroll\"", "zaRemittance", "sgRemittance", "ieRemittance" })
        {
            Assert.DoesNotContain(name, json, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    [InlineData("India")]
    public async Task ACanadianUsOrIndianCompany_IsWrittenByteForByteAsBefore(string country)
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, country + " Co");
        string temp = await Open(service);
        CompanyData data = await service.LoadCompanyDataAsync(temp);
        data.Settings.Company.Country = country;
        AddPayroll(data, country);

        await service.SaveCompanyDataAsync(temp, data);

        JsonSerializerOptions before = OptionsBeforeSouthAfricaAndSingapore();
        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(data.Settings, before), File.ReadAllBytes(Path.Combine(temp, "appSettings.json")));
        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(data.Employees, before), File.ReadAllBytes(Path.Combine(temp, "employees.json")));
        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(data.PayRuns, before), File.ReadAllBytes(Path.Combine(temp, "payRuns.json")));
        Assert.False(File.Exists(Path.Combine(temp, "zaPayrollFilings.json")));
        Assert.False(File.Exists(Path.Combine(temp, "sgPayrollFilings.json")));
        Assert.False(File.Exists(Path.Combine(temp, "iePayrollFilings.json")));
    }

    public void Dispose()
    {
        foreach (string temp in _temps)
        {
            try { Directory.Delete(temp, recursive: true); } catch { /* best effort */ }
        }

        try { File.Delete(_file); } catch { /* best effort */ }

        GC.SuppressFinalize(this);
    }
}
