using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.German;

public class GermanFormatTests
{
    [Fact]
    public void GermanBusinessCustomer_DefaultsToZugferd()
    {
        using var test = new GermanTestData(customerFormat: null);

        Assert.Equal(GermanEInvoiceFormat.Zugferd, GermanFormats.For(test.Data, test.Invoice));
        Assert.Equal(GermanEInvoiceFormat.Zugferd, GermanFormats.For(test.Data, test.Document()));
        Assert.Equal(GermanPdfReason.None, GermanFormats.PdfReason(test.Data, test.Data.Customers[0], test.Invoice.Total, "EUR"));
    }

    [Fact]
    public void Consumer_DefaultsToPdfOnly()
    {
        using var test = new GermanTestData(customerFormat: null);
        test.Data.Customers[0].EInvoicing!.IsConsumer = true;

        Assert.Equal(GermanEInvoiceFormat.PdfOnly, GermanFormats.For(test.Data, test.Invoice));
        Assert.Equal(GermanEInvoiceFormat.PdfOnly, GermanFormats.For(test.Data, test.Document()));
        Assert.Equal(GermanPdfReason.Consumer, GermanFormats.PdfReason(test.Data, test.Data.Customers[0], test.Invoice.Total, "EUR"));
    }

    [Fact]
    public void CustomerAbroad_DefaultsToPdfOnly()
    {
        using var test = new GermanTestData(customerFormat: null);
        test.Data.Customers[0].TaxNumber = "ATU12345678";
        test.Data.Customers[0].Address = new Address { Street = "Ring 1", City = "Wien", ZipCode = "1010", Country = "Austria" };

        Assert.Equal(GermanEInvoiceFormat.PdfOnly, GermanFormats.For(test.Data, test.Invoice));
        Assert.Equal(GermanEInvoiceFormat.PdfOnly, GermanFormats.For(test.Data, test.Document()));
        Assert.Equal(GermanPdfReason.Abroad, GermanFormats.PdfReason(test.Data, test.Data.Customers[0], test.Invoice.Total, "EUR"));
    }

    [Theory]
    [InlineData(250.00, GermanEInvoiceFormat.PdfOnly)]
    [InlineData(250.01, GermanEInvoiceFormat.Zugferd)]
    public void InvoicesUpTo250Euros_DefaultToPdfOnly(double total, GermanEInvoiceFormat expected)
    {
        using var test = new GermanTestData(customerFormat: null);
        test.Invoice.Total = (decimal)total;

        Assert.Equal(expected, GermanFormats.For(test.Data, test.Invoice));
    }

    [Fact]
    public void SmallDocument_DefaultsToPdfOnly()
    {
        using var test = new GermanTestData(customerFormat: null);
        test.Invoice.LineItems[0].UnitPrice = 50m;

        var document = test.Document();

        Assert.True(document.Totals.TaxInclusive <= GermanFormats.SmallInvoiceLimit);
        Assert.Equal(GermanEInvoiceFormat.PdfOnly, GermanFormats.For(test.Data, document));
    }

    [Fact]
    public void ChoicesOverrideTheDefault_InvoiceBeforeCustomer()
    {
        using var test = new GermanTestData(customerFormat: GermanEInvoiceFormat.XRechnungCii);
        Assert.Equal(GermanEInvoiceFormat.XRechnungCii, GermanFormats.For(test.Data, test.Invoice));

        test.Invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { GermanFormat = GermanEInvoiceFormat.XRechnungUbl };
        Assert.Equal(GermanEInvoiceFormat.XRechnungUbl, GermanFormats.For(test.Data, test.Invoice));
        Assert.Equal(GermanEInvoiceFormat.XRechnungUbl, GermanFormats.For(test.Data, test.Document()));

        test.Invoice.EInvoiceDetails.GermanFormat = GermanEInvoiceFormat.PdfOnly;
        Assert.Equal(GermanEInvoiceFormat.PdfOnly, GermanFormats.For(test.Data, test.Document()));
    }

    [Fact]
    public void CompanyDefault_IsUsedForBusinessCustomers_AndIsNeverPdfOnly()
    {
        using var test = new GermanTestData(customerFormat: null);

        test.Settings.DefaultFormat = GermanEInvoiceFormat.XRechnungUbl;
        Assert.Equal(GermanEInvoiceFormat.XRechnungUbl, GermanFormats.For(test.Data, test.Invoice));

        test.Settings.DefaultFormat = GermanEInvoiceFormat.PdfOnly;
        Assert.Equal(GermanEInvoiceFormat.Zugferd, GermanFormats.For(test.Data, test.Invoice));
    }
}

public class GermanDutyTests
{
    private static readonly DateTime In2027 = new(2027, 3, 10);
    private static readonly DateTime In2028 = new(2028, 2, 1);

    [Fact]
    public void OverTheThreshold_TheDutyStartsIn2027_OtherwiseIn2028()
    {
        using var test = new GermanTestData();

        test.Settings.TurnoverOverThreshold = true;
        Assert.Equal(new DateTime(2027, 1, 1), GermanDuty.DutyFrom(test.Data));

        test.Settings.TurnoverOverThreshold = false;
        Assert.Equal(new DateTime(2028, 1, 1), GermanDuty.DutyFrom(test.Data));
    }

