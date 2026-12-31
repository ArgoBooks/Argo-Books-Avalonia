using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Za.ZaTestRuns;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The Department of Labour's UIF declaration file in the E03 U1 format, for Fynbos Bakery's December 2026.</summary>
public class ZaUifDeclarationFileTests
{
    private static readonly DateTime December2026 = new(2026, 12, 1);

    private static CompanyData DecemberCompany()
    {
        CompanyData data = ZaSampleStaff.Company();
        December(data);
        return data;
    }

    private static string[] Lines(byte[] bytes)
    {
        string text = Encoding.ASCII.GetString(bytes);
        Assert.EndsWith("\r\n", text);
        Assert.Equal(text.Split("\r\n").Length - 1, text.Count(c => c == '\n'));
        return text[..^2].Split("\r\n");
    }

    private static List<string> Codes(string record) => record.Split(',').Where((_, i) => i % 2 == 0).ToList();

    [Fact]
    public void DecembersRowsAreDesignZ11s()
    {
        IReadOnlyList<ZaUifDeclarationRow> rows = ZaUifDeclarationFile.Rows(DecemberCompany(), December2026);

        Assert.Equal(["Naledi", "Pieter", "Ayesha", "Sipho", "Thabo", "Lerato"], rows.Select(r => r.Employee.Za!.FirstNames));
        Assert.Equal([79_325.00m, 29_523.75m, 44_500.00m, 5_400.00m, 7_532.31m, 6_720.00m], rows.Select(r => r.GrossTaxable));
        Assert.Equal([17_712.00m, 17_712.00m, 17_712.00m, 5_400.00m, 7_532.31m, 6_720.00m], rows.Select(r => r.UifRemuneration));
        Assert.Equal([354.24m, 354.24m, 354.24m, 108.00m, 150.64m, 134.40m], rows.Select(r => r.Contribution));
        Assert.All(rows, r =>
        {
            Assert.Equal("01", r.Status);
            Assert.Null(r.EmployedTo);
            Assert.Null(r.NoContributionReason);
            Assert.Null(r.OtherNumber);
        });
        Assert.Equal("8206140231080", rows[0].IdNumber);
        Assert.Equal(173_001.06m, rows.Sum(r => r.GrossTaxable));
        Assert.Equal(72_788.31m, rows.Sum(r => r.UifRemuneration));
        Assert.Equal(1_455.76m, rows.Sum(r => r.Contribution));
    }

    [Fact]
    public void TheFileIsNamedFromTheLabourReferenceAndTheFileNumber()
    {
        (string fileName, _) = ZaUifDeclarationFile.Write(DecemberCompany(), December2026, 10, false);

        Assert.Equal("02648757.010", fileName);
    }

    [Fact]
    public void TheFileHasTheCreatorSixEmployeesAndTheEmployerLast()
    {
        (_, byte[] bytes) = ZaUifDeclarationFile.Write(DecemberCompany(), December2026, 10, false);
        string[] lines = Lines(bytes);

        Assert.Equal(8, lines.Length);
        Assert.Equal(
            "8000,\"UICR\",8010,\"U1\",8015,\"E03\",8020,\"002648757\",8030,\"LIVE\",8040,\"Naledi Mokoena\",8050,\"0214620188\","
            + "8060,\"accounts@fynbosbakery.co.za\",8070,202612",
            lines[0]);
        Assert.All(lines[1..7], line => Assert.StartsWith("8001,\"UIWK\",8110,\"002648757\",", line));
        Assert.Equal(
            "8002,\"UIEM\",8115,\"002648757\",8120,7230767891,8130,173001.06,8135,72788.31,8140,1455.76,8150,6,8160,\"accounts@fynbosbakery.co.za\"",
            lines[7]);
    }

    [Fact]
    public void NaledisRowCarriesHerFiguresAndNoEndDate()
    {
        (_, byte[] bytes) = ZaUifDeclarationFile.Write(DecemberCompany(), December2026, 10, false);
        string naledi = Lines(bytes)[1];

        Assert.Equal(
            "8001,\"UIWK\",8110,\"002648757\",8200,8206140231080,8220,\"001\",8230,\"Mokoena\",8240,\"Naledi\",8250,19820614,8260,20190201,"
            + "8280,1,8300,79325.00,8310,17712.00,8320,354.24",
            naledi);
        Assert.DoesNotContain("8270", Codes(naledi));
        Assert.DoesNotContain("8290", Codes(naledi));
    }

    [Fact]
    public void ATestFileSaysTest()
    {
        (_, byte[] bytes) = ZaUifDeclarationFile.Write(DecemberCompany(), December2026, 10, true);

        Assert.Contains("8030,\"TEST\"", Lines(bytes)[0]);
    }

