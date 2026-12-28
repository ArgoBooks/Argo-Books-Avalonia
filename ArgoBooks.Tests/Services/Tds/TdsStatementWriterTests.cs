using System.Text;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Tds;
using Xunit;

namespace ArgoBooks.Tests.Services.Tds;

/// <summary>Deshmukh Home Furnishings, the design's sample company, filing its October to December 2026 statements on 15 January 2027.</summary>
internal static class TdsSampleCompany
{
    public static readonly DateOnly Today = new(2027, 1, 15);

    public static readonly TdsAddress Shop = TdsAddress.From("Shop 4, Prabhat Road, Erandwane", "Pune", "Maharashtra", "411004");

    public static readonly TdsDeductor Deductor = new()
    {
        Tan = "PNED12345F",
        Pan = "AKXPD4821M",
        Name = "Deshmukh Home Furnishings",
        Address = Shop,
        Email = "deshmukhhome@gmail.com",
        Phone = "+91 98220 41876",
        Type = TdsDeductorType.IndividualOrHuf,
        Gstin = "27AKXPD4821M1Z6",
    };

    public static readonly TdsResponsiblePerson Owner = new()
    {
        Name = "Anil Deshmukh",
        Designation = "Proprietor",
        Pan = "AKXPD4821M",
        Address = Shop,
        Phone = "+91 98220 41876",
    };

    /// <summary>Shree Ganesh Interiors' three contract bills: ₹450 taken in October, and in December ₹380 on the bill plus ₹250 for November's, once the year passed ₹1,00,000.</summary>
    public static TdsStatement Form140() => new()
    {
        Form = TdsForm.Form140,
        TaxYear = 2026,
        Quarter = TdsQuarter.Q3,
        Deductor = Deductor,
        ResponsiblePerson = Owner,
        Challans =
        [
            new TdsChallan
            {
                Tax = 450m, BsrCode = "0510308", SerialNumber = "00287", PaidOn = new DateOnly(2026, 11, 6),
                Deductees = [Ganesh(new DateOnly(2026, 10, 18), 45_000m, 450m, new DateOnly(2026, 10, 18))],
            },
            new TdsChallan
            {
                Tax = 630m, BsrCode = "0510308", SerialNumber = "00413", PaidOn = new DateOnly(2027, 1, 6),
                Deductees =
                [
                    Ganesh(new DateOnly(2026, 11, 25), 25_000m, 250m, new DateOnly(2026, 12, 22)),
                    Ganesh(new DateOnly(2026, 12, 22), 38_000m, 380m, new DateOnly(2026, 12, 22)),
                ],
            },
        ],
    };

    /// <summary>Priya Kulkarni's ₹8,125 a month, after the April to June and July to September statements were filed.</summary>
    public static TdsStatement Form138() => new()
    {
        Form = TdsForm.Form138,
        TaxYear = 2026,
        Quarter = TdsQuarter.Q3,
        Deductor = Deductor,
        ResponsiblePerson = Owner,
        PreviousToken = "482915630988314",
        Challans =
        [
            Salary(new DateOnly(2026, 10, 31), "00286", new DateOnly(2026, 11, 6)),
            Salary(new DateOnly(2026, 11, 30), "00351", new DateOnly(2026, 12, 5)),
            Salary(new DateOnly(2026, 12, 31), "00412", new DateOnly(2027, 1, 6)),
        ],
    };

    /// <summary>Wood offcuts sold as scrap to Shivneri Scrap Traders, a firm: 1% of ₹50,400 including GST.</summary>
    public static TdsStatement Form143() => new()
    {
        Form = TdsForm.Form143,
        TaxYear = 2026,
        Quarter = TdsQuarter.Q3,
        Deductor = Deductor,
        ResponsiblePerson = Owner,
        Challans =
        [
            new TdsChallan
            {
                Tax = 504m, BsrCode = "0510308", SerialNumber = "00414", PaidOn = new DateOnly(2027, 1, 6),
                Deductees =
                [
                    new TdsDeductee
                    {
                        Pan = "AAKFS2210G", Name = "Shivneri Scrap Traders", SectionCode = "1073",
                        PaidOn = new DateOnly(2026, 12, 20), Amount = 50_400m, Tax = 504m, DeductedOn = new DateOnly(2026, 12, 20),
                        Rate = 1m, Collectee = new TdsCollectee(TdsCollecteeCode.Firm),
                    },
                ],
            },
        ],
    };

