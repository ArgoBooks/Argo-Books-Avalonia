using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Efw2;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Efw2TestCompany;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>W-2 boxes 7, 12 A, B and TP and 14b, the W-3 and the W-2c, from tip figures on hand-made pay lines in the 2026 test company.</summary>
public class UsW2TipsTests
{
    private const string Dana = "EMP-002";

    private static CompanyData NoRuns()
    {
        var data = new CompanyData();
        Fill(data);
        data.PayRuns.Clear();
        return data;
    }

    private static PayRunLine TipLine(string employeeId, decimal gross, List<UsTaxLine> taxes,
        decimal cardTips = 0m, decimal cashTips = 0m, decimal taxedCard = 0m, decimal taxedCash = 0m)
    {
        var line = Line(employeeId, employeeId == Dana ? "Dana Smith Jr." : "Casey R Jones", gross, taxes, []);
        line.Us!.CardTips = cardTips;
        line.Us.CashTips = cashTips;
        line.Us.TaxedCardTips = taxedCard;
        line.Us.TaxedCashTips = taxedCash;
        return line;
    }

    private static UsTaxLine Ss(decimal wages, decimal employee, decimal tipWages = 0m, decimal shortfall = 0m,
        decimal collectedForEarlier = 0m, decimal writtenOff = 0m)
    {
        var tax = Tax("social-security", wages, employee, Math.Round(wages * 0.062m, 2));
        tax.TipWages = tipWages;
        tax.TipShortfall = shortfall;
        tax.CollectedForEarlier = collectedForEarlier;
        tax.WrittenOff = writtenOff;
        return tax;
    }

    private static UsTaxLine Mc(decimal wages, decimal employee, decimal tipWages = 0m, decimal shortfall = 0m,
        decimal collectedForEarlier = 0m, decimal writtenOff = 0m, decimal uncollected = 0m)
    {
        var tax = Tax("medicare", wages, employee, Math.Round(wages * 0.0145m, 2));
        tax.TipWages = tipWages;
        tax.TipShortfall = shortfall;
        tax.CollectedForEarlier = collectedForEarlier;
        tax.WrittenOff = writtenOff;
        tax.Uncollected = uncollected;
        return tax;
    }

