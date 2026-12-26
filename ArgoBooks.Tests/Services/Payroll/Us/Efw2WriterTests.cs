using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Efw2;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.ViewModels;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>A 2026 Ohio employer with two employees on one hand-built pay run, so every figure in the SSA files is hand arithmetic.</summary>
internal static class Efw2TestCompany
{
    public const int Year = 2026;

    public static readonly UsPayrollRateService Rates = UsTestPayroll.Rates();

    public static readonly Efw2Submitter Submitter = new("ab12cd34", "Pat Lee", "(614) 555-0100", "Pat.Lee@BuckeyeBakery.com");

    public static CompanyData Create() => Fill(new CompanyData());

    public static CompanyData Fill(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = "Buckeye Bakery";
        company.Country = "United States";
        company.Ein = "12-3456789";
        company.Address = "200 Front Street";
        company.City = "Columbus";
        company.ProvinceState = "OH";
        company.PostalCode = "43215-1234";
        company.UsPayroll = new UsPayrollSetup
        {
            States = [new UsStateAccount { State = "OH", WithholdingAccountNumber = "51-123456" }],
        };

        data.Employees.Add(new Employee
        {
            Id = "EMP-001",
            Name = "Casey R Jones",
            Province = "OH",
            Address = new Address { Street = "1 High Street", City = "Columbus", State = "OH", ZipCode = "43215" },
            Us = new UsEmployee { Ssn = "123-45-6789", RetirementPlan = true },
        });
        data.Employees.Add(new Employee
        {
            Id = "EMP-002",
            Name = "Dana Smith Jr.",
            Province = "OH",
            Address = new Address { Street = "45 Oak Avenue Apt 3", City = "Dublin", State = "OH", ZipCode = "43017" },
            Us = new UsEmployee { Ssn = "234567890" },
        });

        // Casey: $2,000.00 gross less a $100.00 401(k) deferral; Dana: $3,000.50 gross less a $50.00 HSA deduction, $25.00 employer HSA and $300.00 overtime pay.
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            Line("EMP-001", "Casey R Jones", 2000m,
                [Tax("federal", 1900m, 150m), Tax("social-security", 2000m, 124m, 124m), Tax("medicare", 2000m, 29m, 29m), Tax("state:OH", 1900m, 57m)],
                [new UsDeductionLine { Kind = UsDeductionKind.Traditional401k, Amount = 100m }]),
            Line("EMP-002", "Dana Smith Jr.", 3000.50m,
                [Tax("federal", 2950.50m, 312.25m), Tax("social-security", 2950.50m, 182.93m, 182.93m), Tax("medicare", 2950.50m, 42.78m, 42.78m), Tax("state:OH", 2950.50m, 88.52m)],
                [new UsDeductionLine { Kind = UsDeductionKind.Hsa, Amount = 50m }],
                employerHsa: 25m, overtimePay: 300m)));

        return data;
    }

    public static PayRun Run(string id, DateTime payDate, params PayRunLine[] lines) => new()
    {
        Id = id,
        PayDate = payDate,
        PeriodStart = payDate.AddDays(-13),
        PeriodEnd = payDate,
        Status = PayRunStatus.Approved,
        RateEditionId = "US-2026-07",
        Lines = [.. lines],
    };

    public static PayRunLine Line(string employeeId, string name, decimal gross, List<UsTaxLine> taxes, List<UsDeductionLine> deductions,
        decimal employerHsa = 0m, decimal overtimePay = 0m, string province = "OH") => new()
    {
        EmployeeId = employeeId,
        EmployeeName = name,
        Province = province,
        GrossPay = gross,
        Us = new UsPayLine { Taxes = taxes, Deductions = deductions, EmployerHsa = employerHsa, OvertimePay = overtimePay },
    };

    public static UsTaxLine Tax(string code, decimal wages, decimal employee, decimal employer = 0m) => new()
    {
        Code = code,
        AgencyId = code.StartsWith("state:", StringComparison.Ordinal) || code.StartsWith("sui:", StringComparison.Ordinal) ? code : "irs",
        TaxableWages = wages,
        Employee = employee,
        Employer = employer,
    };

    /// <summary>The file's records, each checked to end with a carriage return and line feed.</summary>
    public static IReadOnlyList<string> Records(byte[] file, int length)
    {
        var text = Encoding.ASCII.GetString(file);
        Assert.Equal(file.Length, text.Length);
        Assert.Equal(0, text.Length % (length + 2));

        var records = new List<string>();
        for (var at = 0; at < text.Length; at += length + 2)
        {
            Assert.Equal("\r\n", text.Substring(at + length, 2));
            records.Add(text.Substring(at, length));
        }

        return records;
    }

    /// <summary>The positions the specification gives, counted from 1 and both ends included.</summary>
    public static string Field(string record, int from, int to) => record.Substring(from - 1, to - from + 1);

    public static string Blanks(int count) => new(' ', count);
}

// Field positions are from SSA Publication 42-007, EFW2 Tax Year 2026: RA section 4.5, RE 4.6, RW 4.7, RO 4.8, RT 4.10, RU 4.11, RF 4.13.
public class Efw2WriterTests
{
    private static IReadOnlyList<string> Write(CompanyData? data = null) =>
        Efw2TestCompany.Records(
            Efw2Writer.Write(data ?? Efw2TestCompany.Create(), Efw2TestCompany.Year, Efw2TestCompany.Submitter, Efw2TestCompany.Rates), 512);

    private static string Field(string record, int from, int to) => Efw2TestCompany.Field(record, from, to);

    private static string Blanks(int count) => Efw2TestCompany.Blanks(count);

    [Fact]
    public void EveryRecordIs512CharactersEndedByCarriageReturnLineFeed()
    {
        var records = Write();

        // Section 3.2: RA, then RE, each RW with its RO straight after, RT, RU because an RO was written, and RF last.
        Assert.Equal(["RA", "RE", "RW", "RW", "RO", "RT", "RU", "RF"], records.Select(r => r[..2]).ToArray());
        Assert.All(records, r => Assert.Equal(512, r.Length));
    }

