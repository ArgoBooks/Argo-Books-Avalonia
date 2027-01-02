using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Franchise;
using Xunit;
using static ArgoBooks.Tests.Services.Franchise.FranchiseTestKit;

namespace ArgoBooks.Tests.Services.Franchise;

/// <summary>Head office's books: the starter template, each received report's invoice, the fee debit, a returned debit, and corrected reports.</summary>
public class FranchiseHeadOfficeTests
{
    private static readonly DateTime Received = new(2027, 2, 3, 10, 41, 0);

    private static (CompanyData Data, FranchiseBooks Books, ReceivedReport Held) Receive(decimal sales = 48172.70m)
    {
        var data = HeadOffice(Kensington(), QueenWest());
        var books = data.Franchise!;
        Assert.Equal(ReceiveOutcome.Added,
            HeadOfficeBooks.Receive(data, books, Report(Kensington(), January, sales, 186.40m), ReportDelivery.ThroughArgo, Received, "transfer-1"));
        return (data, books, books.ReportFor(112, January)!);
    }

    private static MonthlyReport Corrected(decimal sales, int correction = 1)
    {
        var report = Report(Kensington(), January, sales, 186.40m);
        report.Correction = correction;
        return report;
    }

    [Fact]
    public void AReport_BecomesAnInvoiceToTheFranchisee()
    {
        var (data, books, held) = Receive();

        var invoice = data.GetInvoice(held.InvoiceId!)!;
        Assert.Equal(ReportPayment.Invoiced, held.Payment);
        Assert.Equal(3, invoice.LineItems.Count);
        Assert.Equal(3988.91m, invoice.Subtotal);
        Assert.Equal(199.45m, invoice.TaxAmount);
        Assert.Equal(4188.36m, invoice.Total);
        Assert.Equal(4188.36m, invoice.Balance);
        Assert.Equal(new DateTime(2027, 2, 10), invoice.DueDate);
        Assert.All(invoice.LineItems, l => Assert.Equal("CA:gst", l.TaxCodeId));
        Assert.Equal("2287416 Alberta Ltd.", data.GetCustomer(invoice.CustomerId)!.CompanyName);
        Assert.Equal(invoice.CustomerId, books.Locations.Single(l => l.Number == 112).CustomerId);
        Assert.Single(data.Revenues, r => r.InvoiceId == invoice.Id);
    }

    [Fact]
    public void AnOntarioLocation_IsInvoicedHst()
    {
        var data = HeadOffice(QueenWest());
        HeadOfficeBooks.Receive(data, data.Franchise!, Report(QueenWest(), January, 52418.60m, 0m), ReportDelivery.File, Received);

        var invoice = Assert.Single(data.Invoices);
        Assert.All(invoice.LineItems, l => Assert.Equal("CA:hst-on", l.TaxCodeId));
        Assert.Equal(3819.30m, invoice.Subtotal);
        Assert.Equal(4315.81m, invoice.Total);
    }

    [Fact]
    public void TheSameReportTwice_IsHeldOnce()
    {
        var (data, books, _) = Receive();

        Assert.Equal(ReceiveOutcome.AlreadyHeld,
            HeadOfficeBooks.Receive(data, books, Report(Kensington(), January, 48172.70m, 186.40m), ReportDelivery.ThroughArgo, Received, "transfer-1"));
        Assert.Equal(ReceiveOutcome.AlreadyHeld,
            HeadOfficeBooks.Receive(data, books, Report(Kensington(), January, 48172.70m, 186.40m), ReportDelivery.File, Received));
        Assert.Single(data.Invoices);
        Assert.Single(books.Reports);
    }

    [Fact]
    public void AReportFromAnotherLocationOrSystem_IsRefused()
    {
        var data = HeadOffice(QueenWest());
        var books = data.Franchise!;
        var stranger = Report(Kensington(), January, 1000m, 0m);
        var otherSystem = Report(QueenWest(), January, 1000m, 0m);
        otherSystem.TemplateId = "another-system";

        Assert.Throws<FranchiseFileException>(() => HeadOfficeBooks.Receive(data, books, stranger, ReportDelivery.File, Received));
        Assert.Throws<FranchiseFileException>(() => HeadOfficeBooks.Receive(data, books, otherSystem, ReportDelivery.File, Received));
        Assert.Empty(data.Invoices);
    }