    public static TdsDeductee Ganesh(DateOnly billed, decimal amount, decimal tax, DateOnly deducted) => new()
    {
        Pan = "AWZPS7711K",
        Name = "Shree Ganesh Interiors",
        SectionCode = "1023",
        PaidOn = billed,
        Amount = amount,
        Tax = tax,
        DeductedOn = deducted,
        Rate = 1m,
    };

    private static TdsChallan Salary(DateOnly payDay, string serial, DateOnly paidOn) => new()
    {
        Tax = 8_125m,
        BsrCode = "0510308",
        SerialNumber = serial,
        PaidOn = paidOn,
        Deductees =
        [
            new TdsDeductee
            {
                Pan = "BQKPK7723L", Name = "Priya Kulkarni", SectionCode = "1002",
                PaidOn = payDay, Amount = 1_25_000m, Tax = 8_125m, DeductedOn = payDay,
            },
        ],
    };
}

public class TdsStatementWriterTests
{
    private static string[] Lines(byte[] file)
    {
        var text = Encoding.ASCII.GetString(file);
        Assert.EndsWith("\r\n", text);
        return text[..^2].Split("\r\n");
    }

    /// <summary>The record has the format's number of fields, the listed fields hold the listed values, and every other field is empty.</summary>
    private static void AssertRecord(string line, int fieldCount, Dictionary<int, string> expected)
    {
        var fields = line.Split('^');
        Assert.Equal(fieldCount, fields.Length);
        for (var i = 1; i <= fieldCount; i++)
        {
            Assert.True(fields[i - 1] == expected.GetValueOrDefault(i, ""),
                $"Field {i} of {fields[1]} is '{fields[i - 1]}', expected '{expected.GetValueOrDefault(i, "")}'.");
        }
    }

    [Fact]
    public void Form140_SampleCompany_WritesEachRecordToTheLayout()
    {
        var lines = Lines(TdsStatementWriter.Write(TdsSampleCompany.Form140(), TdsSampleCompany.Today));

        Assert.Equal(7, lines.Length);
        AssertRecord(lines[0], 18, new()
        {
            [1] = "1", [2] = "FH", [3] = "NS1", [4] = "R", [5] = "15012027", [6] = "1", [7] = "D", [8] = "PNED12345F", [9] = "1",
            [10] = "Argo Books " + AppInfo.VersionNumber,
        });
        AssertRecord(lines[1], 72, new()
        {
            [1] = "2", [2] = "BH", [3] = "1", [4] = "2", [5] = "140", [13] = "PNED12345F", [15] = "AKXPD4821M",
            [16] = "202728", [17] = "202627", [18] = "Q3", [19] = "DESHMUKH HOME FURNISHINGS", [20] = "INDIA",
            [21] = "SHOP 4, PRABHAT ROAD", [22] = "ERANDWANE", [25] = "PUNE", [26] = "19", [27] = "411004",
            [28] = "deshmukhhome@gmail.com", [29] = "91", [30] = "9822041876", [32] = "Q",
            [33] = "ANIL DESHMUKH", [34] = "PROPRIETOR", [35] = "SHOP 4, PRABHAT ROAD", [36] = "ERANDWANE", [39] = "PUNE",
            [40] = "19", [41] = "411004", [43] = "INDIA", [44] = "91", [45] = "9822041876",
            [47] = "1080.00", [52] = "N", [59] = "AKXPD4821M", [69] = "27AKXPD4821M1Z6",
        });
        AssertRecord(lines[2], 30, Challan(3, 1, 1, "450.00", "00287", "06112026"));
        AssertRecord(lines[3], 45, Ganesh(4, 1, 1, "18102026", "45000.00", "450.00", "18102026"));
        AssertRecord(lines[4], 30, Challan(5, 2, 2, "630.00", "00413", "06012027"));
        AssertRecord(lines[5], 45, Ganesh(6, 1, 2, "25112026", "25000.00", "250.00", "22122026"));
        AssertRecord(lines[6], 45, Ganesh(7, 2, 2, "22122026", "38000.00", "380.00", "22122026"));
    }

