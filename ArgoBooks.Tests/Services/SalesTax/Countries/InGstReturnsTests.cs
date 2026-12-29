using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

/// <summary>India's GST returns, payments and statements from the rules file, checked against the hand-worked dates of the sample businesses in the India design.</summary>
public class InGstReturnsTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("IN");

    private static TaxAgencyRule Agency => Rules.Agency("in-gst")!;

    private static readonly ReturnFacts Deshmukh = new("regular", SalesTaxFrequency.Monthly, 4, "MH", Turnover: (_, _) => 24_000_000m);

    private static readonly ReturnFacts SaiKirana = new("composition", SalesTaxFrequency.Quarterly, 4, "MH");

    private static ReturnFacts Qrmp(string region) => new("regular", SalesTaxFrequency.Quarterly, 4, region, Turnover: (_, _) => 9_000_000m);

    private static List<(string Id, DateTime Due)> Ending(ReturnFacts facts, DateTime from, DateTime to) =>
        SalesTaxReturnSchedule.EndingBetween(Rules, "in-gst", facts, from, to).Select(r => (r.Rule.Id, r.Due)).ToList();

    [Fact(DisplayName = "Design section 3: Deshmukh Home Furnishings files December 2026 GSTR-1 by 11-01-2027, gets GSTR-2B on 14-01-2027 and files GSTR-3B by 20-01-2027")]
    public void MonthlyFiler_December()
    {
        var december = Ending(Deshmukh, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31));

        Assert.Equal(
        [
            ("gstr-1", new DateTime(2027, 1, 11)),
            ("gstr-2b", new DateTime(2027, 1, 14)),
            ("gstr-3b", new DateTime(2027, 1, 20)),
        ], december);
    }

    [Fact(DisplayName = "Design section 3: November 2026's GSTR-1, GSTR-2B and GSTR-3B fall on 11-12-2026, 14-12-2026 and 20-12-2026")]
    public void MonthlyFiler_November()
    {
        var november = Ending(Deshmukh, new DateTime(2026, 11, 1), new DateTime(2026, 11, 30));

        Assert.Equal([new DateTime(2026, 12, 11), new DateTime(2026, 12, 14), new DateTime(2026, 12, 20)], november.Select(r => r.Due));
    }

    [Fact(DisplayName = "CGST Rules r.80: GSTR-9 for 2025-26 is due 31-12-2026 and for 2026-27 31-12-2027; no GSTR-9C at ₹2.4 crore")]
    public void MonthlyFiler_YearlyReturns()
    {
        var yearly = SalesTaxReturnSchedule.EndingBetween(Rules, "in-gst", Deshmukh, new DateTime(2026, 3, 31), new DateTime(2027, 3, 31))
            .Where(r => r.Rule.Due.Frequency == SalesTaxFrequency.Yearly)
            .ToList();

        Assert.Equal(["gstr-9", "gstr-9"], yearly.Select(r => r.Rule.Id));
        Assert.Equal([new DateTime(2026, 12, 31), new DateTime(2027, 12, 31)], yearly.Select(r => r.Due));
        Assert.Equal(new DateTime(2025, 4, 1), yearly[0].PeriodStart);
        Assert.Equal(new DateTime(2026, 3, 31), yearly[0].PeriodEnd);
    }

    [Fact(DisplayName = "N 15/2025-CT and r.80(3): GSTR-9 is left out up to ₹2 crore, and GSTR-9C is added above ₹5 crore")]
    public void YearlyReturns_FollowTurnover()
    {
        static List<string> Yearly(decimal turnover) =>
            SalesTaxReturnSchedule.EndingBetween(Rules, "in-gst", Deshmukh with { Turnover = (_, _) => turnover }, new DateTime(2027, 3, 31), new DateTime(2027, 3, 31))
                .Where(r => r.Rule.Due.Frequency == SalesTaxFrequency.Yearly).Select(r => r.Rule.Id).ToList();

        Assert.Empty(Yearly(20_000_000m));
        Assert.Equal(["gstr-9"], Yearly(20_000_001m));
        Assert.Equal(["gstr-9", "gstr-9c"], Yearly(60_000_000m));
        Assert.Equal(["gstr-9", "gstr-9c"], SalesTaxReturnSchedule.EndingBetween(Rules, "in-gst", Deshmukh with { Turnover = null },
            new DateTime(2027, 3, 31), new DateTime(2027, 3, 31)).Where(r => r.Rule.Due.Frequency == SalesTaxFrequency.Yearly).Select(r => r.Rule.Id));
    }

    [Fact(DisplayName = "Design S21: Sai Kirana Stores' CMP-08 for Apr-Jun, Jul-Sep and Oct-Dec 2026 is due 18-07-2026, 18-10-2026 and 18-01-2027")]
    public void Composition_Cmp08()
    {
        var quarters = Ending(SaiKirana, new DateTime(2026, 4, 1), new DateTime(2026, 12, 31));

        Assert.Equal(
        [
            ("cmp-08", new DateTime(2026, 7, 18)),
            ("cmp-08", new DateTime(2026, 10, 18)),
            ("cmp-08", new DateTime(2027, 1, 18)),
        ], quarters);
    }

    [Fact(DisplayName = "CGST Rules r.62(2): GSTR-4 for 2025-26 is due 30-06-2026 and for 2026-27 30-06-2027; 30 April for 2023-24")]
    public void Composition_Gstr4()
    {
        var years = Ending(SaiKirana, new DateTime(2024, 1, 1), new DateTime(2027, 3, 31)).Where(r => r.Id == "gstr-4").ToList();

        Assert.Equal(
        [
            ("gstr-4", new DateTime(2024, 4, 30)),
            ("gstr-4", new DateTime(2025, 6, 30)),
            ("gstr-4", new DateTime(2026, 6, 30)),
            ("gstr-4", new DateTime(2027, 6, 30)),
        ], years);
    }

    [Fact(DisplayName = "CGST Act s.10: a composition dealer files no GSTR-1, GSTR-3B or GSTR-9")]
    public void Composition_FilesNoRegularReturns()
    {
        var ids = Ending(SaiKirana, new DateTime(2026, 4, 1), new DateTime(2027, 3, 31)).Select(r => r.Id).Distinct();

        Assert.Equal(["cmp-08", "gstr-4"], ids.OrderBy(i => i));
    }

    [Fact(DisplayName = "Circular 143/13/2020-GST and r.59: a QRMP quarter in Maharashtra has IFF by the 13th and PMT-06 by the 25th for its first two months, GSTR-1 by 13-01 and GSTR-3B by 22-01")]
    public void Qrmp_Maharashtra()
    {
        var quarter = Ending(Qrmp("MH"), new DateTime(2026, 10, 1), new DateTime(2026, 12, 31));

        Assert.Equal(
        [
            ("iff", new DateTime(2026, 11, 13)),
            ("pmt-06", new DateTime(2026, 11, 25)),
            ("iff", new DateTime(2026, 12, 13)),
            ("pmt-06", new DateTime(2026, 12, 25)),
            ("gstr-1", new DateTime(2027, 1, 13)),
            ("gstr-2b", new DateTime(2027, 1, 14)),
            ("gstr-3b", new DateTime(2027, 1, 22)),
        ], quarter);
    }

    [Theory(DisplayName = "CGST Rules r.61(1)(ii) table (N 82/2020-CT): quarterly GSTR-3B is due the 22nd or the 24th by the State")]
    [InlineData("MH", 22)]
    [InlineData("KA", 22)]
    [InlineData("GJ", 22)]
    [InlineData("DL", 24)]
    [InlineData("UP", 24)]
    [InlineData("WB", 24)]
    public void Qrmp_Gstr3bByState(string region, int day)
    {
        var gstr3b = SalesTaxReturnSchedule.EndingBetween(Rules, "in-gst", Qrmp(region), new DateTime(2026, 10, 1), new DateTime(2026, 12, 31))
            .Single(r => r.Rule.Id == "gstr-3b");

        Assert.Equal(new DateTime(2027, 1, day), gstr3b.Due);
        Assert.Equal(new DateTime(2026, 10, 1), gstr3b.PeriodStart);
    }

    [Fact(DisplayName = "Section 13 item 12: Maharashtra's quarterly GSTR-3B is the 22nd, the same as the agency's main due rule gives")]
    public void Qrmp_MatchesTheMainDueRule()
    {
        Assert.Equal(new DateTime(2027, 1, 22), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2026, 12, 31), SalesTaxFrequency.Quarterly, filingMethodId: "regular", region: "MH"));
        Assert.Equal(new DateTime(2027, 1, 24), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2026, 12, 31), SalesTaxFrequency.Quarterly, filingMethodId: "regular", region: "DL"));
    }

    [Fact(DisplayName = "N 84/2020-CT, N 85/2020-CT, r.59: QRMP up to ₹5 crore, PMT-06 fixed sum 35% or 100%, IFF up to ₹50 lakh and optional")]
    public void Qrmp_Figures()
    {
        Assert.Equal(50_000_000m, Assert.Single(Agency.FrequencyLimits!, l => l.Frequency == SalesTaxFrequency.Quarterly).TurnoverUpTo);

        ReturnRule pmt06 = Agency.Returns!.Single(r => r.Id == "pmt-06");
        Assert.Equal(ReturnRule.KindPayment, pmt06.Kind);
        Assert.Equal(35m, pmt06.FixedSumPercent);
        Assert.Equal(100m, pmt06.FixedSumPercentAfterMonthly);

        ReturnRule iff = Agency.Returns!.Single(r => r.Id == "iff");
        Assert.True(iff.Optional);
        Assert.Equal(5_000_000m, iff.ValueLimit);
    }

    [Fact(DisplayName = "A monthly filer has no IFF or PMT-06, and a quarterly filer no monthly GSTR-1 or GSTR-3B")]
    public void Frequencies_PickTheirOwnReturns()
    {
        var monthly = Ending(Deshmukh, new DateTime(2026, 10, 1), new DateTime(2026, 12, 31)).Select(r => r.Id).ToList();
        var quarterly = Ending(Qrmp("MH"), new DateTime(2026, 10, 1), new DateTime(2026, 12, 31));

        Assert.DoesNotContain("iff", monthly);
        Assert.DoesNotContain("pmt-06", monthly);
        Assert.Equal(3, monthly.Count(id => id == "gstr-3b"));
        Assert.Single(quarterly, r => r.Id == "gstr-3b");
        Assert.Single(quarterly, r => r.Id == "gstr-1");
    }

    [Fact(DisplayName = "Design S23: a return the agency extends keeps the rules' date to show struck through")]
    public void AnExtension_IsMarked()
    {
        SalesTaxRules rules = SalesTaxTestRules.Copy("IN");
        rules.Agency("in-gst")!.Returns!.First(r => r.Id == "gstr-3b").DueDateMoves = [new DueDateMove { From = new DateTime(2027, 1, 20), To = new DateTime(2027, 1, 27) }];

        ScheduledReturn gstr3b = SalesTaxReturnSchedule.EndingBetween(rules, "in-gst", Deshmukh, new DateTime(2026, 12, 1), new DateTime(2026, 12, 31))
            .Single(r => r.Rule.Id == "gstr-3b");

        Assert.True(gstr3b.Extended);
        Assert.Equal(new DateTime(2027, 1, 27), gstr3b.Due);
        Assert.Equal(new DateTime(2027, 1, 20), gstr3b.RulesDue);
    }

    [Fact(DisplayName = "The due dates list for January 2027 holds the December returns, and the last days of December the yearly GSTR-9")]
    public void DueBetween_Window()
    {
        var due = SalesTaxReturnSchedule.DueBetween(Rules, "in-gst", Deshmukh, new DateTime(2027, 1, 1), new DateTime(2027, 1, 31));

        Assert.Equal(["gstr-1", "gstr-2b", "gstr-3b"], due.Select(r => r.Rule.Id));
        Assert.All(due, r => Assert.Equal(new DateTime(2026, 12, 31), r.PeriodEnd));
        Assert.Equal(new DateTime(2026, 12, 31), Assert.Single(SalesTaxReturnSchedule.DueBetween(Rules, "in-gst", Deshmukh,
            new DateTime(2026, 12, 21), new DateTime(2026, 12, 31))).Due);
    }

    [Fact(DisplayName = "A company's registration reads its State, method and frequency from the company file")]
    public void FromTheCompany()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.ProvinceState = "Delhi";
        var reg = new TaxRegistration
        {
            Id = "REG-1", Country = "IN", AgencyId = "in-gst", IsHome = true, FilingMethodId = "regular",
            Frequency = SalesTaxFrequency.Quarterly, YearStartMonth = 4
        };
        data.Settings.Company.SalesTaxRegistrations.Add(reg);

        var returns = SalesTaxReturnSchedule.EndingBetween(data, reg, new DateTime(2026, 10, 1), new DateTime(2026, 12, 31), SalesTaxTestRules.Service("IN"));

        Assert.Equal(new DateTime(2027, 1, 24), returns.Single(r => r.Rule.Id == "gstr-3b").Due);
    }

    [Fact(DisplayName = "Every return names an official form and says whether its figures were confirmed")]
    public void ReturnNames()
    {
        Assert.Equal(["CMP-08", "GSTR-1", "GSTR-2B", "GSTR-3B", "GSTR-4", "GSTR-9", "GSTR-9C", "IFF", "PMT-06"],
            Agency.Returns!.Select(r => r.Name).Distinct().OrderBy(n => n, StringComparer.Ordinal));
        Assert.False(Agency.Returns!.Single(r => r.Id == "gstr-9").Checked);
        Assert.True(Agency.Returns!.Single(r => r.Id == "cmp-08").Checked);
    }

    [Fact(DisplayName = "CGST Rules r.138: goods over ₹50,000 need an e-way bill, valid a day for each 200 km")]
    public void EwayBill_National()
    {
        EwayBillRule bill = Rules.EwayBill!;

        Assert.True(bill.Needed(50_000.01m, withinState: false, "MH"));
        Assert.False(bill.Needed(50_000m, withinState: false, "MH"));
        Assert.True(bill.Needed(60_000m, withinState: true, "KA"));
        Assert.True(bill.LimitFor(false, "KA").Checked);
        Assert.Equal(50, bill.VehicleOptionalKm);
    }

    [Fact(DisplayName = "Section 13 item 7: inside Maharashtra the limit is ₹1 lakh, shipped unconfirmed")]
    public void EwayBill_Maharashtra()
    {
        EwayBillRule bill = Rules.EwayBill!;
        EwayBillStateLimit limit = bill.LimitFor(withinState: true, "MH");

        Assert.Equal(100_000m, limit.Limit);
        Assert.False(limit.Checked);
        Assert.False(bill.Needed(60_000m, withinState: true, "MH"));
        Assert.True(bill.Needed(60_000m, withinState: false, "MH"));
    }

    [Fact(DisplayName = "Rajasthan notification of 30 March 2021: no e-way bill inside the state up to ₹1 lakh, confirmed on the state's page")]
    public void EwayBill_Rajasthan()
    {
        EwayBillStateLimit limit = Rules.EwayBill!.LimitFor(withinState: true, "RJ");

        Assert.Equal(100_000m, limit.Limit);
        Assert.True(limit.Checked);
        Assert.Contains("rajtax.gov.in", limit.Source);
    }

    [Theory(DisplayName = "Design S12: INV/26-27/0412 for 12 km is valid to 09-12-2026 and INV/26-27/0445 for 450 km to 26-12-2026")]
    [InlineData("2026-12-08", 12, "2026-12-09")]
    [InlineData("2026-12-23", 450, "2026-12-26")]
    [InlineData("2026-12-23", 200, "2026-12-24")]
    [InlineData("2026-12-23", 201, "2026-12-25")]
    [InlineData("2026-12-23", 840, "2026-12-28")]
    public void EwayBill_Validity(string generated, int km, string until)
    {
        Assert.Equal(DateTime.Parse(until), Rules.EwayBill!.ValidUntil(DateTime.Parse(generated), km));
    }

    [Fact(DisplayName = "CGST Rules r.138(10): over-dimensional cargo gets a day for each 20 km")]
    public void EwayBill_OverDimensional()
    {
        Assert.Equal(new DateTime(2026, 12, 13), Rules.EwayBill!.ValidUntil(new DateTime(2026, 12, 8), 100, overDimensional: true));
    }

    [Theory(DisplayName = "CGST Act s.10 and N 14/2019-CT: composition up to ₹1.5 crore, ₹75 lakh in the special category States, ₹50 lakh for services")]
    [InlineData("trader", "MH", 15_000_000)]
    [InlineData("manufacturer", "KA", 15_000_000)]
    [InlineData("restaurant", "SK", 7_500_000)]
    [InlineData("trader", "UK", 7_500_000)]
    [InlineData("services", "MH", 5_000_000)]
    [InlineData("services", "SK", 5_000_000)]
    public void Composition_TurnoverLimits(string option, string region, int limit)
    {
        Assert.Equal(limit, Rules.FilingMethods.Single(m => m.Id == "composition").TurnoverLimitFor(option, region));
    }

    [Fact(DisplayName = "Design S2 and S6: composition rate choices and the document headings")]
    public void RatesAndTitles()
    {
        var rates = Rules.FilingMethods.Single(m => m.Id == "composition").Rates.ToDictionary(r => r.Option!, r => r.Percent);
        Assert.Equal(1m, rates["trader"]);
        Assert.Equal(1m, rates["manufacturer"]);
        Assert.Equal(5m, rates["restaurant"]);
        Assert.Equal(6m, rates["services"]);

        Assert.Equal("Tax Invoice", Agency.InvoiceTitle);
        Assert.Equal("Bill of Supply", Agency.DocumentTitle("billOfSupply"));
        Assert.Equal("Credit Note", Agency.DocumentTitle("creditNote"));
        Assert.Equal("Debit Note", Agency.DocumentTitle("debitNote"));
        Assert.Equal("Payment Voucher", Agency.DocumentTitle("paymentVoucher"));
        Assert.Equal("TAX INVOICE (SELF-INVOICE, REVERSE CHARGE)", Agency.DocumentTitle("selfInvoice")!.ToUpperInvariant());
        Assert.Equal("billOfSupply", Rules.Code("composition")!.DocumentKind);
        Assert.Equal("billOfSupply", Rules.Code("exempt")!.DocumentKind);
        Assert.Null(Rules.Code("export")!.DocumentKind);
    }

    [Fact(DisplayName = "CGST Rules r.96A: the LUT is made on RFD-11 for the export code and printed with its reference")]
    public void Lut()
    {
        ExportUndertakingRule lut = Agency.ExportUndertaking!;

        Assert.Equal("GST RFD-11", lut.Form);
        Assert.Equal("export", lut.CodeId);
        Assert.Equal("LUT ARN: AD270326001234X", SalesTaxRegistrations.Formatted(new NumberFormatRule { Format = lut.NumberFormat }, "AD270326001234X"));
    }

    [Theory(DisplayName = "GSTIN: two digits of the State, the PAN, an entity digit, Z and a check character, warned only when the shape is wrong")]
    [InlineData("27AKXPD4821M1Z6", false)]
    [InlineData("27bklps3344e1z8", false)]
    [InlineData("27 AKXPD 4821M1Z6", false)]
    [InlineData("27AKXPD4821M1Y6", true)]
    [InlineData("AKXPD4821M", true)]
    [InlineData("2AKXPD4821M1Z6", true)]
    public void GstinPattern(string number, bool looksWrong)
    {
        Assert.Equal(looksWrong, SalesTaxRegistrations.NumberLooksWrong(Agency, number));
    }

    private static ReturnRule Return(string id, SalesTaxFrequency? frequency = null) =>
        Agency.Returns!.First(r => r.Id == id && (frequency == null || r.Frequencies == null || r.Frequencies.Contains(frequency.Value)));

    [Theory(DisplayName = "N 4/2018, 76/2018 and 19, 20/2021-CT: GSTR-1 and GSTR-3B cost ₹50 a day (₹20 nil), up to ₹500 nil, ₹2,000, ₹5,000 or ₹10,000 by turnover")]
    [InlineData("gstr-1", 5, false, 2_40_00_000, 250)]
    [InlineData("gstr-3b", 5, false, 2_40_00_000, 250)]
    [InlineData("gstr-3b", 5, true, 2_40_00_000, 100)]
    [InlineData("gstr-3b", 40, true, 2_40_00_000, 500)]
    [InlineData("gstr-3b", 60, false, 1_00_00_000, 2_000)]
    [InlineData("gstr-3b", 400, false, 2_40_00_000, 5_000)]
    [InlineData("gstr-3b", 400, false, 6_00_00_000, 10_000)]
    [InlineData("gstr-1", 0, false, 2_40_00_000, null)]
    public void LateFee_MonthlyReturns(string id, int daysLate, bool nil, int turnover, int? fee)
    {
        Assert.Equal((decimal?)fee, Return(id, SalesTaxFrequency.Monthly).LateFeeFor(daysLate, nil, (decimal)turnover));
    }

    [Theory(DisplayName = "N 73/2017 and 21/2021-CT: GSTR-4 costs ₹50 a day (₹20 nil), up to ₹500 nil or ₹2,000")]
    [InlineData(10, false, 500)]
    [InlineData(100, false, 2_000)]
    [InlineData(100, true, 500)]
    public void LateFee_Gstr4(int daysLate, bool nil, double fee)
    {
        Assert.Equal((decimal)fee, Agency.Returns!.Last(r => r.Id == "gstr-4").LateFeeFor(daysLate, nil, 50_60_000m));
    }

    [Theory(DisplayName = "N 07/2023-CT: GSTR-9 costs ₹50 a day up to ₹5 crore, ₹100 to ₹20 crore, ₹200 above, capped at 0.04% or 0.5% of turnover")]
    [InlineData(10, 2_40_00_000, 500)]
    [InlineData(400, 2_40_00_000, 9_600)]
    [InlineData(10, 10_00_00_000, 1_000)]
    [InlineData(10, 30_00_00_000, 2_000)]
    public void LateFee_Gstr9(int daysLate, double turnover, double fee)
    {
        Assert.Equal((decimal)fee, Return("gstr-9").LateFeeFor(daysLate, nil: false, (decimal)turnover));
    }

    [Fact(DisplayName = "GSTN FAQs: IFF, CMP-08 and PMT-06 have no late fee; GSTR-3B, CMP-08 and PMT-06 carry 18% interest (N 13/2017-CT)")]
    public void NoLateFee_AndInterest()
    {
        Assert.Null(Return("iff").LateFee);
        Assert.Null(Return("cmp-08").LateFee);
        Assert.Null(Return("pmt-06").LateFee);
        Assert.Equal(18m, Return("gstr-3b", SalesTaxFrequency.Monthly).InterestPercent);
        Assert.Equal(18m, Return("gstr-3b", SalesTaxFrequency.Quarterly).InterestPercent);
        Assert.Equal(18m, Return("cmp-08").InterestPercent);
        Assert.Equal(18m, Return("pmt-06").InterestPercent);
        Assert.Null(Return("gstr-1").InterestPercent);
    }
}
