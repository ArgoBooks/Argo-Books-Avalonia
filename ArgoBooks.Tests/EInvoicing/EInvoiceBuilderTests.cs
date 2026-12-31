using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>The EN 16931 model built from an invoice, its company and its customer, and the corrective documents built from an invoice and its new lines.</summary>
public class EInvoiceBuilderTests
{
    [Fact]
    public void TheSellerAndBuyer_ComeFromTheCompanyAndCustomer()
    {
        var d = EInvoiceTestData.GermanDocument();

        Assert.Equal(("INV-7", "380", "EUR"), (d.Number, d.TypeCode, d.Currency));
        Assert.Equal(new DateOnly(2026, 12, 31), d.DueDate);
        Assert.Equal(("Nordwind GmbH", "DE123456789", "Berlin", "10115", "DE"), (d.Seller.Name, d.Seller.VatId, d.Seller.Address.City, d.Seller.Address.PostCode, d.Seller.Address.CountryCode));
        Assert.Equal(("rechnung@nordwind.example", "EM"), (d.Seller.ElectronicAddress!.Value, d.Seller.ElectronicAddress.Scheme));
        Assert.Equal(("Kunde AG", "DE987654321", "Max Muster", false), (d.Buyer.Name, d.Buyer.VatId, d.Buyer.Contact!.Name, d.Buyer.IsConsumer));
        Assert.Equal("04011000-12345-34", d.BuyerReference);

        var payment = Assert.Single(d.PaymentInstructions);
        Assert.Equal(("58", "INV-7"), (payment.MeansCode, payment.RemittanceInformation));
        Assert.Equal(("DE89370400440532013000", "COBADEFFXXX"), (payment.CreditTransfers[0].AccountId, payment.CreditTransfers[0].ProviderId));
    }

    [Fact]
    public void Lines_CarryTheirUnitCode_TaxCategory_AndDiscount()
    {
        var d = EInvoiceTestData.GermanDocument();

        Assert.Equal(2, d.Lines.Count);
        Assert.Equal(("1", "HUR", "S", 19m, 50m, 90m), (d.Lines[0].Id, d.Lines[0].UnitCode, d.Lines[0].VatCategory, d.Lines[0].VatRate, d.Lines[0].NetPrice, d.Lines[0].NetAmount));
        Assert.Equal(10m, Assert.Single(d.Lines[0].AllowancesCharges).Amount);
        Assert.Equal(("C62", "S", 7m, 20m), (d.Lines[1].UnitCode, d.Lines[1].VatCategory, d.Lines[1].VatRate, d.Lines[1].NetAmount));
    }

    [Fact]
    public void TheDiscountAndShipping_AreSplitOverTheRates()
    {
        var d = EInvoiceTestData.GermanDocument();

        var allowances = d.AllowancesCharges.Where(a => !a.IsCharge).Select(a => (a.Amount, a.VatRate)).ToList();
        var charges = d.AllowancesCharges.Where(a => a.IsCharge).Select(a => (a.Amount, a.VatRate)).ToList();
        Assert.Equal([(8.18m, (decimal?)19m), (1.82m, 7m)], allowances);
        Assert.Equal([(4.09m, (decimal?)19m), (0.91m, 7m)], charges);
        Assert.Equal([(85.91m, 16.32m), (19.09m, 1.34m)], d.VatBreakdown.Select(v => (v.TaxableAmount, v.TaxAmount)));
        Assert.Equal((105m, 17.66m, 122.66m), (d.Totals.TaxExclusive, d.Totals.TaxTotal, d.Totals.Payable));
    }

    [Theory]
    [InlineData(EInvoiceProfile.En16931)]
    [InlineData(EInvoiceProfile.PeppolBis)]
    [InlineData(EInvoiceProfile.XRechnung)]
    [InlineData(EInvoiceProfile.ZugferdEn16931)]
    public void TheBuiltDocument_PassesTheChecks(EInvoiceProfile profile)
    {
        Assert.Empty(EInvoiceChecks.Run(EInvoiceTestData.GermanDocument(), profile));
    }