    private static UsW2 W2Of(CompanyData data, string employeeId = Dana) =>
        UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates).Single(w => w.Employee.Id == employeeId);

    private static decimal Code(UsW2 w2, string code) => w2.Box12.Where(c => c.Code == code).Sum(c => c.Amount);

    [Fact]
    public void W2BoxesIncludeTips()
    {
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            TipLine(Dana, 600m, [Tax("federal", 600m, 50m), Ss(600m, 37.20m, tipWages: 100m), Mc(600m, 8.70m, tipWages: 100m)],
                cashTips: 100m, taxedCash: 100m)));

        var w2 = W2Of(data);

        Assert.Equal((600m, 500m, 600m, 100m), (w2.Box1, w2.Box3, w2.Box5, w2.Box7));
        Assert.DoesNotContain(UsFormFigures.W2Lines([w2]), l => UsFormFigures.BoxOf(l) == "8");
        Assert.Contains(UsFormFigures.W2Lines([w2]), l => l.Line == "EMP-002|7" && l.Amount == 100m);
    }

    [Fact]
    public void SocialSecurityWagesAndTipsStopAtTheBase()
    {
        // The 2026 wage base is $184,500: the pay's $400 base fills the room before its $300 of tips, so $100 of tips is Social Security tips.
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 6, 30),
            TipLine(Dana, 184_000m, [Tax("federal", 184_000m, 30_000m), Ss(184_000m, 11_408m), Mc(184_000m, 2_668m)])));
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 8, 14),
            TipLine(Dana, 700m, [Tax("federal", 700m, 100m), Ss(500m, 31m, tipWages: 100m), Mc(700m, 10.15m, tipWages: 300m)],
                cashTips: 300m, taxedCash: 300m)));

        var w2 = W2Of(data);

        Assert.Equal(184_400m, w2.Box3);
        Assert.Equal(100m, w2.Box7);
        Assert.Equal(184_500m, w2.Box3 + w2.Box7);
        Assert.Equal(184_700m, w2.Box5);
    }

    [Fact]
    public void UncollectedGoesInCodesAAndB()
    {
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 7, 15),
            TipLine(Dana, 1_100m,
                [Tax("federal", 1_100m, 0m), Ss(1_100m, 24.67m, tipWages: 1_000m, shortfall: 43.53m),
                    Mc(1_100m, 1.45m, tipWages: 1_000m, shortfall: 14.50m, uncollected: 8.28m)],
                cashTips: 1_000m, taxedCash: 1_000m)));
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 7, 31),
            TipLine(Dana, 1_000m, [Tax("federal", 1_000m, 80m), Ss(1_000m, 82m, collectedForEarlier: 20m), Mc(1_000m, 14.50m)])));
        data.PayRuns.Add(Run("PR-003", new DateTime(Year, 8, 14),
            TipLine(Dana, 1_000m, [Tax("federal", 1_000m, 80m), Ss(1_000m, 62m, writtenOff: 23.53m), Mc(1_000m, 14.50m, writtenOff: 14.50m)])));

        var w2 = W2Of(data);

        Assert.Equal(23.53m, Code(w2, "A"));
        Assert.Equal(24.67m + 82m + 62m, w2.Box4);
        Assert.Equal(14.50m, Code(w2, "B"));
        Assert.Equal(1.45m + 14.50m + 14.50m, w2.Box6);
        Assert.Equal((0m, 0m), UsFormFigures.YearEndTipWriteOffs(data, Year).GetValueOrDefault(Dana));
    }

    [Fact]
    public void W2CarriesTheYearEndWriteOff()
    {
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 7, 15),
            TipLine(Dana, 1_100m, [Tax("federal", 1_100m, 0m), Ss(1_100m, 24.67m, tipWages: 1_000m, shortfall: 43.53m), Mc(1_100m, 15.95m, tipWages: 1_000m)],
                cashTips: 1_000m, taxedCash: 1_000m)));

        Assert.Equal(43.53m, Code(W2Of(data), "A"));
        Assert.Equal((43.53m, 0m), UsFormFigures.YearEndTipWriteOffs(data, Year)[Dana]);
    }

    [Fact]
    public void VoidingAShortRunALaterPayCollectedLeavesCodesAAndBAtZero()
    {
        // 15 July: 20 of pay and 1,000 of cash tips leave 43.53 and 14.50 short; 29 July collects both; 15 July is voided and run again with 100 of tips.
        var data = NoRuns();
        data.Employees.Single(e => e.Id == Dana).Us!.TippedOccupationCode = "102";
        var typo = Run("PR-001", new DateTime(Year, 7, 15),
            TipLine(Dana, 1_020m, [Tax("federal", 1_020m, 0m), Ss(1_020m, 19.71m, tipWages: 1_000m, shortfall: 43.53m),
                Mc(1_020m, 0.29m, tipWages: 1_000m, shortfall: 14.50m)], cashTips: 1_000m, taxedCash: 1_000m));
        data.PayRuns.Add(typo);
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 7, 29),
            TipLine(Dana, 1_000m, [Tax("federal", 1_000m, 80m), Ss(1_000m, 105.53m, collectedForEarlier: 43.53m),
                Mc(1_000m, 29m, collectedForEarlier: 14.50m)])));
        Assert.NotNull(new UsPayrollService().Void(data, typo));
        data.PayRuns.Add(Run("PR-003", new DateTime(Year, 7, 15),
            TipLine(Dana, 120m, [Tax("federal", 120m, 0m), Ss(120m, 7.44m, tipWages: 100m), Mc(120m, 1.74m, tipWages: 100m)],
                cashTips: 100m, taxedCash: 100m)));

        var w2 = W2Of(data);

        Assert.Equal((0m, 0m), (Code(w2, "A"), Code(w2, "B")));
        Assert.Contains(Efw2TestCompany.Records(Efw2Writer.Write(data, Year, Submitter, Efw2TestCompany.Rates), 512), r => r.StartsWith("RW", StringComparison.Ordinal));
    }

    [Fact]
    public void ALaterShortfallStillGoesInCodeAAfterAVoidedOneWasCollected()
    {
        // The 29 July collection belonged to the voided 15 July run, so it does not cancel 12 August's own 10.00.
        var data = NoRuns();
        var typo = Run("PR-001", new DateTime(Year, 7, 15),
            TipLine(Dana, 1_020m, [Tax("federal", 1_020m, 0m), Ss(1_020m, 19.71m, tipWages: 1_000m, shortfall: 43.53m), Mc(1_020m, 14.79m, tipWages: 1_000m)],
                cashTips: 1_000m, taxedCash: 1_000m));
        data.PayRuns.Add(typo);
        data.PayRuns.Add(Run("PR-002", new DateTime(Year, 7, 29),
            TipLine(Dana, 1_000m, [Tax("federal", 1_000m, 80m), Ss(1_000m, 105.53m, collectedForEarlier: 43.53m), Mc(1_000m, 14.50m)])));
        Assert.NotNull(new UsPayrollService().Void(data, typo));
        data.PayRuns.Add(Run("PR-003", new DateTime(Year, 8, 12),
            TipLine(Dana, 300m, [Tax("federal", 300m, 0m), Ss(300m, 8.60m, tipWages: 290m, shortfall: 10m), Mc(300m, 4.35m, tipWages: 290m)],
                cashTips: 290m, taxedCash: 290m)));

        Assert.Equal(10m, Code(W2Of(data), "A"));
    }

    [Fact]
    public void TipsReportedGoInCodeTP()
    {
        var data = NoRuns();
        data.Employees.Single(e => e.Id == Dana).EarlierThisYear = new EarlierThisYear
        {
            Year = Year,
            PaidThrough = new DateTime(Year, 3, 31),
            GrossPay = 5_000m,
            UsTipsReported = 200m,
            UsTaxes =
            [
                new UsTaxAmount { Code = "federal", TaxableWages = 5_000m, Withheld = 400m },
                new UsTaxAmount { Code = "social-security", TaxableWages = 5_000m, Withheld = 310m },
                new UsTaxAmount { Code = "medicare", TaxableWages = 5_000m, Withheld = 72.50m },
            ],
        };
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            TipLine(Dana, 650m, [Tax("federal", 650m, 50m), Ss(650m, 40.30m, tipWages: 150m), Mc(650m, 9.43m, tipWages: 150m)],
                cardTips: 100m, cashTips: 50m, taxedCard: 100m, taxedCash: 50m)));

        var w2 = W2Of(data);

        Assert.Equal(350m, Code(w2, "TP"));
        Assert.Equal(5_650m, w2.Box1);
    }

    [Fact]
    public void UntaxedTipsAreNotOnTheW2()
    {
        // Casey claims exempt on the W-4, so box 1 comes from gross pay, which still holds the untaxed tips.
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            TipLine(Dana, 519.99m, [Tax("federal", 500m, 40m), Ss(500m, 31m), Mc(500m, 7.25m)], cashTips: 19.99m),
            TipLine("EMP-001", 519.99m, [Ss(500m, 31m), Mc(500m, 7.25m)], cashTips: 19.99m)));

        foreach (var w2 in UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates))
        {
            Assert.Equal((500m, 500m, 500m, 0m), (w2.Box1, w2.Box3, w2.Box5, w2.Box7));
            Assert.Equal(0m, Code(w2, "TP"));
            Assert.Null(w2.TippedOccupationCode);
        }
    }

    [Fact]
    public void OccupationCodeGoesInBox14b()
    {
        var data = NoRuns();
        var dana = data.Employees.Single(e => e.Id == Dana);
        dana.Us!.GetsTips = true;
        dana.Us.TippedOccupationCode = "102";
        data.Employees.Single(e => e.Id == "EMP-001").Us!.GetsTips = true;
        data.Employees.Add(new Employee { Id = "EMP-003", Name = "Lee Park", Province = "OH", Us = new UsEmployee { Ssn = "345-67-8901", GetsTips = true } });
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            TipLine(Dana, 600m, [Tax("federal", 600m, 50m), Ss(600m, 37.20m, tipWages: 100m), Mc(600m, 8.70m, tipWages: 100m)],
                cashTips: 100m, taxedCash: 100m),
            TipLine("EMP-001", 600m, [Tax("federal", 600m, 50m), Ss(600m, 37.20m, tipWages: 100m), Mc(600m, 8.70m, tipWages: 100m)],
                cardTips: 100m, taxedCard: 100m),
            Line("EMP-003", "Lee Park", 500m, [Tax("federal", 500m, 40m), Ss(500m, 31m), Mc(500m, 7.25m)], [])));

        Assert.Equal("102", W2Of(data).TippedOccupationCode);
        Assert.Equal(UsTippedOccupations.NotListed, W2Of(data, "EMP-001").TippedOccupationCode);
        Assert.Null(W2Of(data, "EMP-003").TippedOccupationCode);

        var lines = UsFormFigures.W2Lines(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates));
        Assert.Contains(lines, l => l.Line == "EMP-002|14b 102" && l.Amount == 1m);
        Assert.Contains(lines, l => l.Line == "EMP-001|14b 000" && l.Amount == 1m);
        Assert.DoesNotContain(lines, l => l.Line.StartsWith("EMP-003|14b", StringComparison.Ordinal) || l.Line == "EMP-003|7");
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(W2PdfRenderer.Render(data, UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates)), 0, 4));
    }

    [Fact]
    public void W3TotalsBox7Only()
    {
        var data = NoRuns();
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            TipLine(Dana, 600m, [Tax("federal", 600m, 50m), Ss(600m, 12m, tipWages: 100m, shortfall: 25.20m), Mc(600m, 8.70m, tipWages: 100m)],
                cashTips: 100m, taxedCash: 100m),
            TipLine("EMP-001", 550m, [Tax("federal", 550m, 45m), Ss(550m, 34.10m, tipWages: 50m), Mc(550m, 7.98m, tipWages: 50m)],
                cardTips: 50m, taxedCard: 50m)));

        var totals = W2PdfRenderer.W3Totals(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates));

        Assert.Equal(150m, totals["7"]);
        Assert.Equal(1_000m, totals["3"]);
        Assert.Equal(0m, totals["12a"]);
        Assert.DoesNotContain(totals.Keys, k => k is "12 A" or "12 B" or "12 TP" || k.StartsWith("14b", StringComparison.Ordinal));
    }

    [Fact]
    public void FiveCodesPrintOnTwoW2s()
    {
        var data = NoRuns();
        var w2 = new UsW2(data.Employees[1], 1_000m, 0m, 900m, 55.80m, 1_000m, 14.50m,
            [("A", 6.20m), ("B", 1.45m), ("D", 50m), ("TP", 100m), ("W", 25m)], false, true, [], []) { Year = Year, Box7 = 100m, TippedOccupationCode = "102" };

        var sets = W2PdfRenderer.Box12Sets(w2);

        Assert.Equal([4, 1], sets.Select(s => s.Count));
        Assert.Equal([("W", 25m)], sets[1]);
        Assert.Single(W2PdfRenderer.Box12Sets(w2 with { Box12 = [] }));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(W2PdfRenderer.Render(data, [w2]), 0, 4));
    }

    [Fact]
    public void W2cShowsBox7And14bChanges()
    {
        var data = NoRuns();
        data.Employees.Single(e => e.Id == Dana).Us!.TippedOccupationCode = "102";
        data.PayRuns.Add(Run("PR-001", new DateTime(Year, 8, 14),
            TipLine(Dana, 600m, [Tax("federal", 600m, 50m), Ss(600m, 37.20m, tipWages: 100m), Mc(600m, 8.70m, tipWages: 100m)],
                cashTips: 100m, taxedCash: 100m)));
        UsFormFigures.MarkFiled(data, UsFormKind.W2, Year, null, null, UsFormFigures.W2Lines([W2Of(data)]));

        data.Employees.Single(e => e.Id == Dana).Us!.TippedOccupationCode = "103";
        var line = data.PayRuns[0].Lines[0];
        line.GrossPay = 650m;
        line.Us!.CashTips = 150m;
        line.Us.TaxedCashTips = 150m;
        line.Us.Taxes = [Tax("federal", 650m, 55m), Ss(650m, 40.30m, tipWages: 150m), Mc(650m, 9.43m, tipWages: 150m)];

        var correction = Assert.Single(UsFormFigures.W2Corrections(data, Year, Efw2TestCompany.Rates));
        var changed = W2cPdfRenderer.ChangedBoxes(correction).ToDictionary(b => b.Box, b => (b.Previous, b.Correct));

        Assert.Equal((100m, 150m), changed["7"]);
        Assert.Equal((1m, 0m), changed["14b 102"]);
        Assert.Equal((0m, 1m), changed["14b 103"]);
        Assert.Equal((100m, 150m), changed["12 TP"]);
        Assert.Equal(("102", "103"), (correction.Previous.TippedOccupationCode, correction.Correct.TippedOccupationCode));
        Assert.Equal(100m, correction.Previous.Box7);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(W2cPdfRenderer.Render(data, [correction]), 0, 4));
    }
}