    [Fact]
    public void Turnover_IsEstimatedFromTheYearsRevenueBeforeVat_AndFillsTheSetting()
    {
        using var test = new GermanTestData();
        test.Settings.TurnoverOverThreshold = null;
        test.Data.Revenues.Add(new Revenue { Id = "REV-1", Date = new DateTime(2026, 5, 1), OriginalCurrency = "EUR", Total = 595_000m, TaxAmount = 95_000m });
        test.Data.Revenues.Add(new Revenue { Id = "REV-2", Date = new DateTime(2026, 9, 1), OriginalCurrency = "EUR", Total = 357_000m, TaxAmount = 57_000m });
        test.Data.Revenues.Add(new Revenue { Id = "REV-3", Date = new DateTime(2025, 9, 1), OriginalCurrency = "EUR", Total = 900_000m, TaxAmount = 0m });

        Assert.Equal(800_000m, GermanDuty.TurnoverIn(test.Data, 2026));
        Assert.False(GermanDuty.OverThreshold(test.Data));
        Assert.True(GermanDuty.FillTurnover(test.Data));
        Assert.False(test.Settings.TurnoverOverThreshold);

        test.Data.Revenues.Add(new Revenue { Id = "REV-4", Date = new DateTime(2026, 12, 30), OriginalCurrency = "EUR", Total = 1.19m, TaxAmount = 0.19m });
        Assert.False(GermanDuty.FillTurnover(test.Data));
        test.Settings.TurnoverOverThreshold = null;
        Assert.True(GermanDuty.OverThreshold(test.Data));
    }

    [Fact]
    public void PdfOnly_ForAGermanBusiness_WarnsOnlyFromTheCompanysDate()
    {
        using var test = new GermanTestData();
        var customer = test.Data.Customers[0];

        test.Settings.TurnoverOverThreshold = true;
        Assert.True(GermanDuty.WarnsOnPdfOnly(test.Data, customer, In2027, 1200m, "EUR", GermanEInvoiceFormat.PdfOnly));
        Assert.False(GermanDuty.WarnsOnPdfOnly(test.Data, customer, new DateTime(2026, 12, 31), 1200m, "EUR", GermanEInvoiceFormat.PdfOnly));
        Assert.False(GermanDuty.WarnsOnPdfOnly(test.Data, customer, In2027, 1200m, "EUR", GermanEInvoiceFormat.Zugferd));

        test.Settings.TurnoverOverThreshold = false;
        var rule = GermanDuty.PdfOnly(test.Data, customer, In2027, 1200m, "EUR");
        Assert.Equal(GermanPdfOnlyStatus.AllowedUntil, rule.Status);
        Assert.Equal(new DateTime(2027, 12, 31), rule.LastAllowedDay);
        Assert.Equal((GermanDuty.AllowedUnderThresholdText, new DateTime(2027, 12, 31)), GermanDuty.PdfOnlyLine(test.Data, rule));
        Assert.False(GermanDuty.WarnsOnPdfOnly(test.Data, customer, In2027, 1200m, "EUR", GermanEInvoiceFormat.PdfOnly));
        Assert.True(GermanDuty.WarnsOnPdfOnly(test.Data, customer, In2028, 1200m, "EUR", GermanEInvoiceFormat.PdfOnly));
        Assert.Equal(GermanDuty.NotAllowedText, GermanDuty.PdfOnlyLine(test.Data, GermanDuty.PdfOnly(test.Data, customer, In2028, 1200m, "EUR")).Text);
    }

    [Fact]
    public void PdfOnly_NeverWarnsForConsumersSmallAmountsOrSmallBusinesses()
    {
        using var test = new GermanTestData();
        test.Settings.TurnoverOverThreshold = true;
        var customer = test.Data.Customers[0];

        Assert.False(GermanDuty.WarnsOnPdfOnly(test.Data, customer, In2028, 250m, "EUR", GermanEInvoiceFormat.PdfOnly));
        Assert.Equal(GermanDuty.SmallAmountText, GermanDuty.PdfOnlyLine(test.Data, GermanDuty.PdfOnly(test.Data, customer, In2028, 250m, "EUR")).Text);

        customer.EInvoicing!.IsConsumer = true;
        Assert.False(GermanDuty.WarnsOnPdfOnly(test.Data, customer, In2028, 1200m, "EUR", GermanEInvoiceFormat.PdfOnly));
        Assert.Equal(GermanDuty.ConsumerText, GermanDuty.PdfOnlyLine(test.Data, GermanDuty.PdfOnly(test.Data, customer, In2028, 1200m, "EUR")).Text);

        customer.EInvoicing.IsConsumer = false;
        test.Data.Settings.Company.SalesTaxRegistrations[0].FilingMethodId = "small-business";
        Assert.True(GermanDuty.IsSmallBusiness(test.Data));
        Assert.False(GermanDuty.WarnsOnPdfOnly(test.Data, customer, In2028, 1200m, "EUR", GermanEInvoiceFormat.PdfOnly));
        Assert.Equal(GermanDuty.SmallBusinessText, GermanDuty.PdfOnlyLine(test.Data, GermanDuty.PdfOnly(test.Data, customer, In2028, 1200m, "EUR")).Text);
    }

    [Fact]
    public void TaxRegistrationFilingMethod_IsReadFromTheHomeRegistration()
    {
        using var test = new GermanTestData();
        test.Data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-2", Country = "AT", IsHome = false, FilingMethodId = "small-business" });

        Assert.False(GermanDuty.IsSmallBusiness(test.Data));
    }
}