    [Fact]
    public void PricesIncludingTax_AreWorkedBackToNet_WithTheLeftoverCentInRounding()
    {
        var (data, invoice) = EInvoiceTestData.German();
        invoice.PricesIncludeTax = true;
        invoice.DiscountAmount = 0;
        invoice.ShippingAmount = 0;
        invoice.LineItems = [new LineItem { Description = "Kaffee", Quantity = 3, UnitPrice = 9.99m, TaxCodeId = "DE:standard" }];

        var d = EInvoiceBuilder.FromInvoice(data, invoice, EInvoiceTestData.Options);

        Assert.Equal((8.394958m, 25.18m), (d.Lines[0].NetPrice, d.Lines[0].NetAmount));
        Assert.Equal((4.78m, 29.96m, 0.01m, 29.97m), (d.Totals.TaxTotal, d.Totals.TaxInclusive, d.Totals.Rounding, d.Totals.Payable));
        Assert.Empty(EInvoiceChecks.Run(d, EInvoiceProfile.En16931));
    }

    [Fact]
    public void AFlatTaxAmount_IsReportedFirst()
    {
        var (data, invoice) = EInvoiceTestData.German();
        foreach (var line in invoice.LineItems)
            line.TaxCodeId = null;
        invoice.TaxIsFixed = true;
        invoice.TaxRate = 5m;

        var d = EInvoiceBuilder.FromInvoice(data, invoice, EInvoiceTestData.Options);

        Assert.Equal(EInvoiceRules.FlatTax, EInvoiceChecks.Run(d, EInvoiceProfile.En16931)[0].Code);
    }

    [Fact]
    public void AnUncodedInvoice_UsesItsOwnRate()
    {
        var (data, invoice) = EInvoiceTestData.German();
        foreach (var line in invoice.LineItems)
            line.TaxCodeId = null;
        invoice.TaxRate = 19m;

        var d = EInvoiceBuilder.FromInvoice(data, invoice, EInvoiceTestData.Options);

        Assert.All(d.Lines, l => Assert.Equal(("S", (decimal?)19m), (l.VatCategory, l.VatRate)));
        Assert.Empty(EInvoiceChecks.Run(d, EInvoiceProfile.En16931));
    }

    [Fact]
    public void AnExemptCode_GivesCategoryE_WithAReason()
    {
        var (data, invoice) = EInvoiceTestData.German();
        invoice.LineItems[1].TaxCodeId = "DE:exempt";

        var d = EInvoiceBuilder.FromInvoice(data, invoice, EInvoiceTestData.Options);

        var row = Assert.Single(d.VatBreakdown, v => v.Category == "E");
        Assert.False(string.IsNullOrWhiteSpace(row.ExemptionReason));
        Assert.Empty(EInvoiceChecks.Run(d, EInvoiceProfile.En16931));
    }

    [Fact]
    public void AMissingCustomer_IsABuildProblem()
    {
        var (data, invoice) = EInvoiceTestData.German();
        invoice.CustomerId = "nobody";

        var d = EInvoiceBuilder.FromInvoice(data, invoice, EInvoiceTestData.Options);

        Assert.Contains(d.BuildProblems, p => p.Code == EInvoiceRules.CustomerMissing);
    }

    [Fact]
    public void ARomanianInvoiceInEuros_ShowsItsVatInLei()
    {
        var (data, invoice) = EInvoiceTestData.German();
        data.Settings.Company.Country = "Romania";
        data.Settings.Company.SalesTaxRegistrations[0].Country = "RO";
        data.Settings.Company.SalesTaxRegistrations[0].AgencyId = "ro-anaf";
        data.Settings.Company.SalesTaxRegistrations[0].Number = "RO1234567";
        foreach (var line in invoice.LineItems)
            line.TaxCodeId = "RO:standard";

        var d = EInvoiceBuilder.FromInvoice(data, invoice, EInvoiceTestData.Options);

        Assert.Equal("RON", d.TaxCurrency);
        Assert.Equal(EInvoiceCalculator.Round(d.Totals.TaxTotal * 4.97m), d.Totals.TaxTotalInTaxCurrency);
    }

