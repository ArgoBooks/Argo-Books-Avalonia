using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>Which dates a filed sales tax return locks, and the fingerprint that shows a locked record changed.</summary>
public class FiledPeriodLockTests
{
    private static SalesTaxFiling Filing(string id, DateTime start, DateTime end, bool unlocked = false) => new()
    {
        Id = id, Frequency = SalesTaxFrequency.Quarterly, PeriodStart = start, PeriodEnd = end,
        DueDate = end.AddDays(30), PaidDate = end.AddDays(10), Currency = "USD", Unlocked = unlocked
    };

    private static SalesTaxFiling Q1(bool unlocked = false) =>
        Filing("STX-001", new DateTime(2026, 1, 1), new DateTime(2026, 3, 31), unlocked);

    private static Revenue Sale(string id, DateTime date, decimal total = 113m) => new()
    {
        Id = id, Date = date, OriginalCurrency = "USD", Amount = total - 13m, TaxAmount = 13m, Total = total,
        TotalUSD = total, LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = total - 13m }]
    };

    private static CompanyData Books()
    {
        var data = new CompanyData();
        data.SalesTaxFilings.Add(Q1());
        data.Revenues.Add(Sale("SAL-1", new DateTime(2026, 2, 10)));
        data.Revenues.Add(Sale("SAL-2", new DateTime(2026, 4, 10)));
        data.Revenues.Add(Sale("SAL-3", new DateTime(2026, 3, 10)));
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", Date = new DateTime(2026, 2, 12), Amount = -10m, IsRefund = true, OriginalCurrency = "USD", AmountUSD = -10m
        });
        return data;
    }

    private static string Print(CompanyData data) => FiledPeriodLock.Fingerprints(data)["STX-001"];

    [Fact]
    public void IsLocked_InsideALockedFiling_True_OutsideOrUnlocked_False()
    {
        var data = new CompanyData();
        data.SalesTaxFilings.Add(Q1());

        Assert.True(FiledPeriodLock.IsLocked(data, new DateTime(2026, 3, 31)));
        Assert.False(FiledPeriodLock.IsLocked(data, new DateTime(2026, 4, 1)));

        data.SalesTaxFilings[0].Unlocked = true;
        Assert.False(FiledPeriodLock.IsLocked(data, new DateTime(2026, 3, 31)));
    }

    [Fact]
    public void OverlappingFilings_LockedIfAnyIsLocked_NamesLatestEnd()
    {
        var data = new CompanyData();
        var february = Filing("STX-002", new DateTime(2026, 2, 1), new DateTime(2026, 2, 28));
        var q1 = Q1(unlocked: true);
        data.SalesTaxFilings.AddRange([february, q1]);

        Assert.True(FiledPeriodLock.IsLocked(data, new DateTime(2026, 2, 15)));
        Assert.Same(february, FiledPeriodLock.LockingFiling(data, new DateTime(2026, 2, 15)));
        Assert.False(FiledPeriodLock.IsLocked(data, new DateTime(2026, 3, 15)));

        q1.Unlocked = false;
        Assert.Same(q1, FiledPeriodLock.LockingFiling(data, new DateTime(2026, 2, 15)));
    }

    [Fact]
    public void Fingerprint_ChangesOnEditDeleteAndAdd()
    {
        var data = Books();
        var before = Print(data);

        data.Revenues[0].Total = 200m;
        var edited = Print(data);
        Assert.NotEqual(before, edited);

        data.Revenues.RemoveAt(0);
        var deleted = Print(data);
        Assert.NotEqual(edited, deleted);

        data.Expenses.Add(new Expense { Id = "PUR-1", Date = new DateTime(2026, 2, 1), Total = 55m, Amount = 50m, TaxAmount = 5m });
        Assert.NotEqual(deleted, Print(data));
    }

    [Fact]
    public void Fingerprint_ChangesWhenARecordMovesIn()
    {
        var data = Books();
        var before = Print(data);

        data.Revenues.Single(r => r.Id == "SAL-2").Date = new DateTime(2026, 3, 30);
        var movedIn = Print(data);
        Assert.NotEqual(before, movedIn);

        data.Revenues.Single(r => r.Id == "SAL-3").Date = new DateTime(2026, 4, 2);
        Assert.NotEqual(movedIn, Print(data));
    }

    [Fact]
    public void Fingerprint_IgnoresConversionFields()
    {
        var data = Books();
        var before = Print(data);

        var sale = data.Revenues[0];
        sale.TotalUSD = 999m;
        sale.IsPendingConversion = true;
        sale.UpdatedAt = DateTime.UtcNow.AddDays(3);
        sale.LineItems[0].CostOfGoodsUSD = 42m;
        sale.LineItems[0].IsCostOfGoodsPending = true;
        data.Payments[0].AmountUSD = -77m;
        data.Payments[0].IsPendingConversion = true;

        Assert.Equal(before, Print(data));
    }

    [Fact]
    public void Fingerprint_IgnoresPaymentStatusBankMatchingAndNotes()
    {
        var data = Books();
        data.Expenses.Add(new Expense { Id = "PUR-1", Date = new DateTime(2026, 2, 1), Total = 55m, Amount = 50m, TaxAmount = 5m });
        var before = Print(data);

        var sale = data.Revenues[0];
        sale.PaymentStatus = RevenuePaymentStatus.Pending;
        sale.BankMatched = true;
        sale.BankMatchedLineId = "LINE-1";
        sale.Notes = "paid in May";
        var purchase = data.Expenses[0];
        purchase.PaidDate = new DateTime(2026, 5, 1);
        purchase.PaidByBankLineId = "LINE-2";
        purchase.Notes = "paid later";
        data.Payments[0].BankMatched = true;
        data.Payments[0].BankMatchedLineId = "LINE-3";
        data.Payments[0].Notes = "matched";

        Assert.Equal(before, Print(data));
    }

    [Fact]
    public void Fingerprint_IgnoresCompanyLocation()
    {
        var data = Books();
        data.Expenses.Add(new Expense { Id = "PUR-1", Date = new DateTime(2026, 2, 1), Total = 113m, Amount = 100m, TaxAmount = 13m });
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "ON";
        var before = Print(data);

        data.Settings.Company.ProvinceState = "BC";

        Assert.Equal(before, Print(data));
    }

    [Fact]
    public void Fingerprint_IgnoresDecimalScale()
    {
        var data = Books();
        var before = Print(data);

        data.Revenues[0].Total = 113.00m;
        data.Revenues[0].TaxAmount = 13.0m;

        Assert.Equal(before, Print(data));
    }

    [Fact]
    public void Fingerprint_IgnoresOrdinaryPaymentsAndUnlockedFilings()
    {
        var data = Books();
        var before = Print(data);

        data.Payments.Add(new Payment { Id = "PAY-2", Date = new DateTime(2026, 2, 1), Amount = 50m });
        Assert.Equal(before, Print(data));

        data.SalesTaxFilings.Add(Filing("STX-009", new DateTime(2025, 1, 1), new DateTime(2025, 3, 31), unlocked: true));
        Assert.False(FiledPeriodLock.Fingerprints(data).ContainsKey("STX-009"));
    }

    [Fact]
    public void IsInvoiceLocked_FollowsItsSale()
    {
        var data = Books();
        var invoice = new Invoice { Id = "INV-1" };
        Assert.False(FiledPeriodLock.IsInvoiceLocked(data, invoice));

        var sale = Sale("SAL-9", new DateTime(2026, 5, 1));
        sale.InvoiceId = "INV-1";
        data.Revenues.Add(sale);
        Assert.False(FiledPeriodLock.IsInvoiceLocked(data, invoice));

        sale.Date = new DateTime(2026, 1, 5);
        Assert.True(FiledPeriodLock.IsInvoiceLocked(data, invoice));
    }

    [Fact]
    public void IsReturnLocked_FollowsAnyLinkedRecord()
    {
        var data = new CompanyData();
        data.SalesTaxFilings.Add(Q1());
        var sale = Sale("SAL-1", new DateTime(2026, 5, 1));
        data.Revenues.Add(sale);
        var refund = new Payment { Id = "PAY-1", Date = new DateTime(2026, 5, 2), Amount = -10m, IsRefund = true };
        data.Payments.Add(refund);
        var ret = new Return { Id = "RET-1", OriginalTransactionId = "SAL-1", ReturnType = "Customer", RefundRecordId = "PAY-1" };
        data.Returns.Add(ret);
        Assert.False(FiledPeriodLock.IsReturnLocked(data, ret));

        refund.Date = new DateTime(2026, 3, 1);
        Assert.True(FiledPeriodLock.IsReturnLocked(data, ret));

        sale.Date = new DateTime(2026, 5, 1);
        var purchase = new Expense { Id = "PUR-1", Date = new DateTime(2026, 5, 1) };
        var credit = new Expense { Id = "PUR-2", Date = new DateTime(2026, 5, 3), Total = -5m };
        data.Expenses.AddRange([purchase, credit]);
        var supplierReturn = new Return { Id = "RET-2", OriginalTransactionId = "PUR-1", ReturnType = "Expense", RefundRecordId = "PUR-2" };
        data.Returns.Add(supplierReturn);
        Assert.False(FiledPeriodLock.IsReturnLocked(data, supplierReturn));

        credit.Date = new DateTime(2026, 1, 20);
        Assert.True(FiledPeriodLock.IsReturnLocked(data, supplierReturn));
    }

    [Fact]
    public void ReturnOfFiledSale_WithRefundInOpenPeriod_IsNotLocked()
    {
        var data = new CompanyData();
        data.SalesTaxFilings.Add(Q1());
        data.Revenues.Add(Sale("SAL-1", new DateTime(2026, 2, 1)));
        data.Payments.Add(new Payment { Id = "PAY-1", Date = new DateTime(2026, 5, 2), Amount = -10m, IsRefund = true });
        var ret = new Return { Id = "RET-1", OriginalTransactionId = "SAL-1", ReturnType = "Customer", RefundRecordId = "PAY-1" };
        data.Returns.Add(ret);

        Assert.False(FiledPeriodLock.IsReturnLocked(data, ret));
    }

    private static readonly SalesTaxRulesService CaRules = SalesTax.SalesTaxTestRules.Service("CA");

    // A BC company registered with CRA (GST) and BC (PST), with sales in Q1 2026 carrying GST and PST, GST only, and no parts.
    private static (CompanyData Data, Revenue Both, Revenue GstOnly, Revenue NoParts) BcBooks()
    {
        TaxRegistration cra = new() { Id = "cra", Country = "CA", AgencyId = "ca-cra", Frequency = SalesTaxFrequency.Quarterly, IsHome = true };
        TaxRegistration bc = new() { Id = "bc", Country = "CA", AgencyId = "ca-bc", Frequency = SalesTaxFrequency.Quarterly, IsHome = true };
        var data = SalesTax.SalesTaxSchemesTests.Company("Canada", "BC", "CAD", cra, bc);
        var both = SalesTax.SalesTaxSchemesTests.Sale(data, CaRules, "CA:gst-pst-bc", 100m, new DateTime(2026, 2, 10), "CAD");
        var gstOnly = SalesTax.SalesTaxSchemesTests.Sale(data, CaRules, "CA:gst", 100m, new DateTime(2026, 2, 11), "CAD");
        var noParts = Sale("SAL-9", new DateTime(2026, 2, 12));
        data.Revenues.Add(noParts);
        return (data, both, gstOnly, noParts);
    }

    [Fact]
    public void LockOnFirstFiling()
    {
        var (data, both, gstOnly, noParts) = BcBooks();
        var bcQ1 = Q1();
        bcQ1.RegistrationIds = ["bc"];
        bcQ1.Owed = 7m;
        data.SalesTaxFilings.Add(bcQ1);
        var gstRefund = new Payment { Id = "PAY-1", RevenueId = gstOnly.Id, Date = new DateTime(2026, 3, 1), Amount = -10m, IsRefund = true, OriginalCurrency = "CAD" };
        data.Payments.Add(gstRefund);

        Assert.Same(bcQ1, FiledPeriodLock.LockingFiling(data, both));
        Assert.Null(FiledPeriodLock.LockingFiling(data, gstOnly));
        Assert.Null(FiledPeriodLock.LockingFiling(data, gstRefund));
        Assert.Same(bcQ1, FiledPeriodLock.LockingFiling(data, noParts));
        Assert.Same(bcQ1, FiledPeriodLock.LockingFiling(data, gstOnly.Date));

        var before = Print(data);
        gstOnly.Total = 999m;
        Assert.Equal(before, Print(data));
        both.TaxParts[1].Amount = 8m;
        Assert.NotEqual(before, Print(data));
    }

    // A refund for a returned sale with no invoice names neither the invoice nor the revenue, so the return says which sale's parts it gives back.
    [Fact]
    public void RefundOfAReturnedSale_IsFingerprintedOnlyWhereItsSaleIsOwed()
    {
        var (data, _, gstOnly, _) = BcBooks();
        var bcQ1 = Q1();
        bcQ1.RegistrationIds = ["bc"];
        bcQ1.Owed = 7m;
        data.SalesTaxFilings.Add(bcQ1);
        var refund = new Payment { Id = "PAY-1", Date = new DateTime(2026, 3, 1), Amount = -10m, IsRefund = true, OriginalCurrency = "CAD" };
        data.Payments.Add(refund);
        var ret = new Return { Id = "RET-1", OriginalTransactionId = gstOnly.Id, ReturnType = "Customer", RefundRecordId = refund.Id };
        data.Returns.Add(ret);

        Assert.Null(FiledPeriodLock.ReturnLockingFiling(data, ret));
        var before = Print(data);
        refund.Amount = -20m;
        Assert.Equal(before, Print(data));
    }

    [Fact]
    public void LegacyFilingLocksAsBefore()
    {
        var (data, both, gstOnly, noParts) = BcBooks();
        var purchase = SalesTax.SalesTaxSchemesTests.Purchase(data, CaRules, "CA:gst", 50m, new DateTime(2026, 3, 5), "CAD");
        var q1 = Q1();
        q1.RegistrationIds = ["cra", "bc"];
        q1.Collected = 22m;
        q1.ClaimedBack = 2.5m;
        data.SalesTaxFilings.Add(q1);

        Assert.All(new Transaction[] { both, gstOnly, noParts, purchase }, t => Assert.Same(q1, FiledPeriodLock.LockingFiling(data, t)));
        Assert.Equal(19.5m, q1.Amount);
        Assert.Empty(q1.Parts);
    }

    [Fact]
    public void LegacyFiling_LocksPartsOwedElsewhere_AndAfterARegistrationIsRemoved()
    {
        var (data, _, _, _) = BcBooks();
        var abroad = new Expense
        {
            Id = "PUR-9", Date = new DateTime(2026, 3, 5), OriginalCurrency = "CAD", Total = 120m, TaxAmount = 20m,
            TaxParts = [new RecordedTaxPart { AgencyId = "gb-hmrc", PartId = "gb-vat", Name = "VAT", Percent = 20m, Taxable = 100m, Amount = 20m }]
        };
        var pstOnly = new Revenue
        {
            Id = "SAL-8", Date = new DateTime(2026, 3, 6), OriginalCurrency = "CAD", Total = 107m, TaxAmount = 7m,
            TaxParts = [new RecordedTaxPart { AgencyId = "ca-bc", PartId = "ca-pst-bc", Name = "PST", Percent = 7m, Taxable = 100m, Amount = 7m }]
        };
        data.Expenses.Add(abroad);
        data.Revenues.Add(pstOnly);
        var q1 = Q1();
        q1.RegistrationIds = ["cra", "bc"];
        data.SalesTaxFilings.Add(q1);

        Assert.Same(q1, FiledPeriodLock.LockingFiling(data, abroad));
        var before = Print(data);
        abroad.TaxParts[0].Amount = 21m;
        Assert.NotEqual(before, Print(data));

        data.Settings.Company.SalesTaxRegistrations.RemoveAll(r => r.Id == "bc");
        Assert.Same(q1, FiledPeriodLock.LockingFiling(data, pstOnly));
    }

    // A Zedland business filing on cash basis, with an invoice of 1,000.00 + 200.00 VAT issued in December 2026 and paid in February 2027.
    private static (CompanyData Data, TaxRegistration Zz, Invoice Invoice, Revenue Sale, Payment Payment) CashBooks()
    {
        TaxRegistration zz = new() { Id = "zz", Country = "ZZ", AgencyId = "zz-tax", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, CashBasis = true };
        var data = SalesTax.SalesTaxSchemesTests.Company("Zedland", null, "EUR", zz);
        var issued = new DateTime(2026, 12, 15);
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, CaRules).Resolve("ZZ:standard", issued)!, 1000m, amountIncludesTax: false);
        var invoice = new Invoice
        {
            Id = "INV-1", IssueDate = issued, DueDate = issued.AddDays(30), OriginalCurrency = "EUR", Subtotal = 1000m, TaxAmount = 200m,
            Total = 1200m, TotalUSD = 1200m, TaxParts = parts
        };
        var sale = new Revenue
        {
            Id = "REV-1", Date = issued, OriginalCurrency = "EUR", InvoiceId = invoice.Id, Total = 1200m, TotalUSD = 1200m, TaxAmount = 200m,
            TaxAmountUSD = 200m, TaxCodeId = "ZZ:standard", TaxParts = parts.Select(p => p.Clone()).ToList(), PaymentStatus = RevenuePaymentStatus.Paid
        };
        var payment = new Payment
        {
            Id = "PAY-1", InvoiceId = invoice.Id, Date = new DateTime(2027, 2, 10), OriginalCurrency = "EUR", Amount = 1200m, AmountUSD = 1200m
        };
        data.Invoices.Add(invoice);
        data.Revenues.Add(sale);
        data.Payments.Add(payment);
        return (data, zz, invoice, sale, payment);
    }

    private static SalesTaxFiling FileQ1(CompanyData data, TaxRegistration reg)
    {
        var filing = SalesTaxReturns.NewFiling(data, reg, new SalesTaxPeriods.Period(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), null), CaRules);
        filing.Id = "STX-001";
        filing.PaidDate = new DateTime(2027, 4, 20);
        data.SalesTaxFilings.Add(filing);
        return filing;
    }

    [Fact]
    public void CashBasisFiling_LocksWhatItCountedByPaymentDate()
    {
        var (data, zz, invoice, sale, payment) = CashBooks();
        var bill = new Expense
        {
            Id = "PUR-1", Date = new DateTime(2026, 12, 20), DueDate = new DateTime(2027, 1, 20), PaidDate = new DateTime(2027, 3, 1),
            OriginalCurrency = "EUR", Total = 120m, TotalUSD = 120m, TaxAmount = 20m, TaxAmountUSD = 20m, TaxCodeId = "ZZ:standard",
            TaxParts = TaxPartMath.Compute(new TaxCodeCatalog(data, CaRules).Resolve("ZZ:standard", new DateTime(2026, 12, 20))!, 100m, amountIncludesTax: false)
        };
        data.Expenses.Add(bill);
        var q1 = FileQ1(data, zz);
        Assert.Equal(200m, q1.Collected);

        Assert.Same(q1, FiledPeriodLock.LockingFiling(data, payment, CaRules));
        Assert.Same(q1, FiledPeriodLock.LockingFiling(data, sale, CaRules));
        Assert.Same(q1, FiledPeriodLock.LockingFiling(data, bill, CaRules));
        Assert.True(FiledPeriodLock.IsInvoiceLocked(data, invoice, CaRules));

        var before = FiledPeriodLock.Fingerprints(data, CaRules)[q1.Id];
        payment.Amount = 600m;
        Assert.NotEqual(before, FiledPeriodLock.Fingerprints(data, CaRules)[q1.Id]);
        payment.Amount = 1200m;
        invoice.TaxAmount = 210m;
        Assert.NotEqual(before, FiledPeriodLock.Fingerprints(data, CaRules)[q1.Id]);
        invoice.TaxAmount = 200m;
        bill.PaidDate = new DateTime(2027, 4, 2);
        Assert.NotEqual(before, FiledPeriodLock.Fingerprints(data, CaRules)[q1.Id]);
    }

    [Fact]
    public void InvoiceBasisFiling_LeavesOrdinaryPaymentsOpen()
    {
        var (data, zz, invoice, sale, payment) = CashBooks();
        zz.CashBasis = false;
        var q1 = FileQ1(data, zz);

        Assert.Null(FiledPeriodLock.LockingFiling(data, payment, CaRules));
        Assert.Null(FiledPeriodLock.LockingFiling(data, sale, CaRules));
        Assert.False(FiledPeriodLock.IsInvoiceLocked(data, invoice, CaRules));
        Assert.Equal(0m, q1.Collected);
    }
}
