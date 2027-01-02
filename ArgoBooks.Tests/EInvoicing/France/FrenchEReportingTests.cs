using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.France.FrenchKit;

namespace ArgoBooks.Tests.EInvoicing.France;

/// <summary>What e-reporting holds for household sales and their payments, and the SIRET the French file carries.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class FrenchEReportingTests : IDisposable
{
    private const string HouseholdId = "CUS-FR-02";

    private readonly EInvoicingScope _scope = new();
    private readonly CompanyData _data = Company();

    public FrenchEReportingTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.France, true);
        _scope.Clock.Now = new DateTimeOffset(2027, 10, 20, 12, 0, 0, TimeSpan.Zero);
        _data.Customers.Add(new Customer
        {
            Id = HouseholdId, Name = "Claire Dubois", Email = "claire.dubois@example.fr",
            Address = new Address { Street = "8 rue Juiverie", ZipCode = "69005", City = "Lyon", Country = "France" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true }
        });
    }

    public void Dispose() => _scope.Dispose();

    private static readonly FrenchReportPeriod FirstTen = FrenchReportCalendar.For(FrenchVatRegime.MonthlyReal, FrenchReportKind.Transactions, new DateOnly(2027, 10, 1));
    private static readonly FrenchReportPeriod October = FrenchReportCalendar.For(FrenchVatRegime.MonthlyReal, FrenchReportKind.Payments, new DateOnly(2027, 10, 1));

    // A repair at a household: 500 € of work at 20 %, or at the rate given.
    private Invoice Household(string id, decimal rate = 20m, decimal discountPercent = 0m)
    {
        var taxable = 500m * (1 - discountPercent / 100m);
        var invoice = new Invoice
        {
            Id = id, InvoiceNumber = id, CustomerId = HouseholdId, IssueDate = new DateTime(2027, 10, 5), DueDate = new DateTime(2027, 10, 5),
            TaxRate = rate, OriginalCurrency = "EUR", Status = InvoiceStatus.Sent, Subtotal = 500m, DiscountAmount = discountPercent, DiscountIsPercent = true,
            TaxAmount = taxable * rate / 100m, Total = taxable * (1 + rate / 100m), Balance = taxable * (1 + rate / 100m),
            LineItems = [new LineItem { Description = "Réparation fuite sous évier", Quantity = 1, UnitPrice = 500m }],
            TaxParts = rate == 0 ? [] : [new RecordedTaxPart { AgencyId = "fr-dgfip", PartId = "fr-tva-normal", Name = "TVA", Percent = rate, Taxable = taxable, Amount = taxable * rate / 100m }],
            EInvoiceDetails = new InvoiceEInvoiceDetails { FranceCategory = FrenchOperationCategory.Services }
        };
        _data.Invoices.Add(invoice);
        return invoice;
    }

    private Payment Paid(Invoice invoice, decimal amount, DateTime on, bool refund = false)
    {
        var payment = new Payment { Id = "PAY-" + _data.Payments.Count, InvoiceId = invoice.Id, CustomerId = HouseholdId, Amount = amount, Date = on, IsRefund = refund, OriginalCurrency = "EUR", CreatedAt = on };
        _data.Payments.Add(payment);
        return payment;
    }

    [Fact]
    public void AnInvoiceDiscount_ComesOffTheDaysSales()
    {
        Household("FA-2027-0310", discountPercent: 10m);

        var day = Assert.Single(FrenchEReporting.Transactions(_data, FirstTen).Households);

        Assert.Equal((new DateOnly(2027, 10, 5), FrenchReportCategories.Services, 20m, 450m, 90m), (day.Day, day.Category, day.Rate, day.Net, day.Vat));
    }

    [Fact]
    public void ARefund_ComesOffTheDayItWasMade()
    {
        var invoice = Household("FA-2027-0311");
        Paid(invoice, 600m, new DateTime(2027, 10, 5));
        Paid(invoice, -120m, new DateTime(2027, 10, 8), refund: true);

        var days = FrenchEReporting.Transactions(_data, FirstTen).Households;

        Assert.Equal([(new DateOnly(2027, 10, 5), 500m, 100m), (new DateOnly(2027, 10, 8), -100m, -20m)], days.Select(d => (d.Day, d.Net, d.Vat)));
    }

    [Fact]
    public void ACreditNote_ComesOffOnce_EvenThoughItBooksAPaymentToo()
    {
        var invoice = Household("FA-2027-0312");
        var note = CorrectionNotes.StartCorrection(_data, invoice, EInvoiceCountry.France, CorrectionKind.CancelInFull, new DateTime(2027, 10, 7));
        CorrectionNotes.Issue(_data, invoice, note);
        Assert.Contains(_data.Payments, p => p.Id == note.CreditPaymentId);

        var days = FrenchEReporting.Transactions(_data, FirstTen).Households;

        Assert.Equal([(new DateOnly(2027, 10, 5), 500m, 100m), (new DateOnly(2027, 10, 7), -500m, -100m)], days.Select(d => (d.Day, d.Net, d.Vat)));
    }

    [Fact]
    public void Payments_LeaveOutWhatCarriesNoFrenchVat_AndCountRefundsOff()
    {
        var taxed = Household("FA-2027-0313");
        var untaxed = Household("FA-2027-0314", rate: 0m);
        Paid(taxed, 600m, new DateTime(2027, 10, 6));
        Paid(taxed, -60m, new DateTime(2027, 10, 9), refund: true);
        Paid(untaxed, 500m, new DateTime(2027, 10, 6));

        var report = FrenchEReporting.Payments(_data, October);

        Assert.Equal([(new DateOnly(2027, 10, 6), 20m, 600m), (new DateOnly(2027, 10, 9), 20m, -60m)], report.Households.Select(h => (h.Day, h.Rate, h.Amount)));
    }

    [Fact]
    public void UnderTheDebitsOption_NoPaymentIsReported()
    {
        Settings(_data).VatOnDebits = true;
        Paid(Household("FA-2027-0315"), 600m, new DateTime(2027, 10, 6));

        Assert.Empty(FrenchEReporting.Payments(_data, October).Households);
    }

    [Fact]
    public void AnInvoiceInASentPeriod_IsFlagged_OnlyWhenItIsInTheSales()
    {
        var household = Household("FA-2027-0316");
        Settings(_data).Reports.Add(new FrenchReportSubmission
        {
            Kind = FrenchReportKind.Transactions, From = new DateTime(2027, 10, 1), To = new DateTime(2027, 10, 10), SentAt = new DateTime(2027, 10, 11), State = FrenchReportState.Sent
        });

        Assert.Equal(FirstTen, FrenchReports.ReportedPeriod(Settings(_data), new DateOnly(2027, 10, 5)));
        Assert.Null(FrenchReports.ReportedPeriod(Settings(_data), new DateOnly(2027, 10, 15)));
        Assert.True(FrenchEReporting.IsInSales(_data, household));
        Assert.False(FrenchEReporting.IsInSales(_data, _data.Invoices.Single(i => i.Id == InvoiceId)));
    }

    [Fact]
    public void TheSiretOfEachParty_GoesInTheFileUnderScheme0009()
    {
        _data.Customers.Single(c => c.Id == HotelsId).EInvoicing!.FranceSiret = "53407219400044";
        var document = EInvoiceBuilder.FromInvoice(_data, _data.Invoices.Single(i => i.Id == InvoiceId));

        new FranceModule().Prepare(_data, document);
        var xml = Encoding.UTF8.GetString(CiiWriter.Write(document, EInvoiceProfile.ZugferdEn16931));

        Assert.Contains("<ram:GlobalID schemeID=\"0009\">91234567500017</ram:GlobalID>", xml);
        Assert.Contains("<ram:GlobalID schemeID=\"0009\">53407219400044</ram:GlobalID>", xml);
        Assert.Single(document.Seller.Identifiers, i => i.Scheme == FrenchIds.SiretScheme);
    }

    [Fact]
    public void ASiretOfAnotherCompany_IsLeftOut()
    {
        _data.Customers.Single(c => c.Id == HotelsId).EInvoicing!.FranceSiret = "91234567500017";
        var document = EInvoiceBuilder.FromInvoice(_data, _data.Invoices.Single(i => i.Id == InvoiceId));

        new FranceModule().Prepare(_data, document);

        Assert.DoesNotContain(document.Buyer.Identifiers, i => i.Scheme == FrenchIds.SiretScheme);
    }
}
