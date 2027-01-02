using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

[Collection("ExchangeRateSingleton")]
public class CashBasisTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), new DateTime(2027, 5, 7));
    private static readonly SalesTaxPeriods.Period Q2 = new(new DateTime(2027, 4, 1), new DateTime(2027, 6, 30), new DateTime(2027, 8, 7));
    private static readonly SalesTaxPeriods.Period Q3 = new(new DateTime(2027, 7, 1), new DateTime(2027, 9, 30), new DateTime(2027, 11, 7));

    private static TaxRegistration Registration(string country, string agencyId, bool cashBasis = true) => new()
    {
        Id = Guid.NewGuid().ToString("N"), Country = country, AgencyId = agencyId, Frequency = SalesTaxFrequency.Quarterly,
        IsHome = true, CashBasis = cashBasis
    };

    private static CompanyData Company(string country, string? province, string currency, TaxRegistration registration)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        data.Settings.Localization.Currency = currency;
        data.Settings.Company.SalesTaxRegistrations.Add(registration);
        return data;
    }

    private static List<RecordedTaxPart> Parts(CompanyData data, SalesTaxRulesService rules, string codeId, decimal amount, DateTime date) =>
        TaxPartMath.Compute(new TaxCodeCatalog(data, rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);

    /// <summary>An invoice with its linked revenue, which carries the same parts, as sending an invoice records it.</summary>
    private static Invoice InvoiceWithRevenue(CompanyData data, SalesTaxRulesService rules, string codeId, decimal amount, DateTime date,
        string currency, decimal deposit = 0m)
    {
        List<RecordedTaxPart> parts = Parts(data, rules, codeId, amount, date);
        decimal tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
        {
            Id = "INV-" + (data.Invoices.Count + 1), IssueDate = date, DueDate = date.AddDays(30), OriginalCurrency = currency,
            Subtotal = amount, TaxAmount = tax, SecurityDeposit = deposit, Total = amount + tax + deposit, TotalUSD = amount + tax + deposit,
            TaxParts = parts
        };
        data.Invoices.Add(invoice);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, OriginalCurrency = currency, InvoiceId = invoice.Id,
            Total = amount + tax, TotalUSD = amount + tax, TaxAmount = tax, TaxAmountUSD = tax,
            TaxCodeId = codeId, TaxParts = parts.Select(p => p.Clone()).ToList(), PaymentStatus = RevenuePaymentStatus.Paid
        });
        return invoice;
    }

    private static Payment Pay(CompanyData data, Invoice invoice, decimal amount, DateTime date, decimal fee = 0m)
    {
        var payment = new Payment
        {
            Id = "PAY-" + (data.Payments.Count + 1), InvoiceId = invoice.Id, Date = date,
            OriginalCurrency = invoice.OriginalCurrency, Amount = amount, AmountUSD = amount, ProcessingFee = fee
        };
        data.Payments.Add(payment);
        return payment;
    }

    /// <summary>A rules service holding the changed file in place of its own and the made-up fixtures for every other.</summary>
    private static SalesTaxRulesService ServiceWith(SalesTaxRules changed)
    {
        string cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-" + Guid.NewGuid().ToString("N"));
        IEnumerable<SalesTaxRules> fixtures = new[] { "ZZ", "ZY", "ZB" }.Where(cc => cc != changed.Country).Select(SalesTaxTestRules.Fixture);
        return new SalesTaxRulesService(new UsCachePlatformService(cache), fixtures.Prepend(changed), builtIn: false);
    }

    private static decimal Collected(RegistrationAmounts amounts, string partId) =>
        amounts.Parts.SingleOrDefault(p => p.PartId == partId)?.Collected ?? 0m;

    private static decimal ClaimedBack(RegistrationAmounts amounts, string partId) =>
        amounts.Parts.SingleOrDefault(p => p.PartId == partId)?.ClaimedBack ?? 0m;

    [Fact]
    public void InvoicePaidInTwoQuarters_CountsOnEachPaymentsDate()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        Pay(data, invoice, 600.00m, new DateTime(2027, 2, 10));
        Pay(data, invoice, 600.00m, new DateTime(2027, 4, 5));

        Assert.Equal(200.00m, invoice.TaxAmount);
        Assert.Equal(100.00m, Collected(SalesTaxReturns.For(data, zz, Q1, rules: Rules), "zz-vat"));
        Assert.Equal(100.00m, Collected(SalesTaxReturns.For(data, zz, Q2, rules: Rules), "zz-vat"));
    }

    [Fact]
    public void BillPaidNextQuarter_ClaimsWhenPaid()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        Pay(data, invoice, 600.00m, new DateTime(2027, 2, 10));
        Pay(data, invoice, 600.00m, new DateTime(2027, 4, 5));
        var billDate = new DateTime(2027, 3, 1);
        List<RecordedTaxPart> parts = Parts(data, Rules, "ZZ:standard", 500.00m, billDate);
        data.Expenses.Add(new Expense
        {
            Id = "EXP-1", Date = billDate, DueDate = new DateTime(2027, 3, 31), PaidDate = new DateTime(2027, 4, 2), OriginalCurrency = "EUR",
            Total = 600.00m, TotalUSD = 600.00m, TaxAmount = 100.00m, TaxAmountUSD = 100.00m, TaxCodeId = "ZZ:standard", TaxParts = parts
        });

        RegistrationAmounts q1 = SalesTaxReturns.For(data, zz, Q1, rules: Rules);
        RegistrationAmounts q2 = SalesTaxReturns.For(data, zz, Q2, rules: Rules);

        Assert.Equal(0.00m, ClaimedBack(q1, "zz-vat"));
        Assert.Equal(100.00m, ClaimedBack(q2, "zz-vat"));
        Assert.Equal(0.00m, q2.Owed);
    }

    // Records without parts follow the registration's basis as records with parts do: a sale once paid, a bill on the day it is paid.
    [Fact]
    public void RecordsWithoutParts_CountWhenPaid()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = new DateTime(2027, 2, 1), OriginalCurrency = "EUR", Total = 120.00m, TotalUSD = 120.00m,
            TaxAmount = 20.00m, TaxAmountUSD = 20.00m, PaymentStatus = RevenuePaymentStatus.Unpaid
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-2", Date = new DateTime(2027, 2, 2), OriginalCurrency = "EUR", Total = 60.00m, TotalUSD = 60.00m,
            TaxAmount = 10.00m, TaxAmountUSD = 10.00m, PaymentStatus = RevenuePaymentStatus.Paid
        });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-1", Date = new DateTime(2027, 3, 1), DueDate = new DateTime(2027, 3, 31), PaidDate = new DateTime(2027, 4, 2),
            OriginalCurrency = "EUR", Total = 36.00m, TotalUSD = 36.00m, TaxAmount = 6.00m, TaxAmountUSD = 6.00m
        });
        var taker = SalesTaxReturns.WithoutPartsTaker(data, Rules);

        WithoutPartsAmounts q1 = SalesTaxReturns.TaxWithoutParts(data, zz, Q1, taker, (usd, _) => usd, Rules);
        WithoutPartsAmounts q2 = SalesTaxReturns.TaxWithoutParts(data, zz, Q2, taker, (usd, _) => usd, Rules);

        Assert.Equal((10.00m, 0m), (q1.Collected, q1.ClaimedBack));
        Assert.Equal((0m, 6.00m), (q2.Collected, q2.ClaimedBack));
    }

    [Fact]
    public void UnpaidSaleWithNoInvoice_CountsInNoPeriod()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        var date = new DateTime(2027, 2, 1);
        List<RecordedTaxPart> parts = Parts(data, Rules, "ZZ:standard", 1000.00m, date);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = date, OriginalCurrency = "EUR", Total = 1200.00m, TotalUSD = 1200.00m, TaxAmount = 200.00m,
            TaxAmountUSD = 200.00m, TaxCodeId = "ZZ:standard", TaxParts = parts, PaymentStatus = RevenuePaymentStatus.Unpaid
        });

        foreach (SalesTaxPeriods.Period period in new[] { Q1, Q2, Q3 })
        {
            RegistrationAmounts amounts = SalesTaxReturns.For(data, zz, period, rules: Rules);
            Assert.Equal(0.00m, Collected(amounts, "zz-vat"));
            Assert.Equal(0.00m, amounts.Owed);
        }

        data.Revenues[0].PaymentStatus = RevenuePaymentStatus.Paid;

        Assert.Equal(200.00m, Collected(SalesTaxReturns.For(data, zz, Q1, rules: Rules), "zz-vat"));
    }

    [Fact]
    public void CashBasisOnAMethodThatDoesNotAllowIt_IsIgnored()
    {
        SalesTaxRules zzFile = SalesTaxTestRules.Fixture("ZZ");
        zzFile.FilingMethods.Single(m => m.Id == "regular").CashBasisAllowed = false;
        SalesTaxRulesService rules = ServiceWith(zzFile);

        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        Pay(data, invoice, 600.00m, new DateTime(2027, 2, 10));
        Pay(data, invoice, 600.00m, new DateTime(2027, 4, 5));

        Assert.Equal(200.00m, Collected(SalesTaxReturns.For(data, zz, Q1, rules: rules), "zz-vat"));
        Assert.Equal(0.00m, Collected(SalesTaxReturns.For(data, zz, Q2, rules: rules), "zz-vat"));
    }

    [Fact]
    public void Deposit_IsLeftOutOfWhatPaymentsCarryTaxOn()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR", deposit: 300.00m);
        Pay(data, invoice, 750.00m, new DateTime(2027, 2, 10));
        Pay(data, invoice, 750.00m, new DateTime(2027, 4, 5));

        Assert.Equal(1500.00m, invoice.Total);
        Assert.Equal(75.00m, Collected(SalesTaxReturns.For(data, zz, Q1, rules: Rules), "zz-vat"));
        Assert.Equal(125.00m, Collected(SalesTaxReturns.For(data, zz, Q2, rules: Rules), "zz-vat"));
    }

    [Fact]
    public void DepositPaidFirst_CarriesNoTax()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR", deposit: 300.00m);
        Pay(data, invoice, 300.00m, new DateTime(2027, 2, 10));
        Pay(data, invoice, 1200.00m, new DateTime(2027, 4, 5));

        Assert.Equal(0.00m, Collected(SalesTaxReturns.For(data, zz, Q1, rules: Rules), "zz-vat"));
        Assert.Equal(200.00m, Collected(SalesTaxReturns.For(data, zz, Q2, rules: Rules), "zz-vat"));
    }

    [Fact]
    public void DepositReleasedByCreditNote_CountsTheRestOfTheSale()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR", deposit: 300.00m);
        Pay(data, invoice, 1200.00m, new DateTime(2027, 2, 10));
        data.Payments.Add(new Payment
        {
            Id = "PAY-CREDIT", InvoiceId = invoice.Id, Date = new DateTime(2027, 4, 5), OriginalCurrency = "EUR",
            Amount = -300.00m, AmountUSD = -300.00m, IsRefund = true, IsCreditNote = true, DepositAmount = 300.00m, RefundTaxAmount = 0m
        });

        RegistrationAmounts q2 = SalesTaxReturns.For(data, zz, Q2, rules: Rules);

        Assert.Equal(150.00m, Collected(SalesTaxReturns.For(data, zz, Q1, rules: Rules), "zz-vat"));
        Assert.Equal(50.00m, Collected(q2, "zz-vat"));
        Assert.Equal(0.00m, q2.Parts.Single(p => p.PartId == "zz-vat").Refunded);
    }

    [Fact]
    public void RefundGivingBackTheFee_PaidAgain_CountsTheWholeTax()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        Payment first = Pay(data, invoice, 1236.00m, new DateTime(2027, 2, 10), fee: 36.00m);
        data.Payments.Add(new Payment
        {
            Id = "PAY-REFUND", InvoiceId = invoice.Id, Date = new DateTime(2027, 5, 1), OriginalCurrency = "EUR",
            Amount = -1236.00m, AmountUSD = -1236.00m, IsRefund = true, RefundedFromPaymentId = first.Id
        });
        Pay(data, invoice, 1236.00m, new DateTime(2027, 8, 1), fee: 36.00m);

        Assert.Equal(200.00m, Collected(SalesTaxReturns.For(data, zz, Q1, rules: Rules), "zz-vat"));
        Assert.Equal(200.00m, Collected(SalesTaxReturns.For(data, zz, Q3, rules: Rules), "zz-vat"));
    }

    [Fact]
    public void PaidAgainAfterAFullRefund_CountsAgain()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        Pay(data, invoice, 1200.00m, new DateTime(2027, 2, 10));
        data.Payments.Add(new Payment
        {
            Id = "PAY-REFUND", InvoiceId = invoice.Id, Date = new DateTime(2027, 5, 1), OriginalCurrency = "EUR",
            Amount = -1200.00m, AmountUSD = -1200.00m, IsRefund = true
        });
        Pay(data, invoice, 1200.00m, new DateTime(2027, 8, 1));

        RegistrationAmounts q2 = SalesTaxReturns.For(data, zz, Q2, rules: Rules);

        Assert.Equal(200.00m, Collected(SalesTaxReturns.For(data, zz, Q1, rules: Rules), "zz-vat"));
        Assert.Equal(0.00m, Collected(q2, "zz-vat"));
        Assert.Equal(200.00m, q2.Parts.Single(p => p.PartId == "zz-vat").Refunded);
        Assert.Equal(200.00m, Collected(SalesTaxReturns.For(data, zz, Q3, rules: Rules), "zz-vat"));
    }

    [Fact]
    public void EarlierPaymentWaitingForItsRate_MakesLaterPeriodsPending()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        invoice.TotalUSD = 1300.00m;
        var inDollars = new Payment
        {
            Id = "PAY-USD", InvoiceId = invoice.Id, Date = new DateTime(2027, 3, 30), OriginalCurrency = "USD",
            Amount = 1300.00m, AmountUSD = 1300.00m, IsPendingConversion = true
        };
        data.Payments.Add(inDollars);
        Pay(data, invoice, 600.00m, new DateTime(2027, 4, 5));

        RegistrationAmounts q1 = SalesTaxReturns.For(data, zz, Q1, rules: Rules);
        RegistrationAmounts q2 = SalesTaxReturns.For(data, zz, Q2, rules: Rules);

        Assert.True(q1.Pending);
        Assert.True(q2.Pending);
        Assert.Equal(0.00m, Collected(q2, "zz-vat"));

        inDollars.IsPendingConversion = false;
        q1 = SalesTaxReturns.For(data, zz, Q1, rules: Rules);
        q2 = SalesTaxReturns.For(data, zz, Q2, rules: Rules);

        Assert.False(q1.Pending);
        Assert.False(q2.Pending);
        Assert.Equal(200.00m, Collected(q1, "zz-vat"));
        Assert.Equal(0.00m, Collected(q2, "zz-vat"));
    }

    [Fact]
    public void UntaxedSaleCountsInASchemeBaseWhenPaid()
    {
        SalesTaxRulesService rules = ServiceWith(SalesTaxSchemesTests.ZzWithZeroPart());
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        zz.FilingMethodId = "flat";
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        Pay(data, invoice, 400.00m, new DateTime(2027, 2, 10));
        Pay(data, invoice, 600.00m, new DateTime(2027, 4, 5));

        // 16.5% of what each quarter's payment paid toward the sale.
        Assert.Equal(66.00m, SalesTaxReturns.For(data, zz, Q1, rules: rules).Scheme!.Remittance);
        Assert.Equal(99.00m, SalesTaxReturns.For(data, zz, Q2, rules: rules).Scheme!.Remittance);
    }

    [Fact]
    public void RefundsGivingBackAFee_NeverTakeTheBaseBelowZero()
    {
        SalesTaxRulesService rules = ServiceWith(SalesTaxSchemesTests.ZzWithZeroPart());
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        zz.FilingMethodId = "flat";
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        Payment paid = Pay(data, invoice, 1030.00m, new DateTime(2027, 2, 1), fee: 30.00m);
        foreach (DateTime date in new[] { new DateTime(2027, 2, 10), new DateTime(2027, 2, 20) })
        {
            data.Payments.Add(new Payment
            {
                Id = "PAY-" + (data.Payments.Count + 1), InvoiceId = invoice.Id, Date = date, OriginalCurrency = "EUR",
                Amount = -515.00m, AmountUSD = -515.00m, IsRefund = true, RefundedFromPaymentId = paid.Id
            });
        }

        // The payment and both refunds fall in Q1, and the refunds give back the 30.00 fee, so the base ends at 0.00.
        Assert.Equal(0.00m, SalesTaxReturns.For(data, zz, Q1, rules: rules).Scheme!.Remittance);
    }

    [Fact]
    public void UntaxedSalePaidAgainAfterAFullRefund_CountsAndComesOffEachTime()
    {
        SalesTaxRulesService rules = ServiceWith(SalesTaxSchemesTests.ZzWithZeroPart());
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        zz.FilingMethodId = "flat";
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        Pay(data, invoice, 1000.00m, new DateTime(2027, 2, 1));
        Pay(data, invoice, -1000.00m, new DateTime(2027, 4, 10)).IsRefund = true;
        Pay(data, invoice, 1000.00m, new DateTime(2027, 5, 1));
        Pay(data, invoice, -1000.00m, new DateTime(2027, 7, 10)).IsRefund = true;

        // Q1 counts the first payment, Q2 its refund and the payment again, and Q3 the second refund, so the base nets to 0.00.
        Assert.Equal(165.00m, SalesTaxReturns.For(data, zz, Q1, rules: rules).Scheme!.Remittance);
        Assert.Equal(0.00m, SalesTaxReturns.For(data, zz, Q2, rules: rules).Scheme!.Remittance);
        Assert.Equal(-165.00m, SalesTaxReturns.For(data, zz, Q3, rules: rules).Scheme!.Remittance);
    }

    [Fact]
    public void UntaxedPaymentWaitingForItsRate_MakesTheQuarterPending()
    {
        SalesTaxRulesService rules = ServiceWith(SalesTaxSchemesTests.ZzWithZeroPart());
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        zz.FilingMethodId = "flat";
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        invoice.TotalUSD = 1300.00m;
        var inDollars = new Payment
        {
            Id = "PAY-USD", InvoiceId = invoice.Id, Date = new DateTime(2027, 3, 10), OriginalCurrency = "USD",
            Amount = 1300.00m, AmountUSD = 1300.00m, IsPendingConversion = true
        };
        data.Payments.Add(inDollars);

        Assert.True(SalesTaxReturns.For(data, zz, Q1, rules: rules).Pending);

        inDollars.IsPendingConversion = false;
        RegistrationAmounts q1 = SalesTaxReturns.For(data, zz, Q1, rules: rules);
        Assert.False(q1.Pending);
        Assert.Equal(165.00m, q1.Scheme!.Remittance);
    }

    [Fact]
    public void PaymentsShareOfEachPart_AddUpToTheInvoicesParts()
    {
        // Canada's rules don't offer cash basis, so a copy that does gives a two-part code to split.
        SalesTaxRules caFile = SalesTaxRulesFile.Read(new MemoryStream(SalesTaxRulesFile.Write(SalesTaxTestRules.Load("CA"))))!;
        caFile.FilingMethods.Single(m => m.Id == "regular").CashBasisAllowed = true;
        SalesTaxRulesService rules = ServiceWith(caFile);

        TaxRegistration rq = Registration("CA", "ca-rq");
        CompanyData data = Company("Canada", "QC", "CAD", rq);
        Invoice invoice = InvoiceWithRevenue(data, rules, "CA:gst-qst", 100.00m, new DateTime(2027, 1, 15), "CAD");
        Pay(data, invoice, 38.33m, new DateTime(2027, 2, 1));
        Pay(data, invoice, 38.33m, new DateTime(2027, 5, 1));
        Pay(data, invoice, 38.32m, new DateTime(2027, 8, 1));

        RegistrationAmounts q1 = SalesTaxReturns.For(data, rq, Q1, rules: rules);
        RegistrationAmounts q2 = SalesTaxReturns.For(data, rq, Q2, rules: rules);
        RegistrationAmounts q3 = SalesTaxReturns.For(data, rq, Q3, rules: rules);

        Assert.Equal(114.98m, invoice.Total);
        Assert.Equal([1.67m, 1.66m, 1.67m], new[] { q1, q2, q3 }.Select(a => Collected(a, "ca-gst")));
        Assert.Equal([3.32m, 3.34m, 3.32m], new[] { q1, q2, q3 }.Select(a => Collected(a, "ca-qst")));
    }

    [Fact]
    public void InvoiceMarkedPaidWithoutPayments_CountsOnItsRevenuesDate()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 2, 10), "EUR");
        invoice.Status = InvoiceStatus.Paid;
        invoice.AmountPaid = invoice.Total;
        Invoice unpaid = InvoiceWithRevenue(data, Rules, "ZZ:standard", 500.00m, new DateTime(2027, 2, 11), "EUR");
        data.Revenues.Single(r => r.InvoiceId == unpaid.Id).PaymentStatus = RevenuePaymentStatus.Unpaid;

        Assert.Equal(200.00m, Collected(SalesTaxReturns.For(data, zz, Q1, rules: Rules), "zz-vat"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefundGivingBackTheFee_TakesOffOnlyTheInvoicesTax(bool cashBasis)
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax", cashBasis);
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR");
        Payment paid = Pay(data, invoice, 1236.00m, new DateTime(2027, 2, 10), fee: 36.00m);
        data.Payments.Add(new Payment
        {
            Id = "PAY-REFUND", InvoiceId = invoice.Id, Date = new DateTime(2027, 5, 1), OriginalCurrency = "EUR",
            Amount = -1236.00m, AmountUSD = -1236.00m, IsRefund = true, RefundedFromPaymentId = paid.Id
        });

        Assert.Equal(200.00m, SalesTaxReturns.For(data, zz, Q2, rules: Rules).Parts.Single(p => p.PartId == "zz-vat").Refunded);
    }
}