    [Fact]
    public void JanuaryDeclaresAyeshasLeavingAndTheStaffPaidNothingYet()
    {
        CompanyData data = ZaSampleStaff.Company();
        AyeshaToLeaving(data);

        (_, byte[] bytes) = ZaUifDeclarationFile.Write(data, new DateTime(2027, 1, 1), 11, false);
        string[] lines = Lines(bytes);
        IReadOnlyList<ZaUifDeclarationRow> rows = ZaUifDeclarationFile.Rows(data, new DateTime(2027, 1, 1));

        ZaUifDeclarationRow ayesha = rows.Single(r => r.Employee.Za!.FirstNames == "Ayesha");
        Assert.Equal("06", ayesha.Status);
        Assert.Equal(new DateTime(2027, 1, 29), ayesha.EmployedTo);
        Assert.Equal(29_100.00m, ayesha.GrossTaxable);
        Assert.Contains("8270,20270129,8280,6,8300,29100.00,8310,17712.00,8320,354.24", lines[3]);

        ZaUifDeclarationRow naledi = rows.Single(r => r.Employee.Za!.FirstNames == "Naledi");
        Assert.Equal("06", naledi.NoContributionReason);
        Assert.Contains("8280,1,8290,6", lines[1]);
        Assert.DoesNotContain("8300", Codes(lines[1]));
        Assert.Equal(6, rows.Count);
    }

    [Fact]
    public void ALeaverWithNoStatusIsDeclaredResignedAndABlankEmployeeNumberFallsBackToTheirId()
    {
        CompanyData data = ZaSampleStaff.Company();
        AyeshaToLeaving(data);
        Employee ayesha = Find(data, "Ayesha");
        ayesha.Za!.Leaving ??= new ZaLeaving { LastDay = new DateTime(2027, 1, 29) };
        ayesha.Za.Leaving.Status = string.Empty;
        ayesha.EmployeeNumber = " ";

        (_, byte[] bytes) = ZaUifDeclarationFile.Write(data, new DateTime(2027, 1, 1), 11, false);

        Assert.Contains("8270,20270129,8280,6,", Lines(bytes)[3]);
        Assert.Contains($"8220,\"{ayesha.Id}\"", Lines(bytes)[3]);
    }

    [Fact]
    public void AnArchivedLeaverPaidAfterTheMonthIsStillDeclaredInTheMonthOfHerLastDay()
    {
        CompanyData data = ZaSampleStaff.Company();
        AyeshaToLeaving(data);
        Employee ayesha = Find(data, "Ayesha");
        data.PayRuns.Single(r => r.PayDate == new DateTime(2027, 1, 29)).PayDate = new DateTime(2027, 2, 2);
        ayesha.IsArchived = true;

        ZaUifDeclarationRow january = ZaUifDeclarationFile.Rows(data, new DateTime(2027, 1, 1)).Single(r => r.Employee == ayesha);

        Assert.Equal("06", january.Status);
        Assert.Equal(new DateTime(2027, 1, 29), january.EmployedTo);
        Assert.Equal(ZaUifDeclarationFile.NoIncomePaid, january.NoContributionReason);
        Assert.Contains(ZaUifDeclarationFile.Rows(data, new DateTime(2027, 2, 1)), r => r.Employee == ayesha);
        Assert.DoesNotContain(ZaUifDeclarationFile.Rows(data, new DateTime(2027, 3, 1)), r => r.Employee == ayesha);
    }

    [Fact]
    public void AMonthWithNobodyToDeclareLeavesTheEmployeeCountOut()
    {
        CompanyData data = ZaSampleStaff.Company();

        (_, byte[] bytes) = ZaUifDeclarationFile.Write(data, new DateTime(2010, 1, 1), 1, false);
        string[] lines = Lines(bytes);

        Assert.Equal(2, lines.Length);
        Assert.DoesNotContain("8150", Codes(lines[1]));
    }

    [Fact]
    public void AnEmployeeWithoutAnSaIdGoesUnderTheOtherNumber()
    {
        CompanyData data = DecemberCompany();
        Employee lerato = Find(data, "Lerato");
        lerato.Za!.Identity = ZaIdentityKind.Passport;
        lerato.Za.IdNumber = null;
        lerato.Za.PassportNumber = "M1234567";
        lerato.Za.PassportCountry = "ZWE";

        ZaUifDeclarationRow row = ZaUifDeclarationFile.Rows(data, December2026).Single(r => r.Employee == lerato);
        (_, byte[] bytes) = ZaUifDeclarationFile.Write(data, December2026, 10, false);

        Assert.Null(row.IdNumber);
        Assert.Equal("M1234567", row.OtherNumber);
        Assert.Contains("8110,\"002648757\",8210,\"M1234567\",8220,\"006\"", Lines(bytes)[6]);
    }
}