    [Fact]
    public void ACreditNote_HoldsWhatWasTakenOff()
    {
        var (data, invoice) = EInvoiceTestData.German();
        var before = EInvoiceBuilder.FromInvoice(data, invoice, EInvoiceTestData.Options);
        var after = invoice.LineItems.Select(l => l.Clone()).ToList();
        after[0].Quantity = 1;

        var credit = EInvoiceBuilder.FromCorrection(data, invoice, after, "381", "CN-1", new DateTime(2026, 12, 10), "Returned one hour", null, EInvoiceTestData.Options);

        Assert.Equal(("CN-1", "381", "Returned one hour"), (credit.Number, credit.TypeCode, credit.CorrectionReason));
        var line = Assert.Single(credit.Lines);
        Assert.Equal((1m, 50m, 50m), (line.Quantity, line.NetPrice, line.NetAmount));
        Assert.Equal(2m, line.Before!.Quantity);
        var preceding = Assert.Single(credit.PrecedingInvoices);
        Assert.Equal(("INV-7", (DateOnly?)new DateOnly(2026, 12, 1)), (preceding.Number, preceding.IssueDate));
        Assert.Null(credit.DueDate);
        Assert.Equal(50m, credit.Totals.TaxExclusive);
        Assert.Equal(105m, before.Totals.TaxExclusive);
        Assert.Empty(EInvoiceChecks.Run(credit, EInvoiceProfile.En16931));
    }

    [Fact]
    public void ACorrectedInvoice_HoldsTheWholeInvoiceAsItNowStands()
    {
        var (data, invoice) = EInvoiceTestData.German();
        var after = invoice.LineItems.Select(l => l.Clone()).ToList();
        after[1].UnitPrice = 25m;

        var corrected = EInvoiceBuilder.FromCorrection(data, invoice, after, "384", "INV-7-K", new DateTime(2026, 12, 10), "Wrong price", "SYS-1", EInvoiceTestData.Options);

        Assert.Equal(2, corrected.Lines.Count);
        Assert.Equal((25m, 20m), (corrected.Lines[1].NetPrice, corrected.Lines[1].Before!.NetPrice));
        Assert.Equal(new DateOnly(2027, 1, 9), corrected.DueDate);
        Assert.Equal("SYS-1", corrected.PrecedingInvoices[0].SystemId);
        Assert.Empty(EInvoiceChecks.Run(corrected, EInvoiceProfile.En16931));
    }

    [Fact]
    public void ADebitNote_HoldsWhatWasAdded()
    {
        var (data, invoice) = EInvoiceTestData.German();
        var after = invoice.LineItems.Select(l => l.Clone()).ToList();
        after[0].Quantity = 3;

        var debit = EInvoiceBuilder.FromCorrection(data, invoice, after, "383", "DN-1", new DateTime(2026, 12, 10), null, null, EInvoiceTestData.Options);

        var line = Assert.Single(debit.Lines);
        Assert.Equal((1m, 50m), (line.Quantity, line.NetAmount));
        Assert.Equal(50m, debit.Totals.TaxExclusive);
    }

    [Fact]
    public void RemovingEveryLine_CancelsTheFeesToo()
    {
        var (data, invoice) = EInvoiceTestData.German();
        var after = invoice.LineItems.Select(l => { var c = l.Clone(); c.Quantity = 0; return c; }).ToList();

        var credit = EInvoiceBuilder.FromCorrection(data, invoice, after, "381", "CN-2", new DateTime(2026, 12, 10), "Cancelled", null, EInvoiceTestData.Options);

        Assert.Equal(105m, credit.Totals.TaxExclusive);
        Assert.Equal(122.66m, credit.Totals.Payable);
    }

    [Theory]
    [InlineData("Each", null, "C62")]
    [InlineData("kg", null, "KGM")]
    [InlineData("Box", null, "XBX")]
    [InlineData("anything", null, "C62")]
    [InlineData("MTK", null, "MTK")]
    [InlineData("kg", "LTR", "LTR")]
    public void Units_MapToRecommendation20(string unit, string? saved, string expected) =>
        Assert.Equal(expected, EInvoiceBuilder.UnitCodeFor(unit, saved));

    [Theory]
    [InlineData("DE 123.456.789", "DE", "DE123456789")]
    [InlineData("123456789", "DE", "DE123456789")]
    [InlineData("094019245", "GR", "EL094019245")]
    public void VatNumbers_GetTheirPrefix(string number, string country, string expected) =>
        Assert.Equal(expected, EInvoiceBuilder.VatId(number, country));
}