    [Fact]
    public void TheDebit_PaysTheInvoice_AndAReturnedDebitOwesItAgain()
    {
        var (data, _, held) = Receive();
        var invoice = data.GetInvoice(held.InvoiceId!)!;

        var payment = Assert.Single(HeadOfficeBooks.RecordDebit(data, held, new DateTime(2027, 2, 10)));

        Assert.Equal(4188.36m, payment.Amount);
        Assert.Equal(ReportPayment.Paid, held.Payment);
        Assert.Equal([payment.Id], held.PaymentIds);
        Assert.Equal(0m, invoice.Balance);

        HeadOfficeBooks.MarkReturned(data, held, new DateTime(2027, 2, 11));

        Assert.Equal(ReportPayment.Returned, held.Payment);
        Assert.Equal(new DateTime(2027, 2, 11), held.PaymentDate);
        Assert.Empty(held.PaymentIds);
        Assert.Empty(data.Payments);
        Assert.Equal(4188.36m, invoice.Balance);
    }

    [Fact]
    public void ACorrectionBeforePayment_ReissuesTheInvoice()
    {
        var (data, books, _) = Receive();

        Assert.Equal(ReceiveOutcome.Replaced, HeadOfficeBooks.Receive(data, books, Corrected(49172.70m), ReportDelivery.ThroughArgo, Received, "transfer-2"));

        var invoice = Assert.Single(data.Invoices);
        Assert.Equal(4068.91m, invoice.Subtotal);
        Assert.Equal(4272.36m, invoice.Total);
        Assert.Single(data.Revenues);
        Assert.Equal(1, books.ReportFor(112, January)!.Report.Correction);
    }

    [Fact]
    public void ACorrectionAfterPayment_BillsOnlyWhatItAdds()
    {
        var (data, books, held) = Receive();
        HeadOfficeBooks.RecordDebit(data, held, new DateTime(2027, 2, 10));

        HeadOfficeBooks.Receive(data, books, Corrected(49172.70m), ReportDelivery.ThroughArgo, Received, "transfer-2");

        var now = books.ReportFor(112, January)!;
        Assert.Equal(ReportPayment.Invoiced, now.Payment);
        var adjustment = data.GetInvoice(Assert.Single(now.AdjustmentInvoiceIds))!;
        Assert.Equal([60.00m, 20.00m], adjustment.LineItems.Select(l => l.UnitPrice));
        Assert.Equal(80.00m, adjustment.Subtotal);
        Assert.Equal(84.00m, adjustment.Total);
        Assert.Equal(2, data.Invoices.Count);
        Assert.Equal(84.00m, HeadOfficeBooks.Owed(data, now));
        Assert.Equal(4188.36m, HeadOfficeBooks.Paid(data, now));
    }

    [Fact]
    public void TheNextDebit_PaysOnlyWhatTheCorrectionAdded()
    {
        var (data, books, held) = Receive();
        HeadOfficeBooks.RecordDebit(data, held, new DateTime(2027, 2, 10));
        HeadOfficeBooks.Receive(data, books, Corrected(49172.70m), ReportDelivery.ThroughArgo, Received, "transfer-2");
        var now = books.ReportFor(112, January)!;

        var payment = Assert.Single(HeadOfficeBooks.RecordDebit(data, now, new DateTime(2027, 3, 10)));

        Assert.Equal(84.00m, payment.Amount);
        Assert.Equal(now.AdjustmentInvoiceIds.Single(), payment.InvoiceId);
        Assert.Equal(ReportPayment.Paid, now.Payment);
        Assert.Equal(0m, HeadOfficeBooks.Owed(data, now));
        Assert.Equal(4272.36m, HeadOfficeBooks.Paid(data, now));
    }