    [Fact]
    public void RaRecordHoldsTheSubmitter()
    {
        var ra = Write()[0];

        Assert.Equal("123456789", Field(ra, 3, 11));
        Assert.Equal("AB12CD34", Field(ra, 12, 19));
        Assert.Equal(Blanks(9), Field(ra, 20, 28));
        Assert.Equal("0", Field(ra, 29, 29));
        Assert.Equal(Blanks(6), Field(ra, 30, 35));
        Assert.Equal("99", Field(ra, 36, 37));
        Assert.Equal("BUCKEYE BAKERY".PadRight(57), Field(ra, 38, 94));
        Assert.Equal(Blanks(22), Field(ra, 95, 116));
        Assert.Equal("200 FRONT STREET".PadRight(22), Field(ra, 117, 138));
        Assert.Equal("COLUMBUS".PadRight(22), Field(ra, 139, 160));
        Assert.Equal("OH", Field(ra, 161, 162));
        Assert.Equal("43215", Field(ra, 163, 167));
        Assert.Equal("1234", Field(ra, 168, 171));
        Assert.Equal(Blanks(45), Field(ra, 172, 216));
        Assert.Equal("BUCKEYE BAKERY".PadRight(57), Field(ra, 217, 273));
        Assert.Equal(Blanks(22), Field(ra, 274, 295));
        Assert.Equal("200 FRONT STREET".PadRight(22), Field(ra, 296, 317));
        Assert.Equal("COLUMBUS".PadRight(22), Field(ra, 318, 339));
        Assert.Equal("OH", Field(ra, 340, 341));
        Assert.Equal("43215", Field(ra, 342, 346));
        Assert.Equal("1234", Field(ra, 347, 350));
        Assert.Equal(Blanks(45), Field(ra, 351, 395));
        Assert.Equal("PAT LEE".PadRight(27), Field(ra, 396, 422));
        Assert.Equal("6145550100".PadRight(15), Field(ra, 423, 437));
        Assert.Equal(Blanks(8), Field(ra, 438, 445));

        // The e-mail address alone keeps its lower-case letters.
        Assert.Equal("Pat.Lee@BuckeyeBakery.com".PadRight(40), Field(ra, 446, 485));
        Assert.Equal(Blanks(14), Field(ra, 486, 499));
        Assert.Equal("L", Field(ra, 500, 500));
        Assert.Equal(Blanks(12), Field(ra, 501, 512));
    }

    [Fact]
    public void ReRecordHoldsTheEmployer()
    {
        var re = Write()[1];

        Assert.Equal("2026", Field(re, 3, 6));
        Assert.Equal(" ", Field(re, 7, 7));
        Assert.Equal("123456789", Field(re, 8, 16));
        Assert.Equal(Blanks(9), Field(re, 17, 25));
        Assert.Equal("0", Field(re, 26, 26));
        Assert.Equal(Blanks(13), Field(re, 27, 39));
        Assert.Equal("BUCKEYE BAKERY".PadRight(57), Field(re, 40, 96));
        Assert.Equal(Blanks(22), Field(re, 97, 118));
        Assert.Equal("200 FRONT STREET".PadRight(22), Field(re, 119, 140));
        Assert.Equal("COLUMBUS".PadRight(22), Field(re, 141, 162));
        Assert.Equal("OH", Field(re, 163, 164));
        Assert.Equal("43215", Field(re, 165, 169));
        Assert.Equal("1234", Field(re, 170, 173));
        Assert.Equal("N", Field(re, 174, 174));
        Assert.Equal(Blanks(44), Field(re, 175, 218));
        Assert.Equal("R", Field(re, 219, 219));
        Assert.Equal(" ", Field(re, 220, 220));
        Assert.Equal("0", Field(re, 221, 221));
        Assert.Equal("PAT LEE".PadRight(27), Field(re, 222, 248));
        Assert.Equal("6145550100".PadRight(15), Field(re, 249, 263));
        Assert.Equal(Blanks(15), Field(re, 264, 278));
        Assert.Equal("Pat.Lee@BuckeyeBakery.com".PadRight(40), Field(re, 279, 318));
        Assert.Equal(Blanks(194), Field(re, 319, 512));
    }

    [Fact]
    public void ReRecordMarksAForm944Employer()
    {
        var data = Efw2TestCompany.Create();
        data.Settings.Company.UsPayroll!.FilesForm944 = true;

        // Appendix E: F is Regular (Form 944).
        Assert.Equal("F", Field(Write(data)[1], 219, 219));
    }

    [Fact]
    public void RwRecordsHoldEachEmployeesW2()
    {
        var records = Write();
        var casey = records[2];
        var dana = records[3];

        Assert.Equal("123456789", Field(casey, 3, 11));
        Assert.Equal("CASEY".PadRight(15), Field(casey, 12, 26));
        Assert.Equal("R".PadRight(15), Field(casey, 27, 41));
        Assert.Equal("JONES".PadRight(20), Field(casey, 42, 61));
        Assert.Equal(Blanks(4), Field(casey, 62, 65));
        Assert.Equal(Blanks(22), Field(casey, 66, 87));
        Assert.Equal("1 HIGH STREET".PadRight(22), Field(casey, 88, 109));
        Assert.Equal("COLUMBUS".PadRight(22), Field(casey, 110, 131));
        Assert.Equal("OH", Field(casey, 132, 133));
        Assert.Equal("43215", Field(casey, 134, 138));
        Assert.Equal(Blanks(49), Field(casey, 139, 187));

        // $1,900.00 is $2,000.00 less the $100.00 deferral; cents with the decimal point assumed, right-justified and zero-filled.
        Assert.Equal("00000190000", Field(casey, 188, 198));
        Assert.Equal("00000015000", Field(casey, 199, 209));
        Assert.Equal("00000200000", Field(casey, 210, 220));
        Assert.Equal("00000012400", Field(casey, 221, 231));
        Assert.Equal("00000200000", Field(casey, 232, 242));
        Assert.Equal("00000002900", Field(casey, 243, 253));
        Assert.Equal("00000000000", Field(casey, 254, 264));
        Assert.Equal(Blanks(11), Field(casey, 265, 275));
        Assert.Equal("00000000000", Field(casey, 276, 286));
        Assert.Equal("00000010000", Field(casey, 287, 297));
        Assert.Equal(Blanks(11), Field(casey, 342, 352));
        Assert.Equal("00000000000", Field(casey, 364, 374));
        Assert.Equal(Blanks(11), Field(casey, 397, 407));
        Assert.Equal("00000000000", Field(casey, 474, 484));
        Assert.Equal(" ", Field(casey, 485, 485));
        Assert.Equal("0", Field(casey, 486, 486));
        Assert.Equal(" ", Field(casey, 487, 487));
        Assert.Equal("1", Field(casey, 488, 488));
        Assert.Equal("0", Field(casey, 489, 489));
        Assert.Equal(Blanks(23), Field(casey, 490, 512));

        Assert.Equal("234567890", Field(dana, 3, 11));
        Assert.Equal("DANA".PadRight(15), Field(dana, 12, 26));
        Assert.Equal(Blanks(15), Field(dana, 27, 41));
        Assert.Equal("SMITH".PadRight(20), Field(dana, 42, 61));
        Assert.Equal("JR  ", Field(dana, 62, 65));
        Assert.Equal("45 OAK AVENUE APT 3".PadRight(22), Field(dana, 88, 109));
        Assert.Equal("DUBLIN".PadRight(22), Field(dana, 110, 131));
        Assert.Equal("43017", Field(dana, 134, 138));
        Assert.Equal("00000295050", Field(dana, 188, 198));
        Assert.Equal("00000031225", Field(dana, 199, 209));
        Assert.Equal("00000295050", Field(dana, 210, 220));
        Assert.Equal("00000018293", Field(dana, 221, 231));
        Assert.Equal("00000295050", Field(dana, 232, 242));
        Assert.Equal("00000004278", Field(dana, 243, 253));
        Assert.Equal("00000000000", Field(dana, 287, 297));

        // Code W is the $50.00 HSA deduction plus the employer's $25.00.
        Assert.Equal("00000007500", Field(dana, 364, 374));
        Assert.Equal("0", Field(dana, 488, 488));
    }

