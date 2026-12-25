using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Efw2;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Efw2TestCompany;

namespace ArgoBooks.Tests.Services.Payroll.Us;

// Field positions are from SSA Publication 42-014, EFW2C Tax Year 2026: RCA section 5.5, RCE 5.6, RCW 5.7, RCO 5.8, RCT 5.10, RCU 5.11, RCF 5.13.
public class Efw2cWriterTests
{
    /// <summary>The two W-2s marked filed, then a $500.00 run for Casey on 18 December that the filed W-2 left out.</summary>
    private static CompanyData FiledThenPaidAgain()
    {
        var data = Create();
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, UsFormFigures.W2Lines(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates)));

        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 12, 18),
            Line("EMP-001", "Casey R Jones", 500m,
                [Tax("federal", 500m, 40m), Tax("social-security", 500m, 31m, 31m), Tax("medicare", 500m, 7.25m, 7.25m), Tax("state:OH", 500m, 15m)],
                [])));
        return data;
    }

    private static IReadOnlyList<string> Write(CompanyData data) =>
        Records(Efw2cWriter.Write(data, Year, Submitter, Efw2TestCompany.Rates), 1024);

    [Fact]
    public void EveryRecordIs1024CharactersEndedByCarriageReturnLineFeed()
    {
        var records = Write(FiledThenPaidAgain());

        // Dana's W-2 is unchanged, so Casey's is the only correction.
        Assert.Equal(["RCA", "RCE", "RCW", "RCT", "RCF"], records.Select(r => r[..3]).ToArray());
        Assert.All(records, r => Assert.Equal(1024, r.Length));
    }

    [Fact]
    public void RcaAndRceHoldTheSubmitterAndEmployer()
    {
        var records = Write(FiledThenPaidAgain());
        var rca = records[0];
        var rce = records[1];

        Assert.Equal("123456789", Field(rca, 4, 12));
        Assert.Equal("AB12CD34", Field(rca, 13, 20));
        Assert.Equal(Blanks(9), Field(rca, 21, 29));
        Assert.Equal("99", Field(rca, 30, 31));
        Assert.Equal("BUCKEYE BAKERY".PadRight(57), Field(rca, 32, 88));

        // With no location address, the RCA takes the delivery address in both fields.
        Assert.Equal("200 FRONT STREET".PadRight(22), Field(rca, 89, 110));
        Assert.Equal("200 FRONT STREET".PadRight(22), Field(rca, 111, 132));
        Assert.Equal("COLUMBUS".PadRight(22), Field(rca, 133, 154));
        Assert.Equal("OH", Field(rca, 155, 156));
        Assert.Equal("43215", Field(rca, 157, 161));
        Assert.Equal("1234", Field(rca, 162, 165));
        Assert.Equal(Blanks(46), Field(rca, 166, 211));
        Assert.Equal("PAT LEE".PadRight(27), Field(rca, 212, 238));
        Assert.Equal("6145550100".PadRight(15), Field(rca, 239, 253));
        Assert.Equal(Blanks(8), Field(rca, 254, 261));
        Assert.Equal("Pat.Lee@BuckeyeBakery.com".PadRight(40), Field(rca, 262, 301));
        Assert.Equal(Blanks(14), Field(rca, 302, 315));
        Assert.Equal("L", Field(rca, 316, 316));
        Assert.Equal("0", Field(rca, 317, 317));
        Assert.Equal(Blanks(707), Field(rca, 318, 1024));

        Assert.Equal("2026", Field(rce, 4, 7));
        Assert.Equal(Blanks(9), Field(rce, 8, 16));
        Assert.Equal("123456789", Field(rce, 17, 25));
        Assert.Equal(Blanks(18), Field(rce, 26, 43));
        Assert.Equal("BUCKEYE BAKERY".PadRight(57), Field(rce, 44, 100));
        Assert.Equal(Blanks(22), Field(rce, 101, 122));
        Assert.Equal("200 FRONT STREET".PadRight(22), Field(rce, 123, 144));
        Assert.Equal("COLUMBUS".PadRight(22), Field(rce, 145, 166));
        Assert.Equal("OH", Field(rce, 167, 168));
        Assert.Equal("43215", Field(rce, 169, 173));
        Assert.Equal("1234", Field(rce, 174, 177));
        Assert.Equal(Blanks(45), Field(rce, 178, 222));
        Assert.Equal("R", Field(rce, 223, 223));
        Assert.Equal(Blanks(3), Field(rce, 224, 226));
        Assert.Equal("N", Field(rce, 227, 227));
        Assert.Equal("PAT LEE".PadRight(27), Field(rce, 228, 254));
        Assert.Equal("6145550100".PadRight(15), Field(rce, 255, 269));
        Assert.Equal(Blanks(15), Field(rce, 270, 284));
        Assert.Equal("Pat.Lee@BuckeyeBakery.com".PadRight(40), Field(rce, 285, 324));
        Assert.Equal(Blanks(700), Field(rce, 325, 1024));
    }

    [Fact]
    public void RcwShowsTheFiledFiguresAsOriginallyReportedAndTodaysAsCorrect()
    {
        var rcw = Write(FiledThenPaidAgain())[2];

        Assert.Equal(Blanks(9), Field(rcw, 4, 12));
        Assert.Equal("123456789", Field(rcw, 13, 21));
        Assert.Equal(Blanks(50), Field(rcw, 22, 71));
        Assert.Equal("CASEY".PadRight(15), Field(rcw, 72, 86));
        Assert.Equal("R".PadRight(15), Field(rcw, 87, 101));
        Assert.Equal("JONES".PadRight(20), Field(rcw, 102, 121));
        Assert.Equal(Blanks(22), Field(rcw, 122, 143));
        Assert.Equal("1 HIGH STREET".PadRight(22), Field(rcw, 144, 165));
        Assert.Equal("COLUMBUS".PadRight(22), Field(rcw, 166, 187));
        Assert.Equal("OH", Field(rcw, 188, 189));
        Assert.Equal("43215", Field(rcw, 190, 194));

        // Filed: 1,900.00, 150.00, 2,000.00, 124.00, 2,000.00, 29.00; the December run adds 500.00, 40.00, 500.00, 31.00, 500.00, 7.25.
        Assert.Equal("00000190000", Field(rcw, 244, 254));
        Assert.Equal("00000240000", Field(rcw, 255, 265));
        Assert.Equal("00000015000", Field(rcw, 266, 276));
        Assert.Equal("00000019000", Field(rcw, 277, 287));
        Assert.Equal("00000200000", Field(rcw, 288, 298));
        Assert.Equal("00000250000", Field(rcw, 299, 309));
        Assert.Equal("00000012400", Field(rcw, 310, 320));
        Assert.Equal("00000015500", Field(rcw, 321, 331));
        Assert.Equal("00000200000", Field(rcw, 332, 342));
        Assert.Equal("00000250000", Field(rcw, 343, 353));
        Assert.Equal("00000002900", Field(rcw, 354, 364));
        Assert.Equal("00000003625", Field(rcw, 365, 375));

        // Fields not being corrected are blank, including the unchanged $100.00 under code D.
        Assert.Equal(Blanks(22), Field(rcw, 376, 397));
        Assert.Equal(Blanks(22), Field(rcw, 442, 463));
        Assert.Equal(Blanks(22), Field(rcw, 618, 639));
        Assert.Equal(Blanks(165), Field(rcw, 860, 1024));
    }

    [Fact]
    public void RctTotalsOnlyTheFieldsTheRcwCompleted()
    {
        var records = Write(FiledThenPaidAgain());
        var rct = records[3];
        var rcf = records[4];

        Assert.Equal("0000001", Field(rct, 4, 10));
        Assert.Equal("000000000190000", Field(rct, 11, 25));
        Assert.Equal("000000000240000", Field(rct, 26, 40));
        Assert.Equal("000000000015000", Field(rct, 41, 55));
        Assert.Equal("000000000019000", Field(rct, 56, 70));
        Assert.Equal("000000000200000", Field(rct, 71, 85));
        Assert.Equal("000000000250000", Field(rct, 86, 100));
        Assert.Equal("000000000012400", Field(rct, 101, 115));
        Assert.Equal("000000000015500", Field(rct, 116, 130));
        Assert.Equal("000000000200000", Field(rct, 131, 145));
        Assert.Equal("000000000250000", Field(rct, 146, 160));
        Assert.Equal("000000000002900", Field(rct, 161, 175));
        Assert.Equal("000000000003625", Field(rct, 176, 190));
        Assert.Equal(Blanks(834), Field(rct, 191, 1024));

        Assert.Equal("000000001", Field(rcf, 4, 12));
        Assert.Equal(Blanks(1012), Field(rcf, 13, 1024));
    }

    [Fact]
    public void CorrectingSocialSecurityWagesRepeatsMedicareWagesInBothColumns()
    {
        var data = Create();
        var lines = UsFormFigures.W2Lines(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates))
            .Select(l => l.Line == "EMP-002|3" ? l with { Amount = 5000m } : l)
            .ToList();
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, lines);

        var rcw = Write(data)[2];

        // Section 2.2: correcting only social security wages, the Medicare wages already reported go in both columns.
        Assert.Equal("234567890", Field(rcw, 13, 21));
        Assert.Equal(Blanks(44), Field(rcw, 244, 287));
        Assert.Equal("00000500000", Field(rcw, 288, 298));
        Assert.Equal("00000295050", Field(rcw, 299, 309));
        Assert.Equal(Blanks(22), Field(rcw, 310, 331));
        Assert.Equal("00000295050", Field(rcw, 332, 342));
        Assert.Equal("00000295050", Field(rcw, 343, 353));
        Assert.Equal(Blanks(22), Field(rcw, 354, 375));
    }

    [Fact]
    public void QualifiedOvertimeCorrectionGoesOnAnRco()
    {
        var data = Create();
        var lines = UsFormFigures.W2Lines(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates))
            .Where(l => l.Line != "EMP-002|12 TT")
            .ToList();
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, lines);

        var records = Write(data);

        // Code TT was left off Dana's filed W-2, so it was reported as zero and is now $100.00.
        Assert.Equal(["RCA", "RCE", "RCW", "RCO", "RCT", "RCU", "RCF"], records.Select(r => r[..3]).ToArray());
        Assert.Equal(Blanks(132), Field(records[2], 244, 375));
        Assert.Equal("00000000000", Field(records[3], 475, 485));
        Assert.Equal("00000010000", Field(records[3], 486, 496));
        Assert.Equal(Blanks(22), Field(records[3], 79, 100));
        Assert.Equal("0000001", Field(records[5], 4, 10));
        Assert.Equal("000000000000000", Field(records[5], 641, 655));
        Assert.Equal("000000000010000", Field(records[5], 656, 670));
        Assert.Equal(Blanks(15), Field(records[5], 101, 115));
    }

    [Fact]
    public void CorrectionsComeFromTheKeptFiguresAndTheCurrentOnes()
    {
        var data = FiledThenPaidAgain();

        var correction = Assert.Single(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));

        Assert.Equal("EMP-001", correction.Previous.Employee.Id);
        Assert.Equal(1900m, correction.Previous.Box1);
        Assert.Equal(2400m, correction.Correct.Box1);
        Assert.Equal(("D", 100m), Assert.Single(correction.Previous.Box12));
        Assert.Equal(1900m, Assert.Single(correction.Previous.States).Wages);
        Assert.Equal(2400m, Assert.Single(correction.Correct.States).Wages);
        Assert.Equal("51-123456", correction.Previous.States[0].EmployerStateId);
    }

    /// <summary>One run for Dana with $350.00 of cash tips, $150.00 of them counted for Social Security, and tip tax the pay could not cover.</summary>
    private static CompanyData Tipped()
    {
        var data = Create();
        data.PayRuns.Clear();
        data.Employees.Single(e => e.Id == "EMP-002").Us!.TippedOccupationCode = "102";

        var socialSecurity = Tax("social-security", 600m, 37.20m, 37.20m);
        socialSecurity.TipWages = 150m;
        socialSecurity.TipShortfall = 23.53m;
        var medicare = Tax("medicare", 600m, 8.70m, 8.70m);
        medicare.TipWages = 350m;
        medicare.TipShortfall = 14.50m;

        var line = Line("EMP-002", "Dana Smith Jr.", 600m, [Tax("federal", 600m, 50m), socialSecurity, medicare], []);
        line.Us!.CashTips = 350m;
        line.Us.TaxedCashTips = 350m;
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14), line));
        return data;
    }

    /// <summary>Marks the W-2s filed with the given boxes of Dana's holding other amounts than the pay runs give.</summary>
    private static void FileWith(CompanyData data, params (string Box, decimal Amount)[] reported)
    {
        var lines = UsFormFigures.W2Lines(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates))
            .Select(l => reported.Where(r => l.Line == $"EMP-002|{r.Box}").Select(r => l with { Amount = r.Amount }).FirstOrDefault() ?? l)
            .ToList();
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, lines);
    }

    [Fact]
    public void EfwcReportsBox7WithBoxes3And5()
    {
        var data = Tipped();
        FileWith(data, ("7", 100m));

        var records = Write(data);
        var rcw = records[2];
        var rct = records.Single(r => r.StartsWith("RCT", StringComparison.Ordinal));

        Assert.Equal("00000010000", Field(rcw, 376, 386));
        Assert.Equal("00000015000", Field(rcw, 387, 397));

        // Boxes 3 and 5 are unchanged, so each goes in both columns.
        Assert.Equal("00000045000", Field(rcw, 288, 298));
        Assert.Equal("00000045000", Field(rcw, 299, 309));
        Assert.Equal("00000060000", Field(rcw, 332, 342));
        Assert.Equal("00000060000", Field(rcw, 343, 353));
        Assert.Equal("000000000010000", Field(rct, 191, 205));
        Assert.Equal("000000000015000", Field(rct, 206, 220));
    }

    [Fact]
    public void EfwcReportsCodesAAndBAndTP()
    {
        var data = Tipped();
        FileWith(data, ("12 A", 20m), ("12 B", 10m), ("12 TP", 300m));

        var records = Write(data);
        var rco = records.Single(r => r.StartsWith("RCO", StringComparison.Ordinal));
        var rcu = records.Single(r => r.StartsWith("RCU", StringComparison.Ordinal));

        Assert.Equal("00000002000", Field(rco, 299, 309));
        Assert.Equal("00000002353", Field(rco, 310, 320));
        Assert.Equal("00000001000", Field(rco, 321, 331));
        Assert.Equal("00000001450", Field(rco, 332, 342));
        Assert.Equal("00000030000", Field(rco, 453, 463));
        Assert.Equal("00000035000", Field(rco, 464, 474));
        Assert.Equal("000000000002000", Field(rcu, 401, 415));
        Assert.Equal("000000000002353", Field(rcu, 416, 430));
        Assert.Equal("000000000001000", Field(rcu, 431, 445));
        Assert.Equal("000000000001450", Field(rcu, 446, 460));
        Assert.Equal("000000000030000", Field(rcu, 611, 625));
        Assert.Equal("000000000035000", Field(rcu, 626, 640));
    }

    [Fact]
    public void EfwcReportsAChangedOccupationCode()
    {
        var data = Tipped();
        FileWith(data);
        data.Employees.Single(e => e.Id == "EMP-002").Us!.TippedOccupationCode = "101";

        var rcw = Write(data)[2];

        Assert.Equal("102", Field(rcw, 1009, 1011));
        Assert.Equal("101", Field(rcw, 1012, 1014));
        Assert.Equal(Blanks(154), Field(rcw, 244, 397));
    }

    [Fact]
    public void ACorrectedTipAmountCarriesTheOccupationCodeEvenWhenTheCodeIsUnchanged()
    {
        var data = Tipped();
        FileWith(data, ("12 TP", 300m));

        var rcw = Write(data)[2];

        // Section 5.7, positions 1012-1014: with box 12 code TP present and above zero, a three-digit code must be entered.
        Assert.Equal(Blanks(3), Field(rcw, 1009, 1011));
        Assert.Equal("102", Field(rcw, 1012, 1014));
    }

    /// <summary>The two W-2s filed as they stand, so the filing keeps each employee's SSN and name as reported.</summary>
    private static CompanyData Filed()
    {
        var data = Create();
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, UsFormFigures.W2Lines(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates)));
        return data;
    }

    [Fact]
    public void AnSsnCorrectionCarriesTheSsnAndNameAsReported()
    {
        var data = Filed();
        data.Employees.Single(e => e.Id == "EMP-002").Us!.Ssn = "234-56-7899";

        var correction = Assert.Single(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));
        Assert.True(correction.SsnChanged);
        Assert.False(correction.NameChanged);
        Assert.True(Efw2cWriter.ChangesSsaFigures(correction));

        var records = Write(data);
        var rcw = records[2];

        // Section 2.5: the SSN and name as first reported let the SSA move the wages rather than post them twice.
        Assert.Equal(["RCA", "RCE", "RCW", "RCT", "RCF"], records.Select(r => r[..3]).ToArray());
        Assert.Equal("234567890", Field(rcw, 4, 12));
        Assert.Equal("234567899", Field(rcw, 13, 21));
        Assert.Equal("DANA".PadRight(15), Field(rcw, 22, 36));
        Assert.Equal(Blanks(15), Field(rcw, 37, 51));
        Assert.Equal("SMITH".PadRight(20), Field(rcw, 52, 71));
        Assert.Equal("DANA".PadRight(15), Field(rcw, 72, 86));
        Assert.Equal("SMITH".PadRight(20), Field(rcw, 102, 121));
        Assert.Equal(Blanks(616), Field(rcw, 244, 859));
        Assert.Equal("0000001", Field(records[3], 4, 10));
        Assert.Equal(Blanks(1014), Field(records[3], 11, 1024));
    }

    [Fact]
    public void ANameCorrectionCarriesTheNameAsReportedAndLeavesTheSsnBlank()
    {
        var data = Filed();
        data.Employees.Single(e => e.Id == "EMP-001").Name = "Casey R Jonas";

        var correction = Assert.Single(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));
        Assert.True(correction.NameChanged);
        Assert.False(correction.SsnChanged);

        var rcw = Write(data)[2];

        Assert.Equal(Blanks(9), Field(rcw, 4, 12));
        Assert.Equal("123456789", Field(rcw, 13, 21));
        Assert.Equal("CASEY".PadRight(15), Field(rcw, 22, 36));
        Assert.Equal("R".PadRight(15), Field(rcw, 37, 51));
        Assert.Equal("JONES".PadRight(20), Field(rcw, 52, 71));
        Assert.Equal("JONAS".PadRight(20), Field(rcw, 102, 121));
    }

    [Fact]
    public void ANameWrittenDifferentlyButReportedTheSameNeedsNoCorrection()
    {
        var data = Filed();
        data.Employees.Single(e => e.Id == "EMP-002").Name = "dana  smith jr";
        data.Employees.Single(e => e.Id == "EMP-001").Us!.Ssn = "123456789";

        Assert.Empty(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));
    }

    [Fact]
    public void AFilingKeptBeforeSsnsWereKeptStillLoadsAndCorrectsOnlyTheFigures()
    {
        var data = Filed();
        var json = JsonSerializer.Serialize(data.UsFiledForms!.Single());
        Assert.Contains("234567890", json);

        var older = JsonSerializer.Deserialize<UsFiledForm>("""{"id":"W2-2026","form":0,"year":2026,"filedAt":"2027-01-20T00:00:00Z","figures":{"EMP-001|1":1900}}""")!;
        Assert.Null(older.W2Employees);

        data.UsFiledForms!.Single().W2Employees = null;
        data.Employees.Single(e => e.Id == "EMP-002").Us!.Ssn = "234-56-7899";

        Assert.Empty(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));
    }

    [Fact]
    public void ForeignAndLongAddressesAndAPhoneExtensionGoInTheirOwnFields()
    {
        var data = FiledThenPaidAgain();
        var company = data.Settings.Company;
        company.Address = "Unter den Linden 77";
        company.City = "Berlin";
        company.ProvinceState = "Berlin";
        company.PostalCode = "10117";
        company.Country = "Germany";
        data.Employees.Single(e => e.Id == "EMP-001").Address =
            new Address { Street = "1 Executive Plaza Suite 4000", City = "Ottawa", State = "ON", ZipCode = "K1A 0B1", Country = "Canada" };
        company.UsPayroll!.KindOfEmployer = UsKindOfEmployer.TaxExempt;

        var records = Records(Efw2cWriter.Write(data, Year, Submitter with { ContactPhone = "614 555 0100 x 23" }, Efw2TestCompany.Rates), 1024);
        var rca = records[0];
        var rce = records[1];
        var rcw = records[2];

        Assert.Equal("UNTER DEN LINDEN 77".PadRight(22), Field(rca, 89, 110));
        Assert.Equal(Blanks(17), Field(rca, 155, 171));
        Assert.Equal("BERLIN".PadRight(23), Field(rca, 172, 194));
        Assert.Equal("10117".PadRight(15), Field(rca, 195, 209));
        Assert.Equal("GM", Field(rca, 210, 211));
        Assert.Equal("6145550100".PadRight(15), Field(rca, 239, 253));
        Assert.Equal("23".PadRight(5), Field(rca, 254, 258));

        Assert.Equal(Blanks(15), Field(rce, 167, 181));
        Assert.Equal("BERLIN".PadRight(23), Field(rce, 182, 204));
        Assert.Equal("10117".PadRight(15), Field(rce, 205, 219));
        Assert.Equal("GM", Field(rce, 220, 221));
        Assert.Equal("T", Field(rce, 227, 227));
        Assert.Equal("23".PadRight(5), Field(rce, 270, 274));

        Assert.Equal("SUITE 4000".PadRight(22), Field(rcw, 122, 143));
        Assert.Equal("1 EXECUTIVE PLAZA".PadRight(22), Field(rcw, 144, 165));
        Assert.Equal(Blanks(16), Field(rcw, 188, 203));
        Assert.Equal("ON".PadRight(23), Field(rcw, 204, 226));
        Assert.Equal("K1A 0B1".PadRight(15), Field(rcw, 227, 241));
        Assert.Equal("CA", Field(rcw, 242, 243));
    }

    [Fact]
    public void RcaTakesTheSuiteAsItsLocationAddress()
    {
        var data = FiledThenPaidAgain();
        data.Settings.Company.Address = "200 Front Street Suite 1200";

        var rca = Write(data)[0];

        Assert.Equal("SUITE 1200".PadRight(22), Field(rca, 89, 110));
        Assert.Equal("200 FRONT STREET".PadRight(22), Field(rca, 111, 132));
    }

    [Fact]
    public void RefusesWhenNothingTheSsaHoldsChanged()
    {
        var data = Create();
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, UsFormFigures.W2Lines(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates)));

        Assert.Empty(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));
        Assert.Throws<InvalidOperationException>(() => Efw2cWriter.Write(data, Year, Submitter, Efw2TestCompany.Rates));
        Assert.Throws<NotSupportedException>(() => Efw2cWriter.Write(FiledThenPaidAgain(), 2027, Submitter, Efw2TestCompany.Rates));
    }
}