    [Fact]
    public void ACorrectionAfterAReturnedDebit_IsBilledOnce()
    {
        var (data, books, held) = Receive();
        HeadOfficeBooks.RecordDebit(data, held, new DateTime(2027, 2, 10));
        HeadOfficeBooks.MarkReturned(data, held, new DateTime(2027, 2, 11));

        HeadOfficeBooks.Receive(data, books, Corrected(49172.70m), ReportDelivery.ThroughArgo, Received, "transfer-2");

        var now = books.ReportFor(112, January)!;
        Assert.Equal(4272.36m, Assert.Single(data.Invoices).Total);
        Assert.Empty(now.AdjustmentInvoiceIds);
        Assert.Equal(4272.36m, HeadOfficeBooks.Owed(data, now));
        Assert.Equal(4272.36m, Assert.Single(HeadOfficeBooks.RecordDebit(data, now, new DateTime(2027, 3, 10))).Amount);
    }

    [Fact]
    public void ARenamedFee_IsStillMatchedByItsKey()
    {
        var (data, books, held) = Receive();
        HeadOfficeBooks.RecordDebit(data, held, new DateTime(2027, 2, 10));
        books.Template.Fees.Single(f => f.Key == FranchiseFeeKeys.Royalty).Name = "Royalty fee";

        HeadOfficeBooks.Receive(data, books, Corrected(49172.70m), ReportDelivery.ThroughArgo, Received, "transfer-2");

        var adjustment = data.GetInvoice(Assert.Single(books.ReportFor(112, January)!.AdjustmentInvoiceIds))!;
        Assert.Equal([60.00m, 20.00m], adjustment.LineItems.Select(l => l.UnitPrice));
        Assert.StartsWith("Royalty fee", adjustment.LineItems[0].Description);
    }

    [Fact]
    public void ANewStandardRate_KeepsTheOldOneForLocationsStillOnTheOldVersion()
    {
        var data = HeadOffice(Kensington());
        var books = data.Franchise!;
        var kensington = books.Locations.Single();
        kensington.TemplateVersion = 1;
        var draft = Template();
        draft.Fees.Single(f => f.Key == FranchiseFeeKeys.Royalty).Rate = 7m;

        HeadOfficeBooks.SaveTemplate(books, draft, January);

        Assert.Equal(2, books.Template.Version);
        Assert.Equal(1, Assert.Single(books.EarlierTemplates).Version);
        Assert.Equal(6m, kensington.Agreement.Rates[FranchiseFeeKeys.Royalty]);
        HeadOfficeBooks.Receive(data, books, Report(Kensington(), January, 48172.70m, 186.40m), ReportDelivery.File, Received);
        Assert.Equal(4188.36m, Assert.Single(data.Invoices).Total);
    }

    [Fact]
    public void AReport_IsRecomputedAtTheVersionItWasBuiltUnder()
    {
        var data = HeadOffice(Kensington());
        var books = data.Franchise!;
        var version1 = books.Template;
        var version2 = Template();
        version2.Version = 2;
        version2.Fees.Single(f => f.Key == FranchiseFeeKeys.Technology).Rate = 250m;
        books.EarlierTemplates.Add(version1);
        books.Template = version2;

        var figures = HeadOfficeBooks.Recomputed(books, Report(Kensington(), January, 48172.70m, 186.40m));

        Assert.Equal(150m, figures.Fee(FranchiseFeeKeys.Technology));
        Assert.Equal(4188.36m, figures.Total);
    }

    [Fact]
    public void UndoingADebit_PutsTheInvoiceAndItsRevenueBack()
    {
        var (data, _, held) = Receive();
        var before = FranchiseSnapshot.Take(data);
        HeadOfficeBooks.RecordDebit(data, held, new DateTime(2027, 2, 10));
        var change = before.ChangesTo(data);

        change.Undo(data);

        var invoice = Assert.Single(data.Invoices);
        Assert.Empty(data.Payments);
        Assert.Equal(4188.36m, invoice.Balance);
        Assert.Equal(RevenuePaymentStatus.Unpaid, Assert.Single(data.Revenues).PaymentStatus);
        Assert.Equal(ReportPayment.Invoiced, data.Franchise!.ReportFor(112, January)!.Payment);

        change.Redo(data);

        Assert.Single(data.Payments);
        Assert.Equal(0m, Assert.Single(data.Invoices).Balance);
        Assert.Equal(RevenuePaymentStatus.Paid, Assert.Single(data.Revenues).PaymentStatus);
        Assert.Equal(ReportPayment.Paid, data.Franchise!.ReportFor(112, January)!.Payment);
    }