    [Fact]
    public void RoRecordCarriesQualifiedOvertime()
    {
        var records = Write();
        var ro = records[4];
        var ru = records[6];

        Assert.Equal(Blanks(9), Field(ro, 3, 11));
        Assert.Equal("00000000000", Field(ro, 45, 55));

        // Code TT is the half-time premium: a third of $300.00 overtime pay.
        Assert.Equal("00000010000", Field(ro, 243, 253));
        Assert.Equal("00000000000", Field(ro, 23, 33));
        Assert.Equal(Blanks(21), Field(ro, 254, 274));
        Assert.Equal(Blanks(11), Field(ro, 352, 362));
        Assert.Equal(Blanks(128), Field(ro, 385, 512));

        Assert.Equal("0000001", Field(ru, 3, 9));
        Assert.Equal("000000000010000", Field(ru, 325, 339));
        Assert.Equal("000000000000000", Field(ru, 25, 39));
        Assert.Equal(Blanks(15), Field(ru, 340, 354));
        Assert.Equal(Blanks(23), Field(ru, 490, 512));
    }

    [Fact]
    public void RtTotalsTheTwoEmployees()
    {
        var rt = Write()[5];

        Assert.Equal("0000002", Field(rt, 3, 9));
        Assert.Equal("000000000485050", Field(rt, 10, 24)); // 1,900.00 + 2,950.50
        Assert.Equal("000000000046225", Field(rt, 25, 39)); // 150.00 + 312.25
        Assert.Equal("000000000495050", Field(rt, 40, 54)); // 2,000.00 + 2,950.50
        Assert.Equal("000000000030693", Field(rt, 55, 69)); // 124.00 + 182.93
        Assert.Equal("000000000495050", Field(rt, 70, 84));
        Assert.Equal("000000000007178", Field(rt, 85, 99)); // 29.00 + 42.78
        Assert.Equal(Blanks(15), Field(rt, 115, 129));
        Assert.Equal("000000000010000", Field(rt, 145, 159));
        Assert.Equal(Blanks(15), Field(rt, 220, 234));
        Assert.Equal("000000000007500", Field(rt, 250, 264));
        Assert.Equal(Blanks(98), Field(rt, 415, 512));
    }

    [Fact]
    public void RtTotalsEqualTheRwSums()
    {
        var records = Write();
        var rws = records.Where(r => r.StartsWith("RW", StringComparison.Ordinal)).ToList();
        var rt = records.Single(r => r.StartsWith("RT", StringComparison.Ordinal));

        // Each RW money field and the RT field that totals it, from the two sections' tables.
        (int Rw, int Rt)[] pairs =
        [
            (188, 10), (199, 25), (210, 40), (221, 55), (232, 70), (243, 85), (254, 100), (276, 130), (287, 145), (298, 160),
            (309, 175), (320, 190), (331, 205), (353, 235), (364, 250), (375, 265), (386, 280), (463, 295), (408, 310),
            (419, 340), (430, 355), (441, 370), (452, 385), (474, 400),
        ];

        foreach (var (rw, total) in pairs)
        {
            var sum = rws.Sum(r => long.Parse(Field(r, rw, rw + 10)));
            Assert.Equal(sum, long.Parse(Field(rt, total, total + 14)));
        }

        Assert.Equal(rws.Count, int.Parse(Field(rt, 3, 9)));
    }

