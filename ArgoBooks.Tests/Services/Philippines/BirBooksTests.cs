using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Philippines;
using Xunit;

namespace ArgoBooks.Tests.Services.Philippines;

/// <summary>The studio's books in double entry: withholding on collections, credit notes, refunds, cash sales, zero-rated lines and bills paid later.</summary>
[Collection(BirVoidsReleaseCollection.Name)]
public class BirBooksTests
{
    private static Payment Collect(CompanyData data, Invoice invoice, string reference, DateTime on, decimal amount)
    {
        var payment = new Payment
        {
            Id = "PAY-" + reference, InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Date = on, Amount = amount, OriginalCurrency = "PHP", ReferenceNumber = reference
        };
        data.Payments.Add(payment);
        return payment;
    }

    private static void Balanced(BirBooks books) =>
        Assert.All(books.Entries, e => Assert.Equal(e.Postings.Sum(p => p.Debit), e.Postings.Sum(p => p.Credit)));

    [Fact]
    public void TwoCollectionsLessTheWithholding_PayTheInvoiceInFull_AndTheLastTakesWhatIsLeftOfTheTax()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var invoice = BirVoidsStudio.Invoice(data, "SI-000300", "CUS-001", new DateTime(2026, 10, 5), 100000m);
        Assert.Equal((100000m, 2000m, "WC160"), (invoice.BirCwt!.Base, invoice.BirCwt.Tax, invoice.BirCwt.Atc));

        Collect(data, invoice, "CR-000401", new DateTime(2026, 11, 3), 50000m);
        Collect(data, invoice, "CR-000402", new DateTime(2026, 11, 20), 60000m);
        InvoiceTotalsService.RecalculateFromPayments(invoice, data.Payments);

