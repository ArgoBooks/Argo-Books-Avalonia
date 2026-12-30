using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>TDS on supplier bills under section 393(1) of the Income-tax Act 2025, on the sample shop, which deducts TDS since last year's turnover was ₹2.4 crore.</summary>
public class SupplierTdsTests
{
    private const string Ganesh = "SUP-006";
    private const string GaneshPan = "AWZPS7711K";
    private int _next;

    private static CompanyData Deshmukh(decimal turnover = 2_40_00_000m, string businessType = CompanyInfo.SoleProprietorship)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.ProvinceState = "MH";
        data.Settings.Company.BusinessType = businessType;
        data.Settings.Company.India = new CompanyIndia { Pan = "AKXPD4821M", Tan = "PNED12345F", TurnoverLastYear = turnover };
        return data;
    }

    private static Supplier AddSupplier(CompanyData data, string id, TdsPayment payment, string? pan, LowerTdsCertificate? certificate = null, bool deduct = true)
    {
        var supplier = new Supplier
        {
            Id = id,
            Name = id,
            India = new SupplierIndia { Pan = pan, DeductTds = deduct, TdsPayment = payment, LowerRate = certificate }
        };
        data.Suppliers.Add(supplier);
        data.InvalidateLookupCaches();
        return supplier;
    }

    /// <summary>Enters a bill the way the expense window saves one: its TDS is worked out from the books so far, then it joins them.</summary>
    private Expense Enter(CompanyData data, string supplierId, DateTime date, decimal beforeGst, decimal gst = 0m, string currency = "INR")
    {
        _next++;
        var expense = new Expense
        {
            Id = $"PUR-{_next:000}",
            Date = date,
            SupplierId = supplierId,
            Amount = beforeGst,
            TaxAmount = gst,
            Total = beforeGst + gst,
            OriginalCurrency = currency,
            CreatedAt = date.AddHours(_next)
        };
        expense.Tds = SupplierTds.DeductionFor(data, expense);
        data.Expenses.Add(expense);
        return expense;
    }

    private (CompanyData Data, Expense October, Expense November) GaneshToNovember()
    {
        var data = Deshmukh();
        AddSupplier(data, Ganesh, TdsPayment.ContractWork, GaneshPan);
        var october = Enter(data, Ganesh, new DateTime(2026, 10, 18), 45_000m);
        var november = Enter(data, Ganesh, new DateTime(2026, 11, 25), 25_000m);
        return (data, october, november);
    }

    [Fact(DisplayName = "Section 3: the 18 October contract bill of ₹45,000 is over ₹30,000 on its own, so ₹450 (1% to an individual) is taken")]
    public void Ganesh_October()
    {
        var (data, october, _) = GaneshToNovember();

        var working = SupplierTds.ForExpense(data, october)!;
        Assert.Equal(SupplierTdsState.TakesTds, working.State);
        Assert.Equal(450m, october.Tds!.Total);
        Assert.Equal(450m, october.Tds.OnThisBill);
        Assert.Equal("1023", october.Tds.SectionCode);
        Assert.Equal(1m, Assert.Single(october.Tds.Rows).Rate);
        Assert.Equal(new DateTime(2026, 11, 7), working.DepositDue);
    }

    [Fact(DisplayName = "Section 3: the 25 November bill of ₹25,000 takes no TDS, since the year is at ₹70,000 of ₹1,00,000")]
    public void Ganesh_November()
    {
        var (data, _, november) = GaneshToNovember();

        var working = SupplierTds.ForExpense(data, november)!;
        Assert.Equal(SupplierTdsState.UnderLimits, working.State);
        Assert.Equal(70_000m, working.PeriodTotal);
        Assert.False(working.OverBillLimit);
        Assert.Equal(0m, working.ToTake);
        Assert.NotNull(november.Tds);
        Assert.Empty(november.Tds!.Rows);
        Assert.False(november.Tds.TookTds);
    }

    [Fact(DisplayName = "Section 3: December's ₹38,000 takes the year to ₹1,08,000, so ₹380 on the bill plus ₹250 for November's: ₹630, and the supplier is paid ₹37,370 by 7 January")]
    public void Ganesh_December()
    {
        var (data, _, november) = GaneshToNovember();

        var december = Enter(data, Ganesh, new DateTime(2026, 12, 22), 38_000m);
        var working = SupplierTds.ForExpense(data, december)!;

        Assert.Equal(SupplierTdsState.TakesTds, working.State);
        Assert.Equal(1_08_000m, working.PeriodTotal);
        Assert.True(working.OverBillLimit);
        Assert.True(working.OverPeriodLimit);
        Assert.Equal(380m, working.OnThisBill);
        Assert.Equal(250m, working.OnEarlierBills);
        Assert.Equal(630m, working.ToTake);
        Assert.Equal(37_370m, working.PayTheSupplier);
        Assert.Equal(new DateTime(2027, 1, 7), working.DepositDue);

        var caughtUp = Assert.Single(december.Tds!.Rows, r => r.EarlierBillId != null);
        Assert.Equal(november.Id, caughtUp.EarlierBillId);
        Assert.Equal(new DateTime(2026, 11, 25), caughtUp.EarlierBillDate);
        Assert.Equal(25_000m, caughtUp.Base);
        Assert.Equal(250m, caughtUp.Tds);
        Assert.Equal(630m, december.Tds.Total);
        Assert.Equal(37_370m, SupplierTds.PaidToSupplier(december));
    }

    [Fact(DisplayName = "Working December's bill out again, as editing it does, gives the same ₹630: its own catch-up doesn't block it")]
    public void Ganesh_December_Again()
    {
        var (data, _, _) = GaneshToNovember();
        var december = Enter(data, Ganesh, new DateTime(2026, 12, 22), 38_000m);

        Assert.Equal(630m, SupplierTds.ForExpense(data, december)!.ToTake);
    }

    [Fact(DisplayName = "A bill after the catch-up takes 1% on itself only: October was taxed and November caught up already")]
    public void Ganesh_January()
    {
        var (data, _, _) = GaneshToNovember();
        Enter(data, Ganesh, new DateTime(2026, 12, 22), 38_000m);

        var january = Enter(data, Ganesh, new DateTime(2027, 1, 12), 10_000m);

        Assert.Equal(100m, january.Tds!.Total);
        Assert.Equal(0m, january.Tds.OnEarlierBills);
    }

    [Fact(DisplayName = "The yearly limit starts again on 1 April")]
    public void NewFinancialYear()
    {
        var (data, _, _) = GaneshToNovember();
        Enter(data, Ganesh, new DateTime(2026, 12, 22), 38_000m);

        var april = Enter(data, Ganesh, new DateTime(2027, 4, 5), 20_000m);
        var working = SupplierTds.ForExpense(data, april)!;

        Assert.Equal(SupplierTdsState.UnderLimits, working.State);
        Assert.Equal(20_000m, working.PeriodTotal);
    }

    [Fact(DisplayName = "TDS is on the amount before GST, and the supplier is paid the bill with GST less the TDS")]
    public void BeforeGst()
    {
        var data = Deshmukh();
        AddSupplier(data, "SUP-010", TdsPayment.ContractWork, "AAEFP7743N");

        var bill = Enter(data, "SUP-010", new DateTime(2026, 9, 3), 40_000m, gst: 7_200m);
        var working = SupplierTds.ForExpense(data, bill)!;

        Assert.Equal(40_000m, working.Base);
        Assert.Equal(800m, working.ToTake);
        Assert.Equal("1024", working.SectionCode);
        Assert.Equal(46_400m, working.PayTheSupplier);
    }

    [Fact(DisplayName = "Section 3: Joshi & Associates' ₹40,000 of fees is under ₹50,000; the next bill passes it and catches the earlier fees up at 10%")]
    public void ProfessionalFees()
    {
        var data = Deshmukh();
        AddSupplier(data, "SUP-009", TdsPayment.ProfessionalFees, "AAFFJ6610B");
        var june = Enter(data, "SUP-009", new DateTime(2026, 6, 30), 40_000m);
        Assert.Empty(june.Tds!.Rows);
        Assert.Equal(40_000m, SupplierTds.ForExpense(data, june)!.PeriodTotal);

        var march = Enter(data, "SUP-009", new DateTime(2027, 3, 20), 15_000m);
        var working = SupplierTds.ForExpense(data, march)!;

        Assert.Null(working.BillLimit);
        Assert.Equal(1_500m, working.OnThisBill);
        Assert.Equal(4_000m, working.OnEarlierBills);
        Assert.Equal("1027", working.SectionCode);
        Assert.Equal(new DateTime(2027, 4, 30), working.DepositDue);
    }

    [Fact(DisplayName = "A small bill that passes the limit takes at most its own total, and the next bill takes the TDS left on the earlier bill")]
    public void ASmallBillPassingTheLimit_TakesAtMostItsTotal()
    {
        var data = Deshmukh();
        AddSupplier(data, "SUP-009", TdsPayment.ProfessionalFees, "AAFFJ6610B");
        var june = Enter(data, "SUP-009", new DateTime(2026, 6, 30), 49_000m);
        var july = Enter(data, "SUP-009", new DateTime(2026, 7, 10), 2_000m, gst: 360m);
        var working = SupplierTds.ForExpense(data, july)!;

        Assert.Equal(200m, july.Tds!.OnThisBill);
        Assert.Equal(2_160m, july.Tds.OnEarlierBills);
        Assert.Equal(21_600m, july.Tds.Rows.Single(r => r.EarlierBillId == june.Id).Base);
        Assert.Equal(0m, working.PayTheSupplier);
        Assert.Equal(27_400m, working.LeftForNextBill);
        Assert.Equal($"Pay the ₹2,360 to the government by {new DateTime(2026, 8, 7):d MMMM yyyy}. The TDS on the other ₹27,400 of earlier bills comes off this supplier's next bill, as it can't be more than this bill.",
            new ArgoBooks.ViewModels.SupplierTdsCardViewModel { Working = working }.TdsDepositNote);

        var august = Enter(data, "SUP-009", new DateTime(2026, 8, 10), 10_000m, gst: 1_800m);

        Assert.Equal(1_000m, august.Tds!.OnThisBill);
        Assert.Equal(27_400m, august.Tds.Rows.Single(r => r.EarlierBillId == june.Id).Base);
        Assert.Equal(6_100m, data.Expenses.Sum(e => e.Tds?.Total ?? 0m));
    }

    [Theory(DisplayName = "Technical services take 2% over ₹50,000 a year, commission 2% over ₹20,000")]
    [InlineData(TdsPayment.TechnicalServices, 50_000, 0, "1026")]
    [InlineData(TdsPayment.TechnicalServices, 50_001, 1_000, "1026")]
    [InlineData(TdsPayment.Commission, 20_000, 0, "1006")]
    [InlineData(TdsPayment.Commission, 20_500, 410, "1006")]
    public void YearlyLimits(TdsPayment payment, decimal amount, decimal tds, string code)
    {
        var data = Deshmukh();
        AddSupplier(data, "SUP-020", payment, "AAKFS2210G");

        var bill = Enter(data, "SUP-020", new DateTime(2026, 8, 1), amount);

        Assert.Equal(tds, bill.Tds!.Total);
        Assert.Equal(code, bill.Tds.SectionCode);
    }

    [Fact(DisplayName = "Section 3: the landlord's ₹45,000 a month stays under the ₹50,000 monthly limit however many months there are")]
    public void Rent_UnderTheMonthlyLimit()
    {
        var data = Deshmukh();
        AddSupplier(data, "SUP-007", TdsPayment.RentOfProperty, "ALQPB3306H");

        for (var month = 4; month <= 12; month++)
            Enter(data, "SUP-007", new DateTime(2026, month, 1), 45_000m);

        var december = data.Expenses[^1];
        var working = SupplierTds.ForExpense(data, december)!;
        Assert.True(working.IsMonthly);
        Assert.Equal(45_000m, working.PeriodTotal);
        Assert.Equal(SupplierTdsState.UnderLimits, working.State);
        Assert.Equal(0m, data.Expenses.Sum(e => e.Tds?.Total ?? 0m));
    }

    [Fact(DisplayName = "Rent over ₹50,000 in a month takes 10% on the whole month, catching up an earlier bill in the same month")]
    public void Rent_OverTheMonthlyLimit()
    {
        var data = Deshmukh();
        AddSupplier(data, "SUP-030", TdsPayment.RentOfProperty, "ALQPB3306H");
        Enter(data, "SUP-030", new DateTime(2026, 10, 30), 45_000m);
        var first = Enter(data, "SUP-030", new DateTime(2026, 11, 1), 30_000m);

        var second = Enter(data, "SUP-030", new DateTime(2026, 11, 15), 25_000m);

        Assert.Empty(first.Tds!.Rows);
        Assert.Equal(2_500m, second.Tds!.OnThisBill);
        Assert.Equal(3_000m, second.Tds.OnEarlierBills);
        Assert.Equal("1009", second.Tds.SectionCode);
    }

    [Fact(DisplayName = "Machinery rent takes 2%")]
    public void Rent_Machinery()
    {
        var data = Deshmukh();
        AddSupplier(data, "SUP-031", TdsPayment.RentOfMachinery, "AAKFS2210G");

        var bill = Enter(data, "SUP-031", new DateTime(2026, 11, 1), 60_000m);

        Assert.Equal(1_200m, bill.Tds!.Total);
        Assert.Equal("1008", bill.Tds.SectionCode);
    }

    [Fact(DisplayName = "Without a PAN, contract work takes 20% and is reported as paid to a firm")]
    public void NoPan()
    {
        var data = Deshmukh();
        AddSupplier(data, "SUP-040", TdsPayment.ContractWork, null);

        var bill = Enter(data, "SUP-040", new DateTime(2026, 9, 1), 40_000m);
        var working = SupplierTds.ForExpense(data, bill)!;

        Assert.True(working.NoPan);
        Assert.Equal(20m, working.Rate);
        Assert.Equal(8_000m, bill.Tds!.Total);
        Assert.True(bill.Tds.NoPan);
        Assert.Equal("1024", bill.Tds.SectionCode);
    }

    [Fact(DisplayName = "A buyer over ₹10 crore takes 0.1% on goods only above ₹50 lakh a year with the supplier, 5% without a PAN")]
    public void Goods()
    {
        var data = Deshmukh(turnover: 12_00_00_000m);
        AddSupplier(data, "SUP-050", TdsPayment.BuyingGoods, "AAGFG1180Q");
        AddSupplier(data, "SUP-051", TdsPayment.BuyingGoods, null);

        var under = Enter(data, "SUP-050", new DateTime(2026, 5, 1), 45_00_000m);
        var crossing = Enter(data, "SUP-050", new DateTime(2026, 6, 1), 10_00_000m);
        var after = Enter(data, "SUP-050", new DateTime(2026, 7, 1), 2_00_000m);
        var noPan = Enter(data, "SUP-051", new DateTime(2026, 7, 1), 60_00_000m);

        Assert.Empty(under.Tds!.Rows);
        Assert.Equal(500m, crossing.Tds!.Total);
        Assert.Equal(5_00_000m, SupplierTds.ForExpense(data, crossing)!.TaxedOnThisBill);
        Assert.Equal(0m, crossing.Tds.OnEarlierBills);
        Assert.Equal(200m, after.Tds!.Total);
        Assert.Equal("1031", after.Tds.SectionCode);
        Assert.Equal(50_000m, noPan.Tds!.Total);
    }

    [Fact(DisplayName = "A business not over ₹10 crore isn't a buyer that deducts TDS on goods, and keeps no TDS on the bill")]
    public void Goods_NotABuyer()
    {
        var data = Deshmukh();
        AddSupplier(data, "SUP-052", TdsPayment.BuyingGoods, "AAGFG1180Q");

        var bill = Enter(data, "SUP-052", new DateTime(2026, 7, 1), 60_00_000m);

        Assert.Equal(SupplierTdsState.NotAGoodsBuyer, SupplierTds.ForExpense(data, bill)!.State);
        Assert.Null(bill.Tds);
    }

    [Fact(DisplayName = "A sole proprietor under ₹1 crore last year takes no TDS on a ₹45,000 contract bill, and a supplier with TDS off has none")]
    public void NotDeducting()
    {
        var small = Deshmukh(turnover: 80_00_000m);
        AddSupplier(small, Ganesh, TdsPayment.ContractWork, GaneshPan);
        var data = Deshmukh();
        AddSupplier(data, "SUP-060", TdsPayment.ContractWork, GaneshPan, deduct: false);

        Assert.Equal(0m, Enter(small, Ganesh, new DateTime(2026, 10, 18), 45_000m).Tds!.Total);
        Assert.Null(Enter(data, "SUP-060", new DateTime(2026, 10, 18), 45_000m).Tds);
    }

    [Fact(DisplayName = "A firm deducts TDS whatever its turnover")]
    public void Firm()
    {
        var data = Deshmukh(turnover: 10_00_000m, businessType: CompanyInfo.Partnership);
        AddSupplier(data, Ganesh, TdsPayment.ContractWork, GaneshPan);

        Assert.Equal(450m, Enter(data, Ganesh, new DateTime(2026, 10, 18), 45_000m).Tds!.Total);
    }

    [Fact(DisplayName = "A bill in another currency, or for a company outside India, gets no TDS working")]
    public void OtherCurrencyOrCountry()
    {
        var data = Deshmukh();
        AddSupplier(data, Ganesh, TdsPayment.ContractWork, GaneshPan);
        Assert.Null(Enter(data, Ganesh, new DateTime(2026, 10, 18), 45_000m, currency: "USD").Tds);

        data.Settings.Company.Country = "Canada";
        Assert.Null(Enter(data, Ganesh, new DateTime(2026, 10, 19), 45_000m).Tds);
    }

    [Fact(DisplayName = "A lower-rate certificate's rate applies within its dates and up to its amount, and the normal rate after that")]
    public void LowerRateCertificate()
    {
        var data = Deshmukh();
        var certificate = new LowerTdsCertificate
        {
            Number = "PNEC00012345", Rate = 0.5m, ValidFrom = new DateTime(2026, 4, 1), ValidTo = new DateTime(2026, 12, 31), UpTo = 50_000m
        };
        AddSupplier(data, Ganesh, TdsPayment.ContractWork, GaneshPan, certificate);

        var october = Enter(data, Ganesh, new DateTime(2026, 10, 18), 45_000m);
        var november = Enter(data, Ganesh, new DateTime(2026, 11, 10), 38_000m);
        var january = Enter(data, Ganesh, new DateTime(2027, 1, 10), 40_000m);

        var octoberRow = Assert.Single(october.Tds!.Rows);
        Assert.Equal(0.5m, octoberRow.Rate);
        Assert.Equal("PNEC00012345", octoberRow.Certificate);
        Assert.Equal(225m, octoberRow.Tds);
        Assert.Collection(november.Tds!.Rows,
            r => { Assert.Equal(5_000m, r.Base); Assert.Equal(0.5m, r.Rate); Assert.Equal(25m, r.Tds); },
            r => { Assert.Equal(33_000m, r.Base); Assert.Equal(1m, r.Rate); Assert.Equal(330m, r.Tds); Assert.Null(r.Certificate); });
        Assert.Equal(400m, january.Tds!.Total);
    }

    [Fact(DisplayName = "A certificate needs a PAN, so a supplier without one takes 20% anyway")]
    public void LowerRateCertificate_NoPan()
    {
        var data = Deshmukh();
        AddSupplier(data, Ganesh, TdsPayment.ContractWork, null, new LowerTdsCertificate { Number = "PNEC00012345", Rate = 0.5m });

        Assert.Equal(9_000m, Enter(data, Ganesh, new DateTime(2026, 10, 18), 45_000m).Tds!.Total);
    }

    [Theory(DisplayName = "Rule 218: TDS reaches the government by the 7th of the next month, or by 30 April for March")]
    [InlineData(2026, 12, 22, 2027, 1, 7)]
    [InlineData(2026, 10, 18, 2026, 11, 7)]
    [InlineData(2027, 3, 31, 2027, 4, 30)]
    [InlineData(2027, 1, 1, 2027, 2, 7)]
    public void DepositDue(int year, int month, int day, int dueYear, int dueMonth, int dueDay)
    {
        Assert.Equal(new DateTime(dueYear, dueMonth, dueDay), IndiaTds.DepositDue(new DateTime(year, month, day)));
    }

    [Fact(DisplayName = "Section 397(2): without a PAN the rate is the higher of the usual rate and 20%, or 5% on goods")]
    public void NoPanRates()
    {
        Assert.Equal(20m, IndiaTds.NoPanRateFor(TdsPayment.ProfessionalFees));
        Assert.Equal(20m, IndiaTds.NoPanRateFor(TdsPayment.ContractWork));
        Assert.Equal(5m, IndiaTds.NoPanRateFor(TdsPayment.BuyingGoods));
    }

    [Fact(DisplayName = "Raising November's bill to ₹32,000 after December caught it up takes 1% only on the ₹7,000 December didn't cover")]
    public void EditingACaughtUpBill_TakesOnlyTheRest()
    {
        var (data, _, november) = GaneshToNovember();
        Enter(data, Ganesh, new DateTime(2026, 12, 22), 38_000m);

        november.Amount = november.Total = 32_000m;
        november.Tds = SupplierTds.DeductionFor(data, november);

        Assert.Equal(70m, november.Tds!.Total);
        Assert.Equal(7_000m, Assert.Single(november.Tds.Rows).Base);
        Assert.Equal(1_150m, data.Expenses.Sum(e => e.Tds?.Total ?? 0m));
    }

    [Fact(DisplayName = "Editing November's bill without changing its amount takes nothing more, and its working says December took its TDS")]
    public void EditingACaughtUpBill_Unchanged()
    {
        var (data, _, november) = GaneshToNovember();
        Enter(data, Ganesh, new DateTime(2026, 12, 22), 38_000m);

        var working = SupplierTds.ForExpense(data, november)!;
        november.Tds = working.ToDeduction();

        Assert.Equal(SupplierTdsState.TakesTds, working.State);
        Assert.Equal(0m, working.ToTake);
        Assert.Equal(250m, working.TakenOnLaterBills);
        Assert.Equal(new DateTime(2026, 12, 22), working.LaterBillDate);
        Assert.Empty(november.Tds!.Rows);
        Assert.Equal(1_080m, data.Expenses.Sum(e => e.Tds?.Total ?? 0m));
    }

    [Fact(DisplayName = "Raising a caught-up bill while it stays under ₹30,000 still takes 1% on the part December didn't cover, since the year is past ₹1,00,000")]
    public void EditingACaughtUpBill_UnderTheBillLimit()
    {
        var (data, _, november) = GaneshToNovember();
        Enter(data, Ganesh, new DateTime(2026, 12, 22), 38_000m);

        november.Amount = november.Total = 28_000m;
        november.Tds = SupplierTds.DeductionFor(data, november);

        Assert.Equal(30m, november.Tds!.Total);
    }

    [Fact(DisplayName = "Section 393(1) item 6(ii): a proprietor under ₹1 crore who pays one contractor over ₹50 lakh in a year takes 2% on the year's bills, paid with Form 141 within 30 days of the month end")]
    public void SmallPayer_Form141()
    {
        var small = Deshmukh(turnover: 80_00_000m);
        AddSupplier(small, Ganesh, TdsPayment.ContractWork, GaneshPan);

        var june = Enter(small, Ganesh, new DateTime(2026, 6, 10), 30_00_000m);
        var september = Enter(small, Ganesh, new DateTime(2026, 9, 15), 25_00_000m);
        var working = SupplierTds.ForExpense(small, september)!;

        Assert.True(june.Tds!.Form141);
        Assert.Empty(june.Tds.Rows);
        Assert.True(september.Tds!.Form141);
        Assert.Equal(50_000m, september.Tds.OnThisBill);
        Assert.Equal(60_000m, september.Tds.OnEarlierBills);
        Assert.All(september.Tds.Rows, r => Assert.Equal(2m, r.Rate));
        Assert.True(working.Form141);
        Assert.Equal(50_00_000m, working.PeriodLimit);
        Assert.Null(working.BillLimit);
        Assert.Equal(new DateTime(2026, 10, 30), working.DepositDue);
    }

    [Fact(DisplayName = "Item 6(ii) covers contract work, professional fees and commission only; a small payer's technical fees and rent take no TDS here")]
    public void SmallPayer_OtherPayments()
    {
        var small = Deshmukh(turnover: 80_00_000m);
        AddSupplier(small, "SUP-070", TdsPayment.ProfessionalFees, "AAFFJ6610B");
        AddSupplier(small, "SUP-071", TdsPayment.TechnicalServices, "AAFFJ6610B");
        AddSupplier(small, "SUP-072", TdsPayment.RentOfProperty, "ALQPB3306H");

        Assert.True(Enter(small, "SUP-070", new DateTime(2026, 10, 1), 40_000m).Tds!.Form141);
        Assert.Null(Enter(small, "SUP-071", new DateTime(2026, 10, 1), 60_000m).Tds);
        Assert.Null(Enter(small, "SUP-072", new DateTime(2026, 10, 1), 60_000m).Tds);
        Assert.Equal(20m, IndiaTds.NoPanRateFor(TdsPayment.ContractWork, form141: true));
    }

    [Fact(DisplayName = "Renaming a bill that a later bill caught up keeps the catch-up pointing at it")]
    public void RenameKeepsCatchUp()
    {
        var (data, _, november) = GaneshToNovember();
        var december = Enter(data, Ganesh, new DateTime(2026, 12, 22), 38_000m);
        var manager = ArgoBooks.Core.Services.CompanyManager.CreateForTesting(data);

        manager.ChangeExpenseId(november, "BILL-NOV");

        Assert.Equal("BILL-NOV", december.Tds!.Rows.Single(r => r.EarlierBillId != null).EarlierBillId);
        Assert.Equal(630m, SupplierTds.ForExpense(data, december)!.ToTake);
    }
}