    /// <summary>One run for Dana with $350.00 of cash tips, $100.00 of them counted for Social Security, and tip tax the pay could not cover.</summary>
    private static CompanyData Tipped()
    {
        var data = Efw2TestCompany.Create();
        data.PayRuns.Clear();
        data.Employees.Single(e => e.Id == "EMP-002").Us!.TippedOccupationCode = "102";

        var socialSecurity = Efw2TestCompany.Tax("social-security", 600m, 37.20m, 37.20m);
        socialSecurity.TipWages = 100m;
        socialSecurity.TipShortfall = 23.53m;
        var medicare = Efw2TestCompany.Tax("medicare", 600m, 8.70m, 8.70m);
        medicare.TipWages = 350m;
        medicare.TipShortfall = 14.50m;

        var line = Efw2TestCompany.Line("EMP-002", "Dana Smith Jr.", 600m,
            [Efw2TestCompany.Tax("federal", 600m, 50m), socialSecurity, medicare], []);
        line.Us!.CashTips = 350m;
        line.Us.TaxedCashTips = 350m;
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Efw2TestCompany.Year, 8, 14), line));
        return data;
    }

    private static string Record(IReadOnlyList<string> records, string identifier) =>
        records.Single(r => r.StartsWith(identifier, StringComparison.Ordinal));

    [Fact]
    public void RwCarriesSocialSecurityTipsAndOccupation()
    {
        var rw = Record(Write(Tipped()), "RW");

        Assert.Equal("00000010000", Field(rw, 254, 264));
        Assert.Equal("102", Field(rw, 490, 492));
        Assert.Equal(Blanks(3), Field(rw, 493, 495));
    }

    [Fact]
    public void RoCarriesCodesAAndBAndTP()
    {
        var ro = Record(Write(Tipped()), "RO");

        Assert.Equal("00000002353", Field(ro, 155, 165));
        Assert.Equal("00000001450", Field(ro, 166, 176));
        Assert.Equal("00000035000", Field(ro, 232, 242));
        Assert.Equal("00000000000", Field(ro, 23, 33));
    }

    [Fact]
    public void NoTipsWritesNoRo()
    {
        var data = Efw2TestCompany.Create();
        data.PayRuns.Clear();
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Efw2TestCompany.Year, 8, 14),
            Efw2TestCompany.Line("EMP-002", "Dana Smith Jr.", 600m,
                [Efw2TestCompany.Tax("federal", 600m, 50m), Efw2TestCompany.Tax("social-security", 600m, 37.20m, 37.20m), Efw2TestCompany.Tax("medicare", 600m, 8.70m, 8.70m)], [])));

        Assert.Equal(["RA", "RE", "RW", "RT", "RF"], Write(data).Select(r => r[..2]).ToArray());
    }

    [Fact]
    public void TotalsCarryTips()
    {
        var records = Write(Tipped());
        var rt = Record(records, "RT");
        var ru = Record(records, "RU");

        Assert.Equal("000000000010000", Field(rt, 100, 114));
        Assert.Equal("000000000002353", Field(ru, 205, 219));
        Assert.Equal("000000000001450", Field(ru, 220, 234));
        Assert.Equal("000000000035000", Field(ru, 310, 324));
        Assert.Equal("000000000000000", Field(ru, 25, 39));
    }

    [Fact]
    public void RfCountsTheRwRecords()
    {
        var rf = Write()[^1];

        Assert.Equal("RF", Field(rf, 1, 2));
        Assert.Equal(Blanks(5), Field(rf, 3, 7));
        Assert.Equal("000000002", Field(rf, 8, 16));
        Assert.Equal(Blanks(496), Field(rf, 17, 512));
    }

    [Fact]
    public void LeavesOutTheW2sAlreadySent()
    {
        var data = Efw2TestCompany.Create();
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Efw2TestCompany.Year, null, null,
            UsFormFigures.W2Lines(UsFormFigures.W2s(data, Efw2TestCompany.Year, Efw2TestCompany.Rates)));

        Assert.Throws<InvalidOperationException>(() => Write(data));

        UsYearEndSsaFileTests.AddLateHire(data);
        var records = Write(data);

        Assert.Equal(["RA", "RE", "RW", "RT", "RF"], records.Select(r => r[..2]).ToArray());
        Assert.Equal("345678901", Field(records[2], 3, 11));
    }

    [Fact]
    public void AnEmployeeWithoutAValidSsnGetsAppliedForAndIsLeftOutOfTheFile()
    {
        var data = Efw2TestCompany.Create();
        var dana = data.Employees.Single(e => e.Id == "EMP-002");
        dana.Us!.Ssn = string.Empty;

        // The General Instructions for Forms W-2 and W-3, box a: "Applied For" when the number has not arrived in time.
        Assert.Equal("Applied For", W2PdfRenderer.BoxA(dana));
        Assert.Equal("123-45-6789", W2PdfRenderer.BoxA(data.Employees.Single(e => e.Id == "EMP-001")));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(
            W2PdfRenderer.Render(data, UsFormFigures.W2s(data, Efw2TestCompany.Year, Efw2TestCompany.Rates)), 0, 4));

        var rw = Assert.Single(Write(data), r => r.StartsWith("RW", StringComparison.Ordinal));
        Assert.Equal("123456789", Field(rw, 3, 11));
        Assert.Equal(["EMP-001"], Efw2Writer.Sendable(data, Efw2TestCompany.Year, Efw2TestCompany.Rates).Select(w => w.Employee.Id));
    }

    [Theory]
    [InlineData("123-45-6789", true)]
    [InlineData("123456789", true)]
    [InlineData("", false)]
    [InlineData("12345678", false)]
    [InlineData("000-12-3456", false)]
    [InlineData("666-12-3456", false)]
    [InlineData("912-34-5678", false)]
    public void AnSsnIsNineDigitsThatTheSsaIssues(string ssn, bool valid) =>
        Assert.Equal(valid, Efw2Writer.IsValidSsn(ssn));

    [Fact]
    public void RefusesAYearWithoutAPublishedSpecification()
    {
        Assert.False(Efw2Writer.Supports(2027));
        Assert.Throws<NotSupportedException>(() =>
            Efw2Writer.Write(Efw2TestCompany.Create(), 2027, Efw2TestCompany.Submitter, Efw2TestCompany.Rates));
    }

    [Fact]
    public void AForeignHomeAddressGoesInTheForeignFieldsWithTheSsasCountryCode()
    {
        var data = Efw2TestCompany.Create();
        data.Employees.Single(e => e.Id == "EMP-001").Address =
            new Address { Street = "1010 Clear Street", City = "Ottawa", State = "ON", ZipCode = "K1A 0B1", Country = "Canada" };

        var casey = Write(data)[2];

        // Section 4.2.3: state and ZIP blank, the province and postal code in the foreign fields, and the Appendix G country code.
        Assert.Equal("1010 CLEAR STREET".PadRight(22), Field(casey, 88, 109));
        Assert.Equal("OTTAWA".PadRight(22), Field(casey, 110, 131));
        Assert.Equal(Blanks(16), Field(casey, 132, 147));
        Assert.Equal("ON".PadRight(23), Field(casey, 148, 170));
        Assert.Equal("K1A 0B1".PadRight(15), Field(casey, 171, 185));
        Assert.Equal("CA", Field(casey, 186, 187));
    }

    [Fact]
    public void AForeignCompanyAddressGoesInTheForeignFieldsOfTheRaAndRe()
    {
        var data = Efw2TestCompany.Create();
        var company = data.Settings.Company;
        company.Address = "Unter den Linden 77";
        company.City = "Berlin";
        company.ProvinceState = "Berlin";
        company.PostalCode = "10117";
        company.Country = "Germany";

        var records = Write(data);
        var ra = records[0];
        var re = records[1];

        // Appendix G gives Germany as GM, not its ISO code DE.
        Assert.Equal(Blanks(16), Field(ra, 161, 176));
        Assert.Equal("BERLIN".PadRight(23), Field(ra, 177, 199));
        Assert.Equal("10117".PadRight(15), Field(ra, 200, 214));
        Assert.Equal("GM", Field(ra, 215, 216));
        Assert.Equal(Blanks(16), Field(ra, 340, 355));
        Assert.Equal("BERLIN".PadRight(23), Field(ra, 356, 378));
        Assert.Equal("10117".PadRight(15), Field(ra, 379, 393));
        Assert.Equal("GM", Field(ra, 394, 395));
        Assert.Equal(Blanks(11), Field(re, 163, 173));
        Assert.Equal("BERLIN".PadRight(23), Field(re, 179, 201));
        Assert.Equal("10117".PadRight(15), Field(re, 202, 216));
        Assert.Equal("GM", Field(re, 217, 218));
    }

    [Theory]
    [InlineData("Madonna", "", "", "MADONNA", "")]
    [InlineData("John Jr", "", "", "JOHN", "JR")]
    [InlineData("Dana Smith Jr.", "DANA", "", "SMITH", "JR")]
    [InlineData("Robert Lee Smith III", "ROBERT", "LEE", "SMITH", "III")]
    [InlineData("D'Andre O'Neil Sr.", "D'ANDRE", "", "O'NEIL", "SR")]
    [InlineData("Maria de la Cruz", "MARIA", "", "DE LA CRUZ", "")]
    [InlineData("Ludwig van Beethoven II", "LUDWIG", "", "VAN BEETHOVEN", "II")]
    [InlineData("Anh Van Nguyen", "ANH", "VAN", "NGUYEN", "")]
    [InlineData("Kim V", "KIM", "", "V", "")]
    [InlineData("Casey R Jones", "CASEY", "R", "JONES", "")]
    public void TheNameGoesInTheSsasNameFields(string name, string first, string middle, string last, string suffix)
    {
        var data = Efw2TestCompany.Create();
        data.Employees.Single(e => e.Id == "EMP-001").Name = name;

        var casey = Write(data).Single(r => r.StartsWith("RW123456789", StringComparison.Ordinal));

        // Section 4.7: the last name is required, and a suffix such as JR or SR has its own field.
        Assert.Equal(first.PadRight(15), Field(casey, 12, 26));
        Assert.Equal(middle.PadRight(15), Field(casey, 27, 41));
        Assert.Equal(last.PadRight(20), Field(casey, 42, 61));
        Assert.Equal(suffix.PadRight(4), Field(casey, 62, 65));
    }

    [Theory]
    [InlineData("1 Executive Plaza Suite 4000", "SUITE 4000", "1 EXECUTIVE PLAZA")]
    [InlineData("4500 Old Mill Road North Apt 12", "APT 12", "4500 OLD MILL ROAD N")]
    [InlineData("Acme Tower, 100 Main Street", "ACME TOWER", "100 MAIN STREET")]
    [InlineData("100 Main Street 2nd Floor Rear", "2ND FLOOR REAR", "100 MAIN STREET")]
    [InlineData("12 Long Meadow Lane East", "", "12 LONG MEADOW LANE E")]
    [InlineData("45 Oak Avenue Apt 3", "", "45 OAK AVENUE APT 3")]
    [InlineData("200 Front Street", "", "200 FRONT STREET")]
    public void AStreetTooLongForTheDeliveryAddressPutsTheSuiteInTheLocationAddress(string street, string location, string delivery)
    {
        var data = Efw2TestCompany.Create();
        data.Employees.Single(e => e.Id == "EMP-001").Address.Street = street;

        var casey = Write(data)[2];

        Assert.Equal(location.PadRight(22), Field(casey, 66, 87));
        Assert.Equal(delivery.PadRight(22), Field(casey, 88, 109));
    }

    [Fact]
    public void AFullStateNameIsWrittenAsItsCode()
    {
        var data = Efw2TestCompany.Create();
        data.Settings.Company.ProvinceState = "Ohio";
        data.Employees.Single(e => e.Id == "EMP-001").Address.State = "ohio";

        var records = Write(data);

        Assert.Equal("OH", Field(records[0], 161, 162));
        Assert.Equal("OH", Field(records[1], 163, 164));
        Assert.Equal("OH", Field(records[2], 132, 133));
    }

    [Fact]
    public void APhoneExtensionGoesInItsOwnField()
    {
        var submitter = Efw2TestCompany.Submitter with { ContactPhone = "614-555-0100 ext. 23" };

        var records = Efw2TestCompany.Records(Efw2Writer.Write(Efw2TestCompany.Create(), Efw2TestCompany.Year, submitter, Efw2TestCompany.Rates), 512);

        Assert.Equal("6145550100".PadRight(15), Field(records[0], 423, 437));
        Assert.Equal("23".PadRight(5), Field(records[0], 438, 442));
        Assert.Equal("6145550100".PadRight(15), Field(records[1], 249, 263));
        Assert.Equal("23".PadRight(5), Field(records[1], 264, 268));
    }

    [Theory]
    [InlineData("(614) 555-0100", "6145550100", "")]
    [InlineData("614-555-0100 x 23", "6145550100", "23")]
    [InlineData("+1 614 555 0100 extension 12345", "6145550100", "12345")]
    [InlineData("614.555.0100#7", "6145550100", "7")]
    public void APhoneNumberIsSplitFromItsExtension(string phone, string number, string extension) =>
        Assert.Equal((number, extension), Efw2Input.SplitPhone(phone));

    [Theory]
    [InlineData("12-3456789", true)]
    [InlineData("98-7654321", true)]
    [InlineData("07-1234567", false)]
    [InlineData("00-1234567", false)]
    [InlineData("49-1234567", false)]
    [InlineData("89-1234567", false)]
    [InlineData("96-1234567", false)]
    [InlineData("12-345678", false)]
    public void AnEinBeginsWithAPrefixTheIrsIssues(string ein, bool valid) =>
        Assert.Equal(valid, Efw2Input.IsValidEin(ein));

    [Theory]
    [InlineData("Pat.Lee@BuckeyeBakery.com", true)]
    [InlineData("pat+payroll@mail.example.co", true)]
    [InlineData("pat..lee@example.com", false)]
    [InlineData("pat.lee@example", false)]
    [InlineData("pat.lee@@example.com", false)]
    [InlineData(".pat@example.com", false)]
    [InlineData("pat.@example.com", false)]
    [InlineData("pat@-example.com", false)]
    [InlineData("pat lee@example.com", false)]
    [InlineData("pat@exa_mple.com", false)]
    [InlineData("a.very.long.payroll.contact.address@example.com", false)]
    public void AnEmailFollowsTheSsasRules(string email, bool valid) =>
        Assert.Equal(valid, Efw2Input.IsValidEmail(email));

    [Fact]
    public void RefusesInputTheSsaWouldReject()
    {
        var data = Efw2TestCompany.Create();
        data.Settings.Company.Ein = "07-1234567";
        Assert.Throws<ArgumentException>(() => Write(data));

        data = Efw2TestCompany.Create();
        data.Settings.Company.PostalCode = "7870";
        Assert.Throws<ArgumentException>(() => Write(data));

        data = Efw2TestCompany.Create();
        data.Employees.Single(e => e.Id == "EMP-001").Address.ZipCode = "4321";
        Assert.Throws<ArgumentException>(() => Write(data));

        var submitter = Efw2TestCompany.Submitter with { ContactEmail = "pat..lee@example" };
        Assert.Throws<ArgumentException>(() => Efw2Writer.Write(Efw2TestCompany.Create(), Efw2TestCompany.Year, submitter, Efw2TestCompany.Rates));
    }

    [Theory]
    [InlineData(UsKindOfEmployer.None, "N")]
    [InlineData(UsKindOfEmployer.TaxExempt, "T")]
    [InlineData(UsKindOfEmployer.StateOrLocalGovernment, "S")]
    [InlineData(UsKindOfEmployer.TaxExemptStateOrLocalGovernment, "Y")]
    [InlineData(UsKindOfEmployer.FederalGovernment, "F")]
    public void ReRecordCarriesTheKindOfEmployer(UsKindOfEmployer kind, string code)
    {
        var data = Efw2TestCompany.Create();
        data.Settings.Company.UsPayroll!.KindOfEmployer = kind;

        Assert.Equal(code, Field(Write(data)[1], 174, 174));
    }
}

