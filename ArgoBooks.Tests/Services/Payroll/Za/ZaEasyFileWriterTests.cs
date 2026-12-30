using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Za.ZaTestRuns;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>The e@syFile Employer import file for the annual EMP501 with Ayesha's and Sipho's certificates, byte for byte where SARS's BRS says how.</summary>
public class ZaEasyFileWriterTests
{
    private static ZaPayrollRateTable Edition() =>
        ZaPayrollRateService.Shared.GetForDate(new DateTime(2026, 12, 24)) ?? throw new Xunit.Sdk.XunitException("No edition covers 2026-12-24.");

    private static (CompanyData Data, IReadOnlyList<ZaCertificate> Certificates) Annual()
    {
        CompanyData data = ZaSampleStaff.Company();
        data.ZaPayrollFilings = new ZaPayrollFilingRecords { NextCertificate = 7 };
        AyeshaToLeaving(data);
        SiphoMonths(data, 6);
        return (data, ZaCertificates.Build(data, 2027, "02", Edition()));
    }

    private static byte[] Write(bool test = false)
    {
        (CompanyData data, IReadOnlyList<ZaCertificate> certificates) = Annual();
        return ZaEasyFileWriter.Write(data, certificates, 2027, "02", test);
    }

    private static string[] Lines(byte[] bytes)
    {
        string text = Encoding.Latin1.GetString(bytes);
        Assert.EndsWith("\r\n", text);
        return text[..^2].Split("\r\n");
    }

    /// <summary>The record's codes, which sit at every other place since no value holds a comma.</summary>
    private static List<string> Codes(string record) => record.Split(',').Where((_, i) => i % 2 == 0).ToList();

    private static string? Value(string record, string code)
    {
        string[] parts = record.Split(',');
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            if (parts[i] == code)
            {
                return parts[i + 1];
            }
        }

