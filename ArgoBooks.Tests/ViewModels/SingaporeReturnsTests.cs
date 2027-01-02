using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Singapore's GST F5 and GST F7 on the Sales Tax page, worked on the design's café: the July to September return filed in October,
/// a S$38,500 fit-out bill for September entered in December, and October to December still to file.
/// </summary>
public class SingaporeReturnsTests : ModalViewModelTestBase, IDisposable
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("SG");
    private static readonly DateTime Today = new(2027, 1, 5);
    private static readonly DateTime Q3 = new(2026, 7, 1);
    private static readonly DateTime Q4 = new(2026, 10, 1);

    private readonly Func<SalesTaxRulesUpdateService> _priorUpdater = SalesTaxRulesUpdateService.Updater;
    private readonly bool _ready = SgPhRelease.Ready;

    public SingaporeReturnsTests()
    {
        SalesTaxRulesUpdateService.Updater = () => new SalesTaxRulesUpdateService(Rules, new NoServer());
        SgPhRelease.Ready = true;
    }

    void IDisposable.Dispose()
    {
        SgPhRelease.Ready = _ready;
        SalesTaxRulesUpdateService.Updater = _priorUpdater;
        Dispose();
    }

    [Fact]
    public void TheCardAndTheGstF5_OweTheSameForTheQuarterStillToFile()
    {
        Cafe(lateBill: 38500.00m);
        var page = Page();

        var q4 = Row(page, Q4);
        SalesTaxForm f5 = SalesTaxForms.For(Company, Registration, q4.Period, Rules)!;
        Assert.Equal(9941.61m, f5.Result);
        Assert.Equal(9941.61m, f5.Sections.SelectMany(l => l.Lines).Single(l => l.Number == "8").Amount);
        Assert.Equal(9941.61m, q4.Amounts.Owed);
        Assert.Contains("9,941.61", page.OwedNow);
        Assert.Equal("1 period to file, and a GST F7", page.OwedNowDetail);

        var q3 = Row(page, Q3);
        Assert.True(q3.NeedsF7);
        Assert.Equal(-3465.00m, q3.ChangedBy);
        Assert.Equal(SingaporeF7Reason.NetOverLimit, q3.Singapore!.Correction.Reason);
        Assert.Contains("GST F7", q3.ChangedHint);

        DueDateItem due = Assert.Single(new SgGstDueDates(Rules).DueDates(new DueDateQuery(Company, Today, Today.AddMonths(2))),
            d => d.DoneOn == null);
        Assert.Equal(9941.61m, due.Amount);
        page.Cleanup();
    }

    [Fact]
    public void TheGstF7_HoldsTheCorrectedQuarter_AndRecordingItClearsTheChange()
    {
        Cafe(lateBill: 38500.00m);
        SalesTaxFiling filed = Company.SalesTaxFilings.Single();
        var modals = new SalesTaxModalsViewModel(Rules);
        var period = new SalesTaxPeriods.Period(filed.PeriodStart, filed.PeriodEnd, filed.DueDate);

        modals.FormModal.Open(Company, Registration, period, null, filed);
        Assert.True(modals.FormModal.IsCorrection);
        Assert.StartsWith("GST F7", modals.FormModal.Title);
        Assert.Equal(filed.Amount - 3465.00m, SingaporeReturns.Plan(Company, Registration, Rules).For(filed)!.Now.Result);
        Assert.Contains("Filed as", modals.FormModal.Sections.SelectMany(s => s.Lines).Single(l => l.Number == "7").FiledText);

        modals.FormModal.RecordCorrectionCommand.Execute(null);
        Assert.Equal(DateTime.Today, filed.CorrectedOn);
        Assert.Equal(filed.Amount - 3465.00m, filed.CorrectedOwed);
        Assert.False(modals.FormModal.IsCorrection);

        var page = Page();
        Assert.False(Row(page, Q3).HasChanged);
        Assert.Equal("1 period to file", page.OwedNowDetail);
        Assert.Contains("9,941.61", page.OwedNow);
        page.Cleanup();

        Undo();
        Assert.Null(filed.CorrectedOn);
        Assert.Null(filed.CorrectedBoxes);
        Redo();
        Assert.NotNull(filed.CorrectedBoxes);
    }

    [Fact]
    public void ASmallError_GoesInTheNextGstF5_AndFilingItPutsThePeriodRight()
    {
        Cafe(lateBill: 5000.00m);
        var page = Page();

        var q3 = Row(page, Q3);
        Assert.True(q3.IsCarried);
        Assert.False(q3.NeedsF7);
        Assert.Equal(-450.00m, q3.ChangedBy);
        Assert.Contains("October to December 2026", q3.ChangedHint);

        var q4 = Row(page, Q4);
        Assert.Equal(9941.61m - 450.00m, q4.Amounts.Owed);
        Assert.Contains("9,491.61", page.OwedNow);
        Assert.Equal("1 period to file", page.OwedNowDetail);
        SalesTaxForm f5 = SalesTaxForms.For(Company, Registration, q4.Period, Rules)!;
        Assert.Equal(q4.Amounts.Owed, f5.Result);
        Assert.Contains(f5.Sections.SelectMany(s => s.Lines).Single(l => l.Number == "7").Sources, s => s.Kind == SalesTaxFormSourceKind.Correction && s.Amount == 450.00m);

        var modals = new SalesTaxModalsViewModel(Rules);
        modals.OpenFileModal(q4);
        Assert.Contains(modals.Lines, l => l.Label.Contains("July to September 2026") && l.Amount.Contains("450.00"));
        modals.PaidOn = new DateTimeOffset(Today);
        modals.ConfirmFileCommand.Execute(null);
        page.Cleanup();

        SalesTaxFiling q4Filing = Company.SalesTaxFilings.Single(f => f.PeriodStart == Q4);
        Assert.Equal(9491.61m, q4Filing.Amount);
        FiledCorrection carried = Assert.Single(q4Filing.Corrections!);
        Assert.Equal(-450.00m, carried.Net);
        Assert.Equal(450.00m, carried.Boxes["7"]);
        Assert.Equal(5000m, carried.Boxes["5"]);

        var after = Page();
        Assert.False(Row(after, Q3).HasChanged);
        Assert.False(Row(after, Q4).HasChanged);
        after.Cleanup();
    }

    [Fact]
    public void ALateSaleABadDebtAndAReverseCharge_GoInTheNextGstF5_InEveryBoxTheyMoved()
    {
        Cafe(lateBill: 100.00m);
        var q4 = new SalesTaxPeriods.Period(Q4, Q4.AddMonths(3).AddDays(-1), Q4.AddMonths(4).AddDays(-1));
        Dictionary<string, SalesTaxFormLine> Lines() => SalesTaxForms.For(Company, Registration, q4, Rules)!.Sections.SelectMany(s => s.Lines).ToDictionary(l => l.Number);
        decimal Result() => SalesTaxForms.For(Company, Registration, q4, Rules)!.Result;
        decimal Net() => SingaporeReturns.Plan(Company, Registration, Rules).For(Company.SalesTaxFilings.Single())!.Correction.NetError;
        var before = Lines();
        var (resultBefore, netBefore) = (Result(), Net());

        Sale("SG:gst", 500.00m, new DateTime(2026, 9, 25), includesTax: false);
        Sale("SG:gst", 300.00m, new DateTime(2026, 9, 10), includesTax: false);
        Revenue unpaid = Company.Revenues[^1];
        unpaid.CustomerId = "CUS-1";
        unpaid.InvoiceId = "INV-9";
        unpaid.PaymentStatus = RevenuePaymentStatus.Unpaid;
        var invoice = new Invoice
        {
            Id = "INV-9", InvoiceNumber = "INV-9", CustomerId = "CUS-1", IssueDate = unpaid.Date, DueDate = unpaid.Date.AddDays(14), OriginalCurrency = "SGD",
            Total = unpaid.Total, TotalUSD = unpaid.TotalUSD, TaxAmount = unpaid.TaxAmount, Balance = unpaid.Total, BalanceUSD = unpaid.TotalUSD, Status = InvoiceStatus.Sent
        };
        Company.Invoices.Add(invoice);
        Payment writeOff = BadDebts.Create(Company, invoice, new DateTime(2026, 9, 28));
        writeOff.AmountUSD = writeOff.Amount * 0.74m;
        Company.Payments.Add(writeOff);
        Purchase("SG:reverse-charge", 400.00m, new DateTime(2026, 9, 15), enteredOn: new DateTime(2026, 12, 8));

        SingaporeFiledCheck check = SingaporeReturns.Plan(Company, Registration, Rules).For(Company.SalesTaxFilings.Single())!;
        Assert.False(check.Correction.NeedsF7);
        Assert.Equal((800m, 27.00m, 400m), (check.Correction.BoxChanges["11"], check.Correction.BoxChanges["10b"], check.Correction.BoxChanges["12"]));

        var after = Lines();
        Assert.Equal(1200m, after["1"].Amount - before["1"].Amount);
        Assert.Equal(400m, after["5"].Amount - before["5"].Amount);
        Assert.Equal(800m, after["11"].Amount - before["11"].Amount);
        Assert.Equal((27.00m, SalesTaxForms.SingaporeYes), (after["10b"].Amount, after["10b"].Answer));
        Assert.Equal((400m, SalesTaxForms.SingaporeYes), (after["12"].Amount, after["12"].Answer));
        Assert.Equal(Net() - netBefore, Result() - resultBefore);
    }

    [Fact]
    public void AnErrorInTheOtherBoxesOverFivePercentOfBox4_NeedsAGstF7()
    {
        Cafe(lateBill: 12000.00m);
        SalesTaxFiling filed = Company.SalesTaxFilings.Single();
        Assert.True(12000m > filed.Boxes!["4"] * SalesTaxForms.SingaporeOtherBoxShare);

        SingaporeFiledCheck check = SingaporeReturns.Plan(Company, Registration, Rules).For(filed)!;
        Assert.Equal(-1080.00m, check.Correction.NetError);
        Assert.Equal(SingaporeF7Reason.OtherBoxesOverShare, check.Correction.Reason);
        Assert.Empty(SingaporeReturns.Plan(Company, Registration, Rules).CarriedInto(new SalesTaxPeriods.Period(Q4, Q4.AddMonths(3).AddDays(-1), null)));
    }

    [Fact]
    public void ErrorsThatTogetherPassS3000_EachNeedAGstF7()
    {
        Company.Settings.Company.Country = "Singapore";
        Company.Settings.Localization.Currency = "SGD";
        Company.Settings.Company.SalesTaxRegistrations = [Sg()];
        var q2 = new DateTime(2026, 4, 1);
        foreach (DateTime start in new[] { q2, Q3 })
        {
            Sale("SG:gst", 2_000_000m, start.AddDays(10), includesTax: false);
            File(start, start.AddMonths(4).AddDays(1));
        }
        Purchase("SG:gst", 20000m, q2.AddDays(40), enteredOn: new DateTime(2026, 12, 1));
        Purchase("SG:gst", 20000m, Q3.AddDays(40), enteredOn: new DateTime(2026, 12, 1));

        SingaporeReturnPlan plan = SingaporeReturns.Plan(Company, Registration, Rules);
        Assert.All(plan.Filed, c =>
        {
            Assert.Equal(-1800.00m, c.Correction.NetError);
            Assert.Equal(SingaporeF7Reason.PeriodsTogetherOverLimit, c.Correction.Reason);
        });
        Assert.Empty(plan.CarriedInto(new SalesTaxPeriods.Period(Q4, Q4.AddMonths(3).AddDays(-1), null)));
    }

    [Fact]
    public void WithTheSwitchOff_NoneOfSingaporeOrThePhilippinesShows()
    {
        Cafe(lateBill: 38500.00m);
        SgPhRelease.Ready = false;

        Assert.Null(SalesTaxForms.KindFor(Registration));
        Assert.False(SalesTaxFormModalViewModel.HasForm(Registration));
        Assert.Empty(new SgGstDueDates(Rules).DueDates(new DueDateQuery(Company, Today, Today.AddMonths(2))));
        Assert.Null(EInvoiceCountries.FromName("Singapore"));
        Assert.DoesNotContain("0195", EInvoiceCodeLists.AddressSchemes);

        // The page counts as it did before: the fit-out goes into the next return's figure.
        var page = Page();
        Assert.Contains("6,476.61", page.OwedNow);
        Assert.Null(Row(page, Q3).Singapore);
        Assert.Equal(string.Empty, page.BirBanner);
        page.Cleanup();

        Company.Settings.Company.Country = "Philippines";
        Assert.False(BirPack.IsOn(Company));
        Assert.False(BirSignIn.IsRequired(Company));
        Assert.Empty(new PhBirDueDates().KindsFor(Company));
    }

    #region The café's books

    private TaxRegistration Registration => Company.Settings.Company.SalesTaxRegistrations.Single(r => r.IsHome);

    private static TaxRegistration Sg() => new()
    {
        Id = "REG-SG", Country = "SG", AgencyId = "sg-iras", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, FilingMethodId = "regular",
        Number = "202415877K"
    };

    private SalesTaxPageViewModel Page() => new(Rules, () => Today);

    private static SalesTaxPeriodRow Row(SalesTaxPageViewModel page, DateTime start) => page.Periods.Single(p => p.Period.Start == start);

    /// <summary>The design's café with a bill for September entered after its return was filed.</summary>
    private void Cafe(decimal lateBill)
    {
        var company = Company.Settings.Company;
        company.Name = "Moh Guan Coffee Pte. Ltd.";
        company.BusinessType = CompanyInfo.Corporation;
        company.Country = "Singapore";
        company.SalesTaxRegistrations = [Sg()];
        Company.Settings.Localization.Currency = "SGD";

        Quarter(Q3, lateFitOut: true);
        File(Q3, new DateTime(2026, 10, 27, 15, 20, 0));
        Purchase("SG:gst", lateBill, new DateTime(2026, 9, 18), enteredOn: new DateTime(2026, 12, 6));
        Quarter(Q4, lateFitOut: false);
    }

    private void Quarter(DateTime start, bool lateFitOut)
    {
        var end = start.AddMonths(3).AddDays(-1);
        for (var day = start; day <= end; day = day.AddDays(1))
        {
            var basic = day.DayOfWeek switch { DayOfWeek.Saturday => 2380m, DayOfWeek.Sunday => 2120m, _ => 1650m };
            Sale("SG:gst", basic + day.Day * 37 % 11 * 23.40m + (day.Month % 3) * 41.10m, day, includesTax: true);
        }

        var m1 = start;
        var m2 = start.AddMonths(1);
        var m3 = start.AddMonths(2);
        Sale("SG:gst", 30 * 18.00m + 650.00m, m1.AddDays(11), includesTax: false);
        Sale("SG:gst", 860.00m, m1.AddDays(23), includesTax: false);
        Sale("SG:gst", 45 * 24.00m, m2.AddDays(6), includesTax: false);
        Sale("SG:gst", 860.00m, m2.AddDays(20), includesTax: false);
        Sale("SG:gst", lateFitOut ? 60 * 26.00m + 1100.00m : 80 * 28.00m + 1100.00m, m3.AddDays(4), includesTax: false);
        Sale("SG:gst", 860.00m, m3.AddDays(18), includesTax: false);
        Sale("SG:export", lateFitOut ? 1800.00m : 2400.00m, m2.AddDays(13), includesTax: false);
        Sale("SG:exempt-financial", lateFitOut ? 36.85m : 41.20m, end, includesTax: false);

        decimal[] beans = lateFitOut ? [5980m, 6120m, 6310m] : [6240m, 6480m, 7120m];
        decimal[] dairy = lateFitOut ? [2690m, 2720m, 2780m] : [2760m, 2840m, 3150m];
        decimal[] power = lateFitOut ? [1188.40m, 1203.90m, 1161.20m] : [1146.30m, 1098.70m, 1212.40m];
        decimal[] kueh = lateFitOut ? [1180m, 1220m, 1260m] : [1240m, 1310m, 1480m];
        for (var i = 0; i < 3; i++)
        {
            var month = start.AddMonths(i);
            Purchase("SG:gst", beans[i], month.AddDays(4));
            Purchase("SG:gst", dairy[i], month.AddDays(9));
            Purchase("SG:gst", 9500.00m, month);
            Purchase("SG:gst", power[i], month.AddDays(14));
            Purchase("SG:none", kueh[i], month.AddDays(20));
            Purchase("SG:motor-car-gst", 1420.00m, month.AddDays(1));
        }

        if (!lateFitOut)
            Purchase("SG:gst", 4300.00m, new DateTime(2026, 11, 12));
    }

    private void File(DateTime start, DateTime filedAt)
    {
        var period = new SalesTaxPeriods.Period(start, start.AddMonths(3).AddDays(-1), start.AddMonths(4).AddDays(-1));
        SalesTaxFiling filing = SalesTaxReturns.NewFiling(Company, Registration, period, Rules);
        filing.Id = "FIL-SG-" + start.ToString("yyyyMM");
        filing.CreatedAt = filedAt.ToUniversalTime();
        filing.PaidDate = filedAt.Date;
        Company.SalesTaxFilings.Add(filing);
    }

    private void Sale(string codeId, decimal amount, DateTime date, bool includesTax)
    {
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(Company, Rules).Resolve(codeId, date)!, amount, includesTax);
        var tax = TaxPartMath.Tax(parts);
        var total = includesTax ? amount : amount + tax;
        var sale = new Revenue
        {
            Id = "REV-" + (Company.Revenues.Count + 1), Date = date, OriginalCurrency = "SGD", Quantity = 1, UnitPrice = total - tax, Amount = total - tax,
            Subtotal = total - tax, Total = total, TaxAmount = tax, TaxCodeId = codeId, TaxParts = parts, PaymentStatus = RevenuePaymentStatus.Paid,
            CreatedAt = date.AddHours(20).ToUniversalTime()
        };
        UsdConversion.SetAmounts(sale, 0.74m);
        Company.Revenues.Add(sale);
    }

    private void Purchase(string codeId, decimal amount, DateTime date, DateTime? enteredOn = null)
    {
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(Company, Rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        var purchase = new Expense
        {
            Id = "EXP-" + (Company.Expenses.Count + 1), Date = date, OriginalCurrency = "SGD", Quantity = 1, UnitPrice = amount, Amount = amount,
            Total = amount + tax, TaxAmount = tax, TaxCodeId = codeId, TaxParts = parts,
            LineItems = [new LineItem { Description = "Bill", Quantity = 1, UnitPrice = amount, TaxCodeId = codeId }],
            CreatedAt = (enteredOn ?? date.AddDays(2)).AddHours(10).ToUniversalTime()
        };
        UsdConversion.SetAmounts(purchase, 0.74m);
        Company.Expenses.Add(purchase);
    }

    #endregion

    private sealed class NoServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