// Schedule A and Schedule B live beside the SSA file tests because they share the hand-built 2026 runs above.
public class UsFormFiguresScheduleTests
{
    private const int Year = Efw2TestCompany.Year;

    private static decimal Line(IReadOnlyList<UsFormLine> lines, string line) => lines.Single(l => l.Line == line).Amount;

    private static PayRunLine CaliforniaLine(string id, decimal gross, decimal futaWages) =>
        Efw2TestCompany.Line(id, id, gross,
            [Efw2TestCompany.Tax("futa", futaWages, 0m, Math.Round(futaWages * 0.006m, 2)), Efw2TestCompany.Tax("sui:CA", futaWages, 0m, 0m)],
            [], province: "CA");

    [Fact]
    public void ScheduleAWorksOutTheCreditReductionOfExample1()
    {
        var data = new CompanyData();
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Year, 8, 14),
            CaliforniaLine("EMP-001", 20_000m, 7_000m), CaliforniaLine("EMP-002", 20_000m, 7_000m), CaliforniaLine("EMP-003", 20_000m, 7_000m)));

        var lines = UsFormFigures.Form940(data, Year, Efw2TestCompany.Rates);

        // Schedule A (Form 940) 2026, Example 1: $20,000 to each of three employees in a 0.015 state is $21,000 of FUTA wages and $315.00.
        Assert.Equal(21_000m, Line(lines, "7"));
        Assert.Equal(126m, Line(lines, "8")); // 21,000 x 0.006
        Assert.Equal(21_000m, Line(lines, "A CA wages"));
        Assert.Equal(315m, Line(lines, "A CA"));
        Assert.Equal(315m, Line(lines, "11"));
        Assert.Equal(441m, Line(lines, "12")); // 126.00 + 315.00
    }

    [Fact]
    public void ScheduleAFillsTheWageBaseStateByStateInDateOrder()
    {
        var data = new CompanyData();
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Year, 8, 14),
            Efw2TestCompany.Line("EMP-001", "Mary Smith", 4_000m,
                [Efw2TestCompany.Tax("futa", 4_000m, 0m, 24m), Efw2TestCompany.Tax("sui:OH", 4_000m, 0m, 0m)], [])));
        data.PayRuns.Add(Efw2TestCompany.Run("PR-002", new DateTime(Year, 9, 11),
            Efw2TestCompany.Line("EMP-001", "Mary Smith", 5_000m,
                [Efw2TestCompany.Tax("futa", 3_000m, 0m, 18m), Efw2TestCompany.Tax("sui:CA", 5_000m, 0m, 0m)], [], province: "CA")));

        var lines = UsFormFigures.Form940(data, Year, Efw2TestCompany.Rates);

        // Example 2's rule: $4,000 went to Ohio first, so California holds the $3,000 left of the $7,000 base, at 0.015.
        Assert.Equal(0m, Line(lines, "A OH"));
        Assert.DoesNotContain(lines, l => l.Line == "A OH wages");
        Assert.Equal(3_000m, Line(lines, "A CA wages"));
        Assert.Equal(45m, Line(lines, "A CA"));
        Assert.Equal(45m, Line(lines, "11"));
        Assert.Equal(87m, Line(lines, "12")); // 7,000 x 0.006 = 42.00, plus 45.00
    }

    [Fact]
    public void ScheduleAIsLeftOffForOneStateWithoutACreditReduction()
    {
        var lines = UsFormFigures.Form940(Efw2TestCompany.Create(), Year, Efw2TestCompany.Rates);

        Assert.DoesNotContain(lines, l => l.Line.StartsWith("A ", StringComparison.Ordinal));
        Assert.Equal(0m, Line(lines, "11"));
    }

    [Fact]
    public void ScheduleBShowsASemiweeklyDepositorsLiabilityByPayDate()
    {
        var data = Efw2TestCompany.Create();
        data.Settings.Company.UsPayroll!.IrsDepositSchedule = UsIrsDepositSchedule.Semiweekly;
        data.PayRuns.Add(Efw2TestCompany.Run("PR-002", new DateTime(Year, 9, 11),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 2000m,
                [Efw2TestCompany.Tax("federal", 1900m, 150m), Efw2TestCompany.Tax("social-security", 2000m, 124m, 124m),
                    Efw2TestCompany.Tax("medicare", 2000m, 29m, 29m)],
                [])));

        var lines = UsFormFigures.Form941(data, Year, 3, Efw2TestCompany.Rates);

        // 14 August: 462.25 withheld + 4,950.50 x 0.124 = 613.86 + 4,950.50 x 0.029 = 143.56.
        Assert.Equal(1219.67m, Line(lines, "B 2026-08-14"));

        // Through 11 September: 612.25 + 6,950.50 x 0.124 = 861.86 + 6,950.50 x 0.029 = 201.56 = 1,675.67, less 1,219.67.
        Assert.Equal(456m, Line(lines, "B 2026-09-11"));
        Assert.Equal(0m, Line(lines, "B month 1"));
        Assert.Equal(1219.67m, Line(lines, "B month 2"));
        Assert.Equal(456m, Line(lines, "B month 3"));

        // Schedule B: the total liability for the quarter must equal line 12.
        Assert.Equal(1675.67m, Line(lines, "B total"));
        Assert.Equal(Line(lines, "12"), Line(lines, "B total"));
    }

    [Fact]
    public void ScheduleBIsLeftOffForAMonthlyDepositor()
    {
        var lines = UsFormFigures.Form941(Efw2TestCompany.Create(), Year, 3, Efw2TestCompany.Rates);

        Assert.DoesNotContain(lines, l => l.Line.StartsWith("B ", StringComparison.Ordinal));
    }
}