    private static Dictionary<int, string> Challan(int line, int number, int deductees, string tax, string serial, string paidOn) => new()
    {
        [1] = line.ToString(), [2] = "CD", [3] = "1", [4] = number.ToString(), [5] = deductees.ToString(), [6] = "N",
        [8] = tax, [9] = "0.00", [10] = "0.00", [11] = "0.00", [12] = tax, [13] = "C", [15] = "0510308", [17] = serial,
        [19] = paidOn, [21] = tax, [22] = tax, [23] = "200", [24] = "0.00", [25] = "0.00",
    };

    private static Dictionary<int, string> Ganesh(int line, int number, int challan, string billed, string amount, string tax, string deducted) => new()
    {
        [1] = line.ToString(), [2] = "DD", [3] = "1", [4] = number.ToString(), [5] = challan.ToString(), [6] = "O",
        [8] = "AWZPS7711K", [9] = "SHREE GANESH INTERIORS", [15] = "1023", [18] = "Y", [19] = billed, [20] = amount,
        [24] = tax, [25] = tax, [27] = deducted, [28] = "1.0000",
    };

    [Fact]
    public void Form138_SampleCompany_GivesThePreviousTokenAndEachMonthsDepositDate()
    {
        var lines = Lines(TdsStatementWriter.Write(TdsSampleCompany.Form138(), TdsSampleCompany.Today));

        Assert.Equal(8, lines.Length);
        Assert.Equal("SL1", lines[0].Split('^')[2]);

        var batch = lines[1].Split('^');
        Assert.Equal(("3", "138", "482915630988314", "24375.00", "Y"), (batch[3], batch[4], batch[8], batch[46], batch[51]));

        AssertRecord(lines[6], 30, new()
        {
            [1] = "7", [2] = "CD", [3] = "1", [4] = "3", [5] = "1", [6] = "N", [8] = "8125.00", [9] = "0.00", [10] = "0.00",
            [11] = "0.00", [12] = "8125.00", [13] = "C", [15] = "0510308", [17] = "00412", [19] = "06012027",
            [21] = "8125.00", [22] = "8125.00", [23] = "200", [24] = "0.00", [25] = "0.00",
        });
        AssertRecord(lines[7], 45, new()
        {
            [1] = "8", [2] = "DD", [3] = "1", [4] = "1", [5] = "3", [6] = "O", [8] = "BQKPK7723L", [9] = "PRIYA KULKARNI",
            [15] = "1002", [18] = "Y", [19] = "31122026", [20] = "125000.00", [24] = "8125.00", [25] = "8125.00",
            [27] = "31122026", [29] = "06012027",
        });
    }

    [Fact]
    public void Form143_SampleCompany_GivesTheBuyersDetails()
    {
        var lines = Lines(TdsStatementWriter.Write(TdsSampleCompany.Form143(), TdsSampleCompany.Today));

        Assert.Equal(4, lines.Length);
        Assert.Equal("TC1", lines[0].Split('^')[2]);
        Assert.Equal("143", lines[1].Split('^')[4]);
        AssertRecord(lines[3], 45, new()
        {
            [1] = "4", [2] = "DD", [3] = "1", [4] = "1", [5] = "1", [6] = "O", [8] = "AAKFS2210G", [9] = "SHIVNERI SCRAP TRADERS",
            [11] = "N", [12] = "7", [14] = "N", [15] = "1073", [18] = "Y", [19] = "20122026", [20] = "50400.00",
            [24] = "504.00", [25] = "504.00", [27] = "20122026", [28] = "1.0000",
        });
    }

    [Fact]
    public void Form138_JanuaryToMarch_WaitsForProteansLayout()
    {
        Assert.False(TdsStatementWriter.Supports(TdsForm.Form138, 2026, TdsQuarter.Q4));
        Assert.True(TdsStatementWriter.Supports(TdsForm.Form138, 2026, TdsQuarter.Q3));
        Assert.True(TdsStatementWriter.Supports(TdsForm.Form140, 2026, TdsQuarter.Q4));
        Assert.False(TdsStatementWriter.Supports(TdsForm.Form140, 2025, TdsQuarter.Q3));

        var march = TdsSampleCompany.Form138() with { Quarter = TdsQuarter.Q4 };
        Assert.Throws<NotSupportedException>(() => TdsStatementWriter.Write(march, new DateOnly(2027, 4, 15)));
    }