    [Fact]
    public void UndoingAReport_TakesItsInvoiceAndCustomerAway()
    {
        var data = HeadOffice(Kensington());
        var before = FranchiseSnapshot.Take(data);
        HeadOfficeBooks.Receive(data, data.Franchise!, Report(Kensington(), January, 48172.70m, 186.40m), ReportDelivery.File, Received);

        before.ChangesTo(data).Undo(data);

        Assert.Empty(data.Invoices);
        Assert.Empty(data.Revenues);
        Assert.Empty(data.Customers);
        Assert.Empty(data.Franchise!.Reports);
        Assert.Null(data.Franchise.Locations.Single().CustomerId);
    }

    [Fact]
    public void AnOlderCorrection_ChangesNothing()
    {
        var data = HeadOffice(Kensington());
        var books = data.Franchise!;
        HeadOfficeBooks.Receive(data, books, Corrected(49172.70m, 2), ReportDelivery.ThroughArgo, Received);

        Assert.Equal(ReceiveOutcome.Older, HeadOfficeBooks.Receive(data, books, Corrected(48172.70m, 1), ReportDelivery.File, Received));
        Assert.Equal(4272.36m, Assert.Single(data.Invoices).Total);
    }

    [Fact]
    public void Starting_GivesAStarterTemplate_ThatStoppingKeeps()
    {
        var data = HeadOffice();
        data.Franchise = null;
        data.Settings.Company.Email = "hello@kestrelsmoothiebar.ca";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "CA", AgencyId = "ca-cra", Number = "814723390RT0001", IsHome = true });

        var books = HeadOfficeBooks.Start(data, January);

        var template = books.Template;
        Assert.Equal(11, template.Accounts.Count);
        Assert.Equal([6m, 2m, 150m], template.Fees.Select(f => f.Rate));
        Assert.All(template.TaxCodes, c => Assert.Equal(13, c.Rates.Count));
        var fees = template.TaxCodes.Single(c => c.Key == FranchiseTaxCodes.Fees).Rates;
        Assert.Equal(13m, fees["ON"]);
        Assert.Equal(5m, fees["BC"]);
        Assert.Equal(14.975m, fees["QC"]);
        Assert.All(template.TaxCodes.Single(c => c.Key == FranchiseTaxCodes.GiftCards).Rates.Values, r => Assert.Equal(0m, r));
        Assert.Equal("Kestrel Franchising Inc.", template.HeadOffice.LegalName);
        Assert.Equal(["Suite 410, 88 Spadina Avenue", "Toronto ON M5V 2J4"], template.HeadOffice.Address);
        Assert.Equal("hello@kestrelsmoothiebar.ca", template.HeadOffice.ReportsEmail);
        Assert.Equal("81472 3390 RT0001", template.HeadOffice.GstNumber);
        Assert.NotEmpty(template.HeadOffice.CompanyId);

        HeadOfficeBooks.Stop(data);
        Assert.True(data.Franchise!.Off);

        Assert.Same(books, HeadOfficeBooks.Start(data, January));
        Assert.False(books.Off);
        Assert.Equal(template.Id, books.Template.Id);
    }

    [Fact]
    public void TheBrandFund_CarriesEachYearsBalanceIntoTheNext()
    {
        var (_, books, _) = Receive();
        books.Reports.Add(new ReceivedReport { Report = Report(QueenWest(), January, 52418.60m, 0m) });
        var year2026 = BrandFund.ReportFor(books, 2026);
        year2026.OpeningBalance = 5000m;
        year2026.Spending.Add(new BrandFundSpending { Purpose = "Radio", Amount = 1200m });

        var year2027 = BrandFund.ReportFor(books, 2027);
        year2027.Spending.Add(new BrandFundSpending { Purpose = "Spring menu campaign", Amount = 1500m });
        var figures = BrandFund.YearOf(books, year2027);

        Assert.Equal(3800m, year2027.OpeningBalance);
        Assert.Equal(959.73m + 1048.37m, figures.Collected);
        Assert.Equal(959.73m, figures.ByLocation[112]);
        Assert.Equal(3800m + 2008.10m - 1500m, figures.Closing);
        Assert.Null(BrandFund.Problem(year2027));
        Assert.NotNull(BrandFund.Problem(new BrandFundReport { Year = 2028 }));
    }
}