// The year end window's SSA files, here beside the hand-built company they are written from.
public class UsYearEndSsaFileTests : ModalViewModelTestBase
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), $"argo-efw2-{Guid.NewGuid():N}.txt");

    /// <summary>Lee Park, hired late and paid once on 18 December after the W-2s were sent.</summary>
    internal static void AddLateHire(CompanyData data)
    {
        data.Employees.Add(new Employee
        {
            Id = "EMP-003",
            Name = "Lee Park",
            Province = "OH",
            Address = new Address { Street = "9 Elm Street", City = "Columbus", State = "OH", ZipCode = "43215" },
            Us = new UsEmployee { Ssn = "345-67-8901" },
        });
        data.PayRuns.Add(Efw2TestCompany.Run("PR-002", new DateTime(Efw2TestCompany.Year, 12, 18),
            Efw2TestCompany.Line("EMP-003", "Lee Park", 800m,
                [Efw2TestCompany.Tax("federal", 800m, 60m), Efw2TestCompany.Tax("social-security", 800m, 49.60m, 49.60m),
                    Efw2TestCompany.Tax("medicare", 800m, 11.60m, 11.60m), Efw2TestCompany.Tax("state:OH", 800m, 24m)],
                [])));
    }

    private static void TypeSubmitter(UsYearEndModalViewModel window)
    {
        window.BsoUserId = "AB12CD34";
        window.SsaContactName = "Pat Lee";
        window.SsaContactPhone = "(614) 555-0100";
        window.SsaContactEmail = "Pat.Lee@BuckeyeBakery.com";
    }

    [Fact]
    public void CreatingTheSsaFileMarksTheW2sFiled()
    {
        Efw2TestCompany.Fill(Company);
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();

        Assert.False(window.CanCreateSsaFile);
        TypeSubmitter(window);
        Assert.True(window.CanCreateSsaFile);

        var path = TempFile();
        try
        {
            window.WriteSsaFile(path);

            // RA, RE, two RW, one RO, RT, RU and RF, each 512 characters and a line break.
            Assert.Equal(8 * 514, new FileInfo(path).Length);
            Assert.Equal("AB12CD34", Company.Settings.Company.UsPayroll!.BsoUserId);
            Assert.Equal("Pat Lee", Company.Settings.Company.PayrollContactName);
            Assert.Equal(UsFormKind.W2, Assert.Single(Company.UsFiledForms!).Form);
            Assert.True(window.W2Filing!.IsFiled);

            Undo();
            Assert.Null(Company.UsFiledForms);
            Assert.False(window.W2Filing!.IsFiled);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AfterTheW2sAreSentTheSsaFileHoldsOnlyALateW2()
    {
        Efw2TestCompany.Fill(Company);
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();
        TypeSubmitter(window);

        var first = TempFile();
        var second = TempFile();
        try
        {
            window.WriteSsaFile(first);

            Assert.False(window.CanCreateSsaFile);
            Assert.Equal("These W-2s are already in an SSA file. A later change to one goes in as a W-2c correction.", window.SsaFileProblem);

            AddLateHire(Company);
            window.Open();

            Assert.True(window.CanCreateSsaFile);
            Assert.Equal("Only the W-2s for Lee Park go in this file, since the SSA already has this year's other W-2s. "
                         + "If you gave Lee Park a W-2 showing \"Applied For\", download their W-2 again, write \"CORRECTED\" on the new copies "
                         + "and give those to them.", window.SsaFileNote);
            Assert.Empty(window.W2Corrections);

            window.WriteSsaFile(second);

            // RA, RE, Lee's RW, RT and RF.
            Assert.Equal(5 * 514, new FileInfo(second).Length);
            var figures = Assert.Single(Company.UsFiledForms!).Figures;
            Assert.Equal(1900m, figures["EMP-001|1"]);
            Assert.Equal(800m, figures["EMP-003|1"]);
            Assert.Equal("Saved the SSA file with the W-2s for Lee Park, which were not sent before. Upload it through Business Services Online.", window.StatusMessage);
            Assert.False(window.CanCreateSsaFile);
            Assert.Empty(window.W2Corrections);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [Fact]
    public void AnEmployeeWithoutAValidSsnGetsAppliedForAndALaterSsaFile()
    {
        Efw2TestCompany.Fill(Company);
        Company.Employees[0].Us!.Ssn = "666-12-3456";
        Company.Employees[1].Us!.Ssn = string.Empty;
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();
        TypeSubmitter(window);

        Assert.Equal("Casey R Jones, Dana Smith Jr. have no valid Social Security numbers yet, so their W-2s show \"Applied For\" in box a.",
            window.W2Problem);
        Assert.True(window.CanDownloadW2s);
        Assert.False(window.CanCreateSsaFile);

        Company.Employees[0].Us!.Ssn = "123-45-6789";
        window.Open();
        TypeSubmitter(window);

        Assert.Equal("Dana Smith Jr. has no valid Social Security number yet, so their W-2 shows \"Applied For\" in box a.", window.W2Problem);
        Assert.True(window.CanDownloadW2s);
        Assert.True(window.CanCreateSsaFile);
        Assert.Equal("The SSA file leaves out Dana Smith Jr. until a valid Social Security number is added in their employee details; "
                     + "their W-2 goes in a later SSA file.", window.SsaFileNote);

        var first = TempFile();
        var second = TempFile();
        try
        {
            window.WriteSsaFile(first);

            var sent = Assert.Single(Efw2TestCompany.Records(File.ReadAllBytes(first), Efw2Writer.RecordLength), r => r.StartsWith("RW", StringComparison.Ordinal));
            Assert.Equal("123456789", Efw2TestCompany.Field(sent, 3, 11));
            Assert.DoesNotContain(Assert.Single(Company.UsFiledForms!).Figures.Keys, k => k.StartsWith("EMP-002|", StringComparison.Ordinal));
            Assert.False(window.CanCreateSsaFile);

            Company.Employees[1].Us!.Ssn = "234-56-7890";
            window.Open();

            Assert.Empty(window.W2Problem);
            Assert.True(window.CanCreateSsaFile);
            Assert.Equal("Only the W-2s for Dana Smith Jr. go in this file, since the SSA already has this year's other W-2s. "
                         + "If you gave Dana Smith Jr. a W-2 showing \"Applied For\", download their W-2 again, write \"CORRECTED\" on the new copies "
                         + "and give those to them.", window.SsaFileNote);

            window.WriteSsaFile(second);

            var late = Assert.Single(Efw2TestCompany.Records(File.ReadAllBytes(second), Efw2Writer.RecordLength), r => r.StartsWith("RW", StringComparison.Ordinal));
            Assert.Equal("234567890", Efw2TestCompany.Field(late, 3, 11));
            Assert.False(window.CanCreateSsaFile);
            Assert.Empty(window.W2Corrections);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [Fact]
    public void AFileTheSsaDidNotProcessCanBeMadeAgain()
    {
        Efw2TestCompany.Fill(Company);
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();
        TypeSubmitter(window);
        Assert.False(window.CanTakeBackSsaFile);

        var first = TempFile();
        var second = TempFile();
        try
        {
            window.WriteSsaFile(first);
            Assert.True(window.CanTakeBackSsaFile);

            // EFW2 section 1.3: a file the SSA returns is sent again whole, never as a W-2c.
            window.TakeBackSsaFile();

            Assert.Null(Company.UsFiledForms);
            Assert.False(window.CanTakeBackSsaFile);
            Assert.True(window.CanCreateSsaFile);

            Undo();
            Assert.Single(Company.UsFiledForms!);
            Assert.True(window.CanTakeBackSsaFile);

            Redo();
            Assert.Null(Company.UsFiledForms);

            window.WriteSsaFile(second);

            static string[] Employees(string path) => Efw2TestCompany.Records(File.ReadAllBytes(path), Efw2Writer.RecordLength)
                .Where(r => r.StartsWith("RW", StringComparison.Ordinal) || r.StartsWith("RO", StringComparison.Ordinal)).ToArray();
            Assert.Equal(Employees(first), Employees(second));
            Assert.Equal(2, Employees(second).Count(r => r.StartsWith("RW", StringComparison.Ordinal)));
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    private static readonly PropertyInfo ConfirmationDialogProperty = typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    /// <summary>Presses "The SSA did not process this file", answers the question it asks, and returns the question.</summary>
    private static string TakeBack(UsYearEndModalViewModel window, bool confirm)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            window.TakeBackSsaFileCommand.Execute(null);
            var message = dialog.Message;
            if (confirm)
                dialog.PrimaryActionCommand.Execute(null);
            else
                dialog.CancelActionCommand.Execute(null);
            return message;
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
    }

    [Fact]
    public void SayingTheSsaDidNotProcessTheFileAsksFirst()
    {
        Efw2TestCompany.Fill(Company);
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();
        TypeSubmitter(window);
        var path = TempFile();
        try
        {
            window.WriteSsaFile(path);

            var question = TakeBack(window, confirm: false);

            Assert.Equal("The next SSA file will send the wages in this one again. Only do this if the SSA rejected this file "
                         + "or did not process it, or the wages will be reported twice.", question);
            Assert.Single(Company.UsFiledForms!);
            Assert.True(window.CanTakeBackSsaFile);

            TakeBack(window, confirm: true);

            Assert.Null(Company.UsFiledForms);
            Assert.True(window.CanCreateSsaFile);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ALateSsaFileTellsTheOwnerToGiveANewW2MarkedCorrected()
    {
        Efw2TestCompany.Fill(Company);
        Company.Employees[0].Us!.Ssn = string.Empty;
        Company.Employees[1].Us!.Ssn = string.Empty;
        AddLateHire(Company);
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();
        TypeSubmitter(window);
        var path = TempFile();
        try
        {
            window.WriteSsaFile(path);
            Company.Employees[0].Us!.Ssn = "123-45-6789";
            Company.Employees[1].Us!.Ssn = "234-56-7890";
            window.Open();

            Assert.EndsWith("If you gave any of them a W-2 showing \"Applied For\", download their W-2s again, write \"CORRECTED\" "
                            + "on the new copies and give those to them.", window.SsaFileNote);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TakingBackALateFileLeavesTheEarlierW2sFiled()
    {
        Efw2TestCompany.Fill(Company);
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();
        TypeSubmitter(window);

        var first = TempFile();
        var second = TempFile();
        try
        {
            window.WriteSsaFile(first);
            var filedAt = Assert.Single(Company.UsFiledForms!).FiledAt;
            AddLateHire(Company);
            window.Open();
            window.WriteSsaFile(second);

            window.TakeBackSsaFile();

            var filed = Assert.Single(Company.UsFiledForms!);
            Assert.Equal(filedAt, filed.FiledAt);
            Assert.Contains("EMP-001|1", filed.Figures.Keys);
            Assert.DoesNotContain(filed.Figures.Keys, k => k.StartsWith("EMP-003|", StringComparison.Ordinal));
            Assert.True(window.CanCreateSsaFile);
            Assert.False(window.CanTakeBackSsaFile);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [Fact]
    public void TheCorrectionFileListsAndThenClearsTheChangedW2s()
    {
        Efw2TestCompany.Fill(Company);
        UsFormFigures.MarkFiled(Company, UsFormKind.W2, Efw2TestCompany.Year, null, null,
            UsFormFigures.W2Lines(UsFormFigures.W2s(Company, Efw2TestCompany.Year, Efw2TestCompany.Rates)));
        Company.PayRuns.Add(Efw2TestCompany.Run("PR-002", new DateTime(Efw2TestCompany.Year, 12, 18),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 500m,
                [Efw2TestCompany.Tax("federal", 500m, 40m), Efw2TestCompany.Tax("social-security", 500m, 31m, 31m),
                    Efw2TestCompany.Tax("medicare", 500m, 7.25m, 7.25m), Efw2TestCompany.Tax("state:OH", 500m, 15m)],
                [])));
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();
        TypeSubmitter(window);

        Assert.Equal("Casey R Jones", Assert.Single(window.W2Corrections).Name);
        Assert.True(window.CanCreateSsaCorrectionFile);

        var path = TempFile();
        try
        {
            window.WriteSsaCorrectionFile(path);

            // RCA, RCE, one RCW, RCT and RCF, each 1,024 characters and a line break.
            Assert.Equal(5 * 1026, new FileInfo(path).Length);
            Assert.Equal(2400m, Assert.Single(Company.UsFiledForms!).Figures["EMP-001|1"]);
            Assert.Empty(window.W2Corrections);

            Undo();
            Assert.Single(window.W2Corrections);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AW2cMarkedAsSentLeavesTheListUntilUndone()
    {
        Efw2TestCompany.Fill(Company);
        UsFormFigures.MarkSentToSsa(Company, Efw2TestCompany.Year, UsFormFigures.W2s(Company, Efw2TestCompany.Year, Efw2TestCompany.Rates));
        Company.Employees.First(e => e.Id == "EMP-001").Us!.Ssn = "123-45-6780";
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();

        Assert.Single(window.W2Corrections).MarkSentCommand.Execute(null);

        Assert.Empty(window.W2Corrections);
        Assert.Empty(UsFormFigures.W2Corrections(Company, Efw2TestCompany.Year, Efw2TestCompany.Rates));

        Undo();
        Assert.Single(window.W2Corrections);
    }

    private UsYearEndModalViewModel OpenedWith(Action<CompanyData> change)
    {
        Company.Employees.Clear();
        Company.PayRuns.Clear();
        Efw2TestCompany.Fill(Company);
        change(Company);
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();
        TypeSubmitter(window);
        return window;
    }

    [Fact]
    public void TheWindowSaysWhatToCorrectBeforeTheSsaFileIsMade()
    {
        var badEin = OpenedWith(d => d.Settings.Company.Ein = "07-1234567");
        Assert.False(badEin.CanCreateSsaFile);
        Assert.Contains("07", badEin.SsaFileProblem);

        var shortZip = OpenedWith(d => d.Settings.Company.PostalCode = "4321");
        Assert.False(shortZip.CanCreateSsaFile);
        Assert.Contains("ZIP", shortZip.SsaFileProblem);

        var badState = OpenedWith(d => d.Settings.Company.ProvinceState = "Ohioo");
        Assert.False(badState.CanCreateSsaFile);
        Assert.Contains("state", badState.SsaFileProblem);

        var employeeZip = OpenedWith(d => d.Employees.Single(e => e.Id == "EMP-002").Address.ZipCode = "4301");
        Assert.False(employeeZip.CanCreateSsaFile);
        Assert.Contains("Dana Smith Jr.", employeeZip.SsaFileProblem);

        var email = OpenedWith(_ => { });
        email.SsaContactEmail = "pat..lee@example";
        Assert.False(email.CanCreateSsaFile);

        var phone = OpenedWith(_ => { });
        phone.SsaContactPhone = "614-555-0100 ext 23";
        Assert.True(phone.CanCreateSsaFile);

        var fullStateName = OpenedWith(d => d.Settings.Company.ProvinceState = "Ohio");
        Assert.True(fullStateName.CanCreateSsaFile);
    }

    [Fact]
    public void AnSsnFixedAfterFilingGoesInTheCorrectionFileWithTheOneReported()
    {
        Efw2TestCompany.Fill(Company);
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();
        TypeSubmitter(window);

        var first = TempFile();
        var second = TempFile();
        try
        {
            window.WriteSsaFile(first);
            Company.Employees.Single(e => e.Id == "EMP-002").Us!.Ssn = "234-56-7899";
            window.Open();
            TypeSubmitter(window);

            Assert.Equal("Dana Smith Jr.", Assert.Single(window.W2Corrections).Name);
            Assert.True(window.CanCreateSsaCorrectionFile);

            window.WriteSsaCorrectionFile(second);
            var rcw = Efw2TestCompany.Records(File.ReadAllBytes(second), 1024)[2];
            Assert.Equal("234567890", Efw2TestCompany.Field(rcw, 4, 12));
            Assert.Equal("234567899", Efw2TestCompany.Field(rcw, 13, 21));

            // The correction becomes what the SSA holds, so nothing is left to correct.
            Assert.Empty(window.W2Corrections);
            Assert.Equal("234-56-7899", Company.UsFiledForms!.Single().W2Employees!["EMP-002"].Ssn);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }
}