    [Fact]
    public void NilChallan_LeavesTheBankFieldsEmptyAndDatesItTheQuartersLastDay()
    {
        var statement = TdsSampleCompany.Form140() with
        {
            Challans =
            [
                new TdsChallan
                {
                    IsNil = true,
                    Deductees = [TdsSampleCompany.Ganesh(new DateOnly(2026, 11, 25), 25_000m, 0m, new DateOnly(2026, 11, 25)) with { Remark = 'Y' }],
                },
            ],
        };

        var lines = Lines(TdsStatementWriter.Write(statement, TdsSampleCompany.Today));

        AssertRecord(lines[2], 30, new()
        {
            [1] = "3", [2] = "CD", [3] = "1", [4] = "1", [5] = "1", [6] = "Y", [8] = "0.00", [9] = "0.00", [10] = "0.00",
            [11] = "0.00", [12] = "0.00", [19] = "31122026", [21] = "0.00", [22] = "0.00", [24] = "0.00", [25] = "0.00",
        });
        var deductee = lines[3].Split('^');
        Assert.Equal(("0.00", "", "0.0000", "Y"), (deductee[23], deductee[26], deductee[27], deductee[31]));
    }

    [Fact]
    public void Check_SampleStatements_HaveNoProblems()
    {
        Assert.Empty(TdsStatementWriter.Check(TdsSampleCompany.Form140(), TdsSampleCompany.Today));
        Assert.Empty(TdsStatementWriter.Check(TdsSampleCompany.Form138(), TdsSampleCompany.Today));
        Assert.Empty(TdsStatementWriter.Check(TdsSampleCompany.Form143(), TdsSampleCompany.Today));
    }

    [Fact]
    public void Check_ChallanWithoutBsrCodeAndTooLittleTax_NamesTheChallan()
    {
        var statement = TdsSampleCompany.Form140();
        statement = statement with { Challans = [statement.Challans[0], statement.Challans[1] with { BsrCode = null, Tax = 600m }] };

        Assert.Equal(
            new[] { new TdsStatementProblem(TdsProblem.ChallanBsrCode, 2), new TdsStatementProblem(TdsProblem.ChallanShort, 2) },
            TdsStatementWriter.Check(statement, TdsSampleCompany.Today));
        Assert.Throws<InvalidOperationException>(() => TdsStatementWriter.Write(statement, TdsSampleCompany.Today));
    }

    [Fact]
    public void Check_PaymentOutsideTheQuarter_NamesTheDeductee()
    {
        var statement = WithFirstDeductee(TdsSampleCompany.Form140(), d => d with { PaidOn = new DateOnly(2026, 9, 30) });

        Assert.Equal(new[] { new TdsStatementProblem(TdsProblem.DeducteePaidOn, 1, 1) }, TdsStatementWriter.Check(statement, TdsSampleCompany.Today));
    }

    [Fact]
    public void Check_HigherRateForNoPan_NeedsThePanLeftOutAndOnForm138AtLeast20Percent()
    {
        var noPan = WithFirstDeductee(TdsSampleCompany.Form140(), d => d with { Pan = "PANNOTAVBL", Remark = 'C' });
        Assert.Empty(TdsStatementWriter.Check(noPan, TdsSampleCompany.Today));

        var withPan = WithFirstDeductee(TdsSampleCompany.Form140(), d => d with { Remark = 'C' });
        Assert.Equal(new[] { new TdsStatementProblem(TdsProblem.DeducteePan, 1, 1) }, TdsStatementWriter.Check(withPan, TdsSampleCompany.Today));

        var salary = WithFirstDeductee(TdsSampleCompany.Form138(), d => d with { Pan = "PANNOTAVBL", Remark = 'C' });
        Assert.Equal(new[] { new TdsStatementProblem(TdsProblem.DeducteeHigherRate, 1, 1) }, TdsStatementWriter.Check(salary, TdsSampleCompany.Today));
    }