        Assert.Equal(0m, invoice.Balance);
        Assert.True(invoice.IsPaidInFull);
        var books = new BirBooks(data, new DateTime(2026, 10, 1), new DateTime(2026, 11, 30));
        Assert.Equal([909.09m, 1090.91m], books.Receipts.Select(r => r.Withheld));
        Assert.Equal(0m, books.Ledger().Single(a => a.Account == BirBooks.Receivable).Closing);
        Balanced(books);
        var quarter = Bir2307Matching.For(data, 2026).Single(m => m.CustomerId == "CUS-001");
        Assert.Equal(2000m, quarter.Withheld);
        Assert.Equal(100000m, quarter.MonthlyIncome.Sum());
    }

    [Fact]
    public void ACustomerThatStopsWithholding_KeepsTheTaxOnInvoicesAlreadySaved()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var invoice = BirVoidsStudio.Invoice(data, "SI-000300", "CUS-001", new DateTime(2026, 10, 5), 100000m);

        data.Settings.Company.Philippines!.WithholdingCustomers.Clear();

        Assert.Equal(2000m, BirBooks.WithheldOn(invoice));
        Assert.Null(BirWithholding.Sale(data, BirVoidsStudio.Invoice(data, "SI-000301", "CUS-001", new DateTime(2026, 10, 6), 100000m)));
    }

    [Fact]
    public void CreditNotesRefundsAndCashSales_GoInTheSalesJournalTheLedgerAndRelief()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var invoice = BirVoidsStudio.Invoice(data, "SI-000301", "CUS-002", new DateTime(2026, 10, 6), 50000m);
        data.Payments.Add(new Payment
        {
            Id = "PAY-CN", InvoiceId = invoice.Id, CustomerId = "CUS-002", Date = new DateTime(2026, 10, 20), Amount = -11200m, IsCreditNote = true,
            OriginalCurrency = "PHP", ReferenceNumber = "CN-0001"
        });
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", CustomerId = "CUS-004", Date = new DateTime(2026, 10, 15), Description = "Sticker sheet", ReferenceNumber = "OR-0001", TaxCodeId = "PH:vat",
            Amount = 5000m, TaxAmount = 600m, Total = 5600m, OriginalCurrency = "PHP"
        });
        data.Payments.Add(new Payment
        {
            Id = "PAY-RF", RevenueId = "REV-1", CustomerId = "CUS-004", Date = new DateTime(2026, 10, 25), Amount = -1120m, IsRefund = true, OriginalCurrency = "PHP",
            ReferenceNumber = "RF-0001"
        });

        var books = new BirBooks(data, new DateTime(2026, 10, 1), new DateTime(2026, 10, 31));

        Assert.Equal([("SI-000301", 56000m), ("OR-0001", 5600m), ("CN-0001", -11200m), ("RF-0001", -1120m)],
            books.Sales.OrderBy(s => s.Date).Select(s => (s.Reference, s.Amount)));
        Assert.Equal(5280m, books.Sales.Sum(s => s.Vat));
        Assert.Equal(44800m, books.Ledger().Single(a => a.Account == BirBooks.Receivable).Closing);
        Assert.Equal(1120m, books.Disbursements.Single(d => d.Reference == "RF-0001").Cash);
        Balanced(books);
        var relief = BirRelief.Sales(data, new DateTime(2026, 10, 1));
        Assert.Equal((40000m, 4800m), relief.Where(l => l.RegisteredName == "PASIG RIVER FOODS INC.").Select(l => (l.Taxable, l.Vat)).Single());
        Assert.Equal((4000m, 480m), relief.Where(l => l.RegisteredName.StartsWith("CAF", StringComparison.Ordinal)).Select(l => (l.Taxable, l.Vat)).Single());
    }

    [Fact]
    public void AZeroRatedLine_IsListedAsZeroRated_OnTheSummaryListAndRelief()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var invoice = BirVoidsStudio.Invoice(data, "SI-000302", "CUS-003", new DateTime(2026, 11, 9), 150000m);
        invoice.LineItems =
        [
            new LineItem { Description = "App illustrations", Quantity = 1, UnitPrice = 100000m, TaxCodeId = "PH:vat" },
            new LineItem { Description = "Illustrations for a client abroad", Quantity = 1, UnitPrice = 50000m, TaxCodeId = "PH:export" },
        ];
        invoice.TaxAmount = 12000m;
        invoice.Total = 162000m;

        var line = new BirSummaryList(data, new DateTime(2026, 10, 1)).Sales.Single();
        Assert.Equal((0m, 50000m, 100000m, 12000m), (line.Exempt, line.ZeroRated, line.Taxable, line.Vat));
        var relief = BirRelief.Sales(data, new DateTime(2026, 11, 1)).Single();
        Assert.Equal((0m, 50000m, 100000m), (relief.Exempt, relief.ZeroRated, relief.Taxable));
    }

    [Fact]
    public void ABillPaidLater_GoesToAccountsPayable_AndLeavesCashOnTheDayItIsPaid()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var data = BirVoidsStudio.Company();
        var bill = BirVoidsStudio.Purchase(data, "BILL-1", "MPD-1", new DateTime(2026, 10, 14), 18000m);
        bill.DueDate = new DateTime(2026, 11, 13);

        var october = new BirBooks(data, new DateTime(2026, 10, 1), new DateTime(2026, 10, 31));
        Assert.Empty(october.Disbursements);
        Assert.Equal(20160m, october.Entries.Single().Postings.Single(p => p.Account == BirBooks.Payable).Credit);

        bill.PaidDate = new DateTime(2026, 11, 10);
        var november = new BirBooks(data, new DateTime(2026, 11, 1), new DateTime(2026, 11, 30));
        var paid = november.Disbursements.Single();
        Assert.Equal((new DateTime(2026, 11, 10), 20160m, BirBooks.Payable), (paid.Date, paid.Cash, paid.Account));
        Assert.Equal(0m, november.Ledger().Single(a => a.Account == BirBooks.Payable).Closing);
        Balanced(november);
    }
}