        return null;
    }

    [Fact]
    public void EveryRecordEndsWith9999AndCrlf()
    {
        byte[] bytes = Write();
        string text = Encoding.Latin1.GetString(bytes);

        Assert.Equal(text.Split("\r\n").Length - 1, text.Count(c => c == '\n'));
        Assert.Equal(text.Split("\r\n").Length - 1, text.Count(c => c == '\r'));
        Assert.All(Lines(bytes), line => Assert.EndsWith(",9999", line));
    }

    [Fact]
    public void TheFileIsAHeaderTheCertificatesAndATrailerThatCountsTheHeaderAndCertificates()
    {
        string[] lines = Lines(Write());

        Assert.Equal(4, lines.Length);
        Assert.StartsWith("2010,", lines[0]);
        Assert.StartsWith("3010,", lines[1]);
        Assert.StartsWith("3010,", lines[2]);
        Assert.Equal($"6010,{lines.Count(l => l.StartsWith("2010,") || l.StartsWith("3010,"))},9999", lines[3]);
        Assert.Equal("6010,3,9999", lines[3]);
    }

    [Fact]
    public void TheHeaderNamesTheEmployerThePeriodAndArgoBooks()
    {
        string header = Lines(Write())[0];

        Assert.StartsWith("2010,\"Fynbos Bakery & Café\",", header);
        Assert.Contains("2015,\"LIVE\"", header);
        Assert.Contains("2020,7230767891", header);
        Assert.Contains("2022,\"L230767891\"", header);
        Assert.Contains("2024,\"U230767891\"", header);
        Assert.Contains("2025,\"Naledi\",2036,\"Mokoena\"", header);
        Assert.Contains("2026,\"0214620188\"", header);
        Assert.Contains("2028,\"Argo Books\"", header);
        Assert.Contains($"2029,\"{AppInfo.VersionNumber}\"", header);
        Assert.Contains("2030,2027", header);
        Assert.Contains("2031,202702", header);
        Assert.Contains("2082,\"10710\"", header);
        Assert.Contains("2037,\"N\"", header);
        Assert.Contains("2063,\"14\",2064,\"Kloof Street\",2065,\"Gardens\",2066,\"Cape Town\",2080,\"8001\",2081,\"ZA\"", header);
    }

    [Fact]
    public void ATestFileSaysTest()
    {
        Assert.Contains("2015,\"TEST\"", Lines(Write(test: true))[0]);
    }

    [Fact]
    public void TheFileIsLatin1SoTheAccentedLetterIsOneByte()
    {
        byte[] bytes = Write();
        byte[] cafe = [(byte)'C', (byte)'a', (byte)'f', 0xE9];

        Assert.True(bytes.AsSpan().IndexOf(cafe) >= 0);
        Assert.Equal(-1, bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes("é")));
    }

    [Fact]
    public void NeitherCertificateHasAnAlternateIdentificationType()
    {
        string[] lines = Lines(Write());

        Assert.DoesNotContain("3065", Codes(lines[1]));
        Assert.DoesNotContain("3065", Codes(lines[2]));
        Assert.Equal("9509020449089", Value(lines[1], "3060"));
        Assert.Equal("0204205822081", Value(lines[2], "3060"));
    }

    [Fact]
    public void AyeshasCertificateHoldsItsFiguresInTheirFormats()
    {
        string ayesha = Lines(Write())[1];

        Assert.StartsWith("3010,\"723076789120270200000000000007\",3015,\"IRP5\",3020,\"A\",3025,2027,3026,\"N\",3030,\"Patel\",3040,\"Ayesha\",3050,\"A\"", ayesha);
        Assert.Contains("3200,12.0000", ayesha);
        Assert.Contains("3210,11.0000", ayesha);
        Assert.Contains("3170,20260301,3180,20270129", ayesha);
        Assert.Contains("3100,1044567897", ayesha);
        Assert.Contains("3601,242000,3605,28600,3713,5500,3699,276100", ayesha);
        Assert.Contains("4102,37477.00", ayesha);
        Assert.Contains("4141,3896.64,4142,2761.00,4149,44134.64,9999", ayesha);
        Assert.Contains("3279,\"N\",3288,1", ayesha);
        Assert.Contains("3240,1,3241,\"62012345678\",3242,250655", ayesha);
        Assert.DoesNotContain("3696", Codes(ayesha));
        Assert.DoesNotContain("4497", Codes(ayesha));
        Assert.DoesNotContain("4150", Codes(ayesha));
        Assert.DoesNotContain("3190", Codes(ayesha));
        Assert.DoesNotContain("7006", Codes(ayesha));
    }

    [Fact]
    public void SiphosCertificateEndsWithTwelveEtiMonths()
    {
        string sipho = Lines(Write())[2];

        Assert.Contains("3015,\"IT3(a)\"", sipho);
        Assert.Contains("3026,\"Y\"", sipho);
        Assert.Contains("3190,20260301", sipho);
        Assert.Contains("4118,9000.00", sipho);
        Assert.Contains("4150,02", sipho);
        Assert.DoesNotContain("4102", Codes(sipho));
        Assert.DoesNotContain("3195", Codes(sipho));
        Assert.DoesNotContain("3220", Codes(sipho));
        Assert.Equal(12, Codes(sipho).Count(c => c == "7006"));
        Assert.Contains("7006,\"03\",7005,1,7007,160.0000,7002,5400.00,7003,30.23,7008,31.15,7004,1500.00", sipho);
        Assert.Contains("7006,\"02\",7005,0,7007,0.0000,7002,0.00,7003,30.23,7008,0.00,7004,0.00,9999", sipho);
    }

    [Fact]
    public void CommasAndPipesAreTakenOutOfTextAndLeadingSpacesTrimmed()
    {
        (CompanyData data, IReadOnlyList<ZaCertificate> certificates) = Annual();
        certificates[0].Residential = certificates[0].Residential with { Street = "  Rose Street, upper|part" };

        string ayesha = Lines(ZaEasyFileWriter.Write(data, certificates, 2027, "02", false))[1];

        Assert.Contains("3214,\"Rose Street upperpart\"", ayesha);
    }

    [Fact]
    public void NamesKeepOnlyTheCharactersSarsAllowsInThem()
    {
        (CompanyData data, IReadOnlyList<ZaCertificate> certificates) = Annual();
        data.Settings.Company.ZaPayroll!.ContactName = "Naledi J.P. Mokoena";
        data.Settings.Company.ZaPayroll.ContactPosition = "Payroll & HR Manager 2";
        certificates[0].FirstNames = "J.P. Zoë";
        certificates[0].Surname = "St. John-O'Brien2";

        string[] lines = Lines(ZaEasyFileWriter.Write(data, certificates, 2027, "02", false));

        Assert.Contains("2025,\"Naledi J P\",2036,\"Mokoena\",2038,\"Payroll HR Manager\"", lines[0]);
        Assert.Contains("3030,\"St. John-O'Brien\",3040,\"J P Zoë\"", lines[1]);
    }

    [Fact]
    public void ASeveranceDirectiveIsWrittenAsTheWholeGroupAndAFixedRateDirectiveAsItsNumber()
    {
        (CompanyData data, IReadOnlyList<ZaCertificate> certificates) = Annual();
        certificates[0].Directives =
        [
            new ZaCertificateDirective("1234567"),
            new ZaCertificateDirective("7012345", new DateTime(2027, 1, 20), "3901", 30_000m),
        ];

        string ayesha = Lines(ZaEasyFileWriter.Write(data, certificates, 2027, "02", false))[1];

        Assert.Contains("3230,\"000000001234567\",3230,\"000000007012345\",3231,20270120,3232,3901,3233,30000,3240", ayesha);
    }
}