    [Fact]
    public void Check_RemarkTheFormDoesNotAllow_IsAProblem()
    {
        var statement = WithFirstDeductee(TdsSampleCompany.Form138(), d => d with { Remark = 'Y' });

        Assert.Equal(new[] { new TdsStatementProblem(TdsProblem.DeducteeRemark, 1, 1) }, TdsStatementWriter.Check(statement, TdsSampleCompany.Today));
    }

    [Fact]
    public void Check_MissingDetails_AreEachNamed()
    {
        var statement = TdsSampleCompany.Form140() with
        {
            Deductor = TdsSampleCompany.Deductor with { Tan = "PNED1234", Email = "deshmukhhome@gmail", Phone = "" },
            ResponsiblePerson = TdsSampleCompany.Owner with { Pan = "" },
            PreviousToken = "4829156",
            Challans = [],
        };

        Assert.Equal(
            new[] { TdsProblem.DeductorTan, TdsProblem.DeductorPhone, TdsProblem.ResponsiblePan, TdsProblem.Email, TdsProblem.PreviousToken, TdsProblem.NoDeductees },
            TdsStatementWriter.Check(statement, TdsSampleCompany.Today).Select(p => p.Kind));
    }

    [Fact]
    public void Write_CleansTextToOneLineOfPlainCapitals()
    {
        var statement = WithFirstDeductee(TdsSampleCompany.Form143(), d => d with { Name = "Café Mocha^Hospitality\n  LLP" });

        var lines = Lines(TdsStatementWriter.Write(statement, TdsSampleCompany.Today));

        Assert.Equal("CAFE MOCHA HOSPITALITY LLP", lines[3].Split('^')[8]);
        Assert.Equal(4, lines.Length);
    }

    [Fact]
    public void FileName_NamesTheTanFormQuarterAndYear()
    {
        Assert.Equal("PNED12345F_140_Q3_2026-27.txt", TdsStatementWriter.FileName(TdsSampleCompany.Form140()));
    }

    [Fact]
    public void Address_PacksTheStreetIntoLinesOf25AndUsesTheTdsStateCode()
    {
        Assert.Equal(new[] { "Shop 4, Prabhat Road", "Erandwane", "", "", "Pune" }, TdsSampleCompany.Shop.Lines);
        Assert.Equal(("19", "411004"), (TdsSampleCompany.Shop.StateCode, TdsSampleCompany.Shop.Pin));

        var flat = TdsAddress.From("Flat 12, Sunshine Apartments Building Number 4, Near Big Bazaar, Senapati Bapat Road, Shivajinagar", "Pune", "MH", "411 016");
        Assert.All(flat.Lines, l => Assert.True(l.Length <= TdsAddress.LineLength, l));
        Assert.Equal(5, flat.Lines.Count);
        Assert.Equal("Pune", flat.Lines[4]);
        Assert.Equal("411016", flat.Pin);
    }

    [Theory]
    [InlineData("Maharashtra", "19")]
    [InlineData("KA", "15")]
    [InlineData("Delhi", "09")]
    [InlineData("Telangana", "36")]
    [InlineData("Ladakh", "37")]
    [InlineData("Ontario", null)]
    public void StateCodes_FollowAnnexure1(string region, string? expected)
    {
        Assert.Equal(expected, TdsStateCodes.ForRegion(region));
    }

    [Theory]
    [InlineData(2026, 4, 1, 2026, TdsQuarter.Q1)]
    [InlineData(2026, 12, 31, 2026, TdsQuarter.Q3)]
    [InlineData(2027, 1, 15, 2026, TdsQuarter.Q4)]
    [InlineData(2027, 3, 31, 2026, TdsQuarter.Q4)]
    public void Quarters_RunFromApril(int year, int month, int day, int taxYear, TdsQuarter quarter)
    {
        var date = new DateOnly(year, month, day);

        Assert.Equal((taxYear, quarter), TdsQuarters.Of(date));
        Assert.InRange(date, TdsQuarters.Start(taxYear, quarter), TdsQuarters.End(taxYear, quarter));
    }

    private static TdsStatement WithFirstDeductee(TdsStatement statement, Func<TdsDeductee, TdsDeductee> change)
    {
        var first = statement.Challans[0];
        return statement with
        {
            Challans = [first with { Deductees = [change(first.Deductees[0]), .. first.Deductees.Skip(1)] }, .. statement.Challans.Skip(1)],
        };
    }
}
