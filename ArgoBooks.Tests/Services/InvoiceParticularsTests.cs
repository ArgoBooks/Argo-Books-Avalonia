using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The particulars a country's law adds to a printed invoice: titles, tax numbers, rates per line, the tax summary, the supply date, tax in the seller's currency and legal wording.</summary>
public class InvoiceParticularsTests
{
    public static TheoryData<InvoiceTemplateType> Templates =>
    [
        InvoiceTemplateType.Professional, InvoiceTemplateType.Modern, InvoiceTemplateType.Classic,
        InvoiceTemplateType.Elegant, InvoiceTemplateType.Ribbon
    ];

    private static InvoiceTemplate Template(InvoiceTemplateType type) => type switch
    {
        InvoiceTemplateType.Modern => InvoiceTemplateFactory.CreateModernTemplate(),
        InvoiceTemplateType.Classic => InvoiceTemplateFactory.CreateClassicTemplate(),
        InvoiceTemplateType.Elegant => InvoiceTemplateFactory.CreateElegantTemplate(),
        InvoiceTemplateType.Ribbon => InvoiceTemplateFactory.CreateRibbonTemplate(),
        _ => InvoiceTemplateFactory.CreateProfessionalTemplate()
    };

    private static InvoiceHtmlRenderer Renderer(SalesTaxRulesService rules, Func<string, string, DateTime, decimal?>? rate = null) =>
        new(rules, DefaultTranslationProvider.Instance, rate ?? ((_, _, _) => null));

    private static string Decoded(string html) => System.Net.WebUtility.HtmlDecode(html);

    private static CompanyData Company(string country, string agencyId, bool registered = true, string? number = null)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Northwind";
        data.Settings.Company.Country = country;
        if (registered)
        {
            data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
            {
                Id = "REG-1", Country = SalesTaxRegistrations.CountryOf(agencyId) ?? "ZZ", AgencyId = agencyId, IsHome = true,
                Frequency = SalesTaxFrequency.Quarterly, Number = number
            });
        }
        return data;
    }

    private static Customer AddCustomer(CompanyData data, string? taxNumber = null, string? companyName = null, string country = "Zedland")
    {
        var customer = new Customer
        {
            Id = "CUS-1", Name = "Ana Weber", CompanyName = companyName, TaxNumber = taxNumber,
            Address = new Address { Country = country }
        };
        data.Customers.Add(customer);
        return customer;
    }

    private static Invoice Invoice(params LineItem[] lines)
    {
        var subtotal = lines.Sum(l => l.Subtotal);
        return new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1",
            IssueDate = new DateTime(2027, 3, 15), DueDate = new DateTime(2027, 4, 15),
            LineItems = [.. lines], Subtotal = subtotal, Total = subtotal, Balance = subtotal, OriginalCurrency = "EUR"
        };
    }

    private static LineItem Line(string codeId, decimal price, string description = "Work") =>
        new() { Description = description, Quantity = 1, UnitPrice = price, TaxCodeId = codeId };

    private static RecordedTaxPart Vat(decimal taxable, decimal amount, decimal percent = 20m) =>
        new() { AgencyId = "zz-tax", PartId = "zz-vat", Name = "VAT", Percent = percent, Taxable = taxable, Amount = amount };

    private static SalesTaxRules Zedland(Action<SalesTaxRules>? change = null)
    {
        var zz = SalesTaxTestRules.Fixture("ZZ");
        change?.Invoke(zz);
        return zz;
    }

    // ---- Title ----

    [Theory]
    [MemberData(nameof(Templates))]
    public void ARegisteredSeller_GetsTheLawsTitle_InTheTemplatesCasing(InvoiceTemplateType type)
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].InvoiceTitle = "Tax Invoice"));
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data, "ZZ123");
        var template = Template(type);

        var html = Renderer(rules).RenderInvoice(Invoice(Line("ZZ:standard", 100m)), template, data);

        var expected = template.HeaderText == template.HeaderText.ToUpperInvariant() ? "TAX INVOICE" : "Tax Invoice";
        Assert.Contains($">{expected}<", html);
    }

    [Fact]
    public void AHeadingTheOwnerTyped_IsKept()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].InvoiceTitle = "Tax Invoice"));
        var data = Company("Zedland", "zz-tax");
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        template.HeaderText = "BILL";

        var html = Renderer(rules).RenderInvoice(Invoice(Line("ZZ:standard", 100m)), template, data);

        Assert.Contains(">BILL<", html);
        Assert.DoesNotContain("TAX INVOICE", html);
    }

    [Fact]
    public void AnUnregisteredSeller_KeepsThePlainHeading()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].InvoiceTitle = "Tax Invoice"));
        var data = Company("Zedland", "zz-tax", registered: false);

        var html = Renderer(rules).RenderInvoice(Invoice(Line("ZZ:none", 100m)), InvoiceTemplateFactory.CreateProfessionalTemplate(), data);

        Assert.Contains(">INVOICE<", html);
    }

    [Fact]
    public void ACustomerWithNoTaxNumber_GetsTheConsumerTitle()
    {
        var rules = SalesTaxTestRules.With(Zedland(z =>
        {
            z.Agencies[0].InvoiceTitle = "Tax Invoice";
            z.Agencies[0].ConsumerInvoiceTitle = "Simplified Tax Invoice";
        }));
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data);

        var html = Renderer(rules).RenderInvoice(Invoice(Line("ZZ:standard", 100m)), InvoiceTemplateFactory.CreateModernTemplate(), data);

        Assert.Contains(">Simplified Tax Invoice<", html);
    }

    [Theory]
    [InlineData("regular", "IN:cgst-sgst-18", "IN:cgst-sgst-18", "TAX INVOICE")]
    [InlineData("regular", "IN:books-exempt", "IN:exempt", "BILL OF SUPPLY")]
    [InlineData("regular", "IN:cgst-sgst-18", "IN:books-exempt", "TAX INVOICE")]
    [InlineData("regular", "IN:export", "IN:export", "TAX INVOICE")]
    [InlineData("composition", "IN:composition", "IN:composition", "BILL OF SUPPLY")]
    [InlineData("composition", "IN:cgst-sgst-18", "", "BILL OF SUPPLY")]
    public void AnIndianSeller_GetsTaxInvoiceOrBillOfSupply(string method, string first, string second, string expected)
    {
        var rules = SalesTaxTestRules.Service("IN");
        var data = Company("India", "in-gst");
        data.Settings.Company.SalesTaxRegistrations[0].FilingMethodId = method;
        AddCustomer(data, "27BKLPS3344E1Z8", "Sai Kirana Stores", "India");

        var html = Renderer(rules).RenderInvoice(Invoice(Line(first, 100m), Line(second, 50m)), InvoiceTemplateFactory.CreateProfessionalTemplate(), data);

        Assert.Contains($">{expected}<", html);
    }

    [Fact]
    public void AQuote_KeepsTheQuoteHeading()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].InvoiceTitle = "Tax Invoice"));
        var data = Company("Zedland", "zz-tax");
        var quote = new Quote { Id = "Q-1", QuoteNumber = "Q-1", IssueDate = new DateTime(2027, 3, 15), ValidUntil = new DateTime(2027, 4, 15) };

        var html = Renderer(rules).RenderQuote(quote, InvoiceTemplateFactory.CreateProfessionalTemplate(), data);

        Assert.Contains(">QUOTE<", html);
        Assert.DoesNotContain("TAX INVOICE", html);
    }

    // ---- Customer's name and number ----

    [Theory]
    [MemberData(nameof(Templates))]
    public void TheCustomersCompanyAndTaxNumber_Print_UnderTheLabelTheCountryUses(InvoiceTemplateType type)
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].NumberFormats = [new NumberFormatRule { Format = "VAT No.: {number}" }]));
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data, "ZZ987654", "Weber Holz GmbH");

        var html = Decoded(Renderer(rules).RenderInvoice(Invoice(Line("ZZ:standard", 100m)), Template(type), data));

        Assert.Contains("Weber Holz GmbH", html);
        Assert.Contains("VAT No.: ZZ987654", html);
    }

    [Fact]
    public void ACountryInABlocThatNamesNoLabel_PrintsVatNumber()
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data, "ZZ987654");

        var html = Renderer(rules).RenderInvoice(Invoice(Line("ZZ:standard", 100m)), InvoiceTemplateFactory.CreateClassicTemplate(), data);

        Assert.Contains("VAT number: ZZ987654", html);
    }

    [Fact]
    public void ACustomerWithNoNumberOrCompany_PrintsNeither()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].NumberFormats = [new NumberFormatRule { Format = "VAT No.: {number}" }]));
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data);

        var html = Renderer(rules).RenderInvoice(Invoice(Line("ZZ:standard", 100m)), InvoiceTemplateFactory.CreateClassicTemplate(), data);

        Assert.DoesNotContain("VAT No.", html);
        Assert.DoesNotContain("{{", html);
    }

    [Fact]
    public void AFormatForOneBusinessType_IsNotUsedForTheCustomer()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].NumberFormats =
        [
            new NumberFormatRule { Format = "Register, no. {number}", BusinessTypes = ["Corporation"] },
            new NumberFormatRule { Format = "No. {number}" }
        ]));
        var data = Company("Zedland", "zz-tax");

        Assert.Equal("No. 123", InvoiceParticulars.CustomerNumberLine(data, AddCustomer(data, " 123 "), rules));
    }

    [Fact]
    public void ACustomerAbroad_GetsItsOwnCountrysLabel_NotTheSellers()
    {
        var yland = SalesTaxTestRules.Fixture("ZY");
        yland.Agencies[0].NumberFormats = [new NumberFormatRule { Format = "{number} MOMS" }];
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].NumberFormats = [new NumberFormatRule { Format = "VAT No.: {number}" }]), yland);
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data, "ZY555", country: "Yland");

        var html = Decoded(Renderer(rules).RenderInvoice(Invoice(Line("ZZ:standard", 100m)), InvoiceTemplateFactory.CreateClassicTemplate(), data));

        Assert.Contains("ZY555 MOMS", html);
        Assert.DoesNotContain("VAT No.", html);
    }

    [Theory]
    [InlineData("Atlantis", "Tax number: AT1")]
    [InlineData("Yland", "VAT number: AT1")]
    public void ACustomerWhoseCountryNamesNoLabel_GetsAPlainOne(string country, string expected)
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].NumberFormats = [new NumberFormatRule { Format = "VAT No.: {number}" }]),
            SalesTaxTestRules.Fixture("ZY"), SalesTaxTestRules.Fixture("ZB"));
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data, "AT1", country: country);

        var html = Decoded(Renderer(rules).RenderInvoice(Invoice(Line("ZZ:standard", 100m)), InvoiceTemplateFactory.CreateClassicTemplate(), data));

        Assert.Contains(expected, html);
        Assert.DoesNotContain("VAT No.", html);
    }

    [Fact]
    public void ACustomerWithNoCountry_IsTakenAsDomestic()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].NumberFormats = [new NumberFormatRule { Format = "VAT No.: {number}" }]));
        var data = Company("Zedland", "zz-tax");

        Assert.Equal("VAT No.: ZZ1", InvoiceParticulars.CustomerNumberLine(data, AddCustomer(data, "ZZ1", country: ""), rules));
    }

    // ---- Rates per line and the summary ----

    [Theory]
    [MemberData(nameof(Templates))]
    public void AMixedInvoice_PrintsEachLinesRate_AndTheNetAndTaxPerRate(InvoiceTemplateType type)
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data);
        var invoice = Invoice(Line("ZZ:standard", 100m, "Chairs"), Line("ZZ:zero", 50m, "Books"));
        invoice.TaxParts = [Vat(100m, 20m)];
        invoice.TaxAmount = 20m;
        invoice.Total = invoice.Balance = 170m;

        var html = Decoded(Renderer(rules).RenderInvoice(invoice, Template(type), data, "€"));

        Assert.Contains("Tax %", html);
        Assert.Contains(">20%<", html);
        Assert.Contains(">0%<", html);
        Assert.Contains(">Rate<", html);
        Assert.Contains(">Net<", html);
        Assert.Matches(">VAT 20%</td><td[^>]*>€100.00</td><td[^>]*>€20.00</td>", html);
        Assert.Matches(">0%</td><td[^>]*>€50.00</td><td[^>]*>€0.00</td>", html);
    }

    [Fact]
    public void ASingleRateInvoice_PrintsNoSummary_SinceTheTotalsAlreadyStateIt()
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        var invoice = Invoice(Line("ZZ:standard", 100m));
        invoice.TaxParts = [Vat(100m, 20m)];
        invoice.TaxAmount = 20m;

        var html = Renderer(rules).RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€");

        Assert.Contains(">20%<", html);
        Assert.DoesNotContain(">Net<", html);
    }

    [Fact]
    public void PricesHoldingTheTax_PrintTheNetAmountInTheSummary()
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        var invoice = Invoice(Line("ZZ:standard", 120m));
        invoice.PricesIncludeTax = true;
        invoice.TaxParts = [Vat(100m, 20m)];
        invoice.TaxAmount = 20m;

        var html = Decoded(Renderer(rules).RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€"));

        Assert.Contains("Prices include tax.", html);
        Assert.Matches(">VAT 20%</td><td[^>]*>€100.00</td>", html);
    }

    [Fact]
    public void AnOutOfScopeLine_LeavesItsRateBlank_AndItsNetStillCounts()
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        var invoice = Invoice(Line("ZZ:standard", 100m, "Chairs"), Line("ZZ:zero", 50m, "Books"), Line("ZZ:none", 30m, "Advice abroad"));
        invoice.TaxParts = [Vat(100m, 20m)];
        invoice.TaxAmount = 20m;

        var html = Decoded(Renderer(rules).RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€"));

        Assert.DoesNotContain("Exempt", html);
        Assert.Matches(">Outside the scope of tax</td><td[^>]*>€30.00</td><td[^>]*>€0.00</td>", html);
    }

    [Fact]
    public void ALineWithTwoTaxes_LeavesTheSummaryOff_SinceItsNetWouldCountTwice()
    {
        var rules = SalesTaxTestRules.With(Zedland(z =>
        {
            z.Parts.Add(new TaxPartRule { Id = "zz-city", Name = "City tax", AgencyId = "zz-tax", Rates = [new DatedRate { From = new DateTime(2020, 1, 1), Percent = 2m }] });
            z.Codes.Add(new TaxCodeRule { Id = "both", Name = "VAT and city tax", Treatment = TaxTreatment.Standard, Parts = [new CodePartRule { PartId = "zz-vat" }, new CodePartRule { PartId = "zz-city" }] });
        }));
        var data = Company("Zedland", "zz-tax");
        var invoice = Invoice(Line("ZZ:both", 100m), Line("ZZ:zero", 50m));
        invoice.TaxParts = [Vat(100m, 20m), new RecordedTaxPart { AgencyId = "zz-tax", PartId = "zz-city", Name = "City tax", Percent = 2m, Taxable = 100m, Amount = 2m }];
        invoice.TaxAmount = 22m;

        var html = Decoded(Renderer(rules).RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€"));

        Assert.DoesNotContain(">Net<", html);
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    public void ACanadianOrUsInvoice_HeadsTheRateColumnTax(string country)
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company(country, "zz-tax");
        var invoice = Invoice(Line("ZZ:standard", 100m), Line("ZZ:zero", 50m));
        invoice.TaxParts = [Vat(100m, 20m)];
        invoice.TaxAmount = 20m;

        var html = Decoded(Renderer(rules).RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "$"));

        Assert.Contains(">Tax %<", html);
        Assert.DoesNotContain("GST/HST", html);
        Assert.DoesNotContain("Sales Tax %", html);
    }

    [Fact]
    public void ABusinessWithNoRegistration_PrintsNoRateColumn()
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax", registered: false);

        var html = Renderer(rules).RenderInvoice(Invoice(Line("ZZ:none", 100m)), InvoiceTemplateFactory.CreateProfessionalTemplate(), data);

        Assert.DoesNotContain("Tax %", html);
    }

    // ---- Supply date ----

    [Theory]
    [MemberData(nameof(Templates))]
    public void ASupplyDateOtherThanTheIssueDate_Prints(InvoiceTemplateType type)
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        var invoice = Invoice(Line("ZZ:standard", 100m));
        invoice.SupplyDate = new DateTime(2027, 2, 26);

        var html = Renderer(rules).RenderInvoice(invoice, Template(type), data);

        Assert.Contains("Date of supply", html);
        Assert.Contains("February 26, 2027", html);
    }

    [Fact]
    public void ASupplyDateOnTheIssueDate_DoesNotPrint_ButTheEditorOffersIt()
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        var invoice = Invoice(Line("ZZ:standard", 100m));
        invoice.SupplyDate = invoice.IssueDate;
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();

        Assert.DoesNotContain("Date of supply", Renderer(rules).RenderInvoice(invoice, template, data));
        Assert.Contains("data-field=\"supplyDate\"", Renderer(rules).RenderInvoice(invoice, template, data, editable: true));
    }

    [Fact]
    public void AQuote_HasNoSupplyDate()
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        var quote = new Quote { Id = "Q-1", QuoteNumber = "Q-1", IssueDate = new DateTime(2027, 3, 15), ValidUntil = new DateTime(2027, 4, 15) };

        Assert.DoesNotContain("Date of supply", Renderer(rules).RenderQuote(quote, InvoiceTemplateFactory.CreateProfessionalTemplate(), data));
    }

    // ---- Tax in the seller's currency ----

    [Fact]
    public void AForeignCurrencyInvoice_ShowsTheTaxInTheSellersCurrency_AtTheRateTheLawNames()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].HomeCurrencyTax = new HomeCurrencyTaxRule { RateDay = HomeCurrencyTaxRule.LastWorkingDayBefore }));
        var data = Company("Zedland", "zz-tax");
        var invoice = Invoice(Line("ZZ:standard", 100m));
        invoice.OriginalCurrency = "USD";
        invoice.IssueDate = new DateTime(2027, 3, 15); // a Monday, so the rate is the previous Friday's
        invoice.TaxParts = [Vat(100m, 20m)];
        invoice.TaxAmount = 20m;
        DateTime? asked = null;

        var html = Decoded(Renderer(rules, (from, to, date) =>
        {
            asked = date;
            return from == "USD" && to == "EUR" ? 0.9123m : null;
        }).RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "$"));

        Assert.Equal(new DateTime(2027, 3, 12), asked);
        Assert.Contains("Tax in EUR: €18.25 EUR", html);
        Assert.Contains("Exchange rate on March 12, 2027: 1 USD = 0.9123 EUR", html);
    }

    [Fact]
    public void AnInvoiceInTheSellersOwnCurrency_ShowsNoConversion()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].HomeCurrencyTax = new HomeCurrencyTaxRule()));
        var data = Company("Zedland", "zz-tax");
        var invoice = Invoice(Line("ZZ:standard", 100m));
        invoice.TaxParts = [Vat(100m, 20m)];
        invoice.TaxAmount = 20m;

        var html = Renderer(rules, (_, _, _) => 1.1m).RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€");

        Assert.DoesNotContain("Exchange rate on", html);
    }

    [Fact]
    public void ARateNotFetchedYet_LeavesTheLineOff()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].HomeCurrencyTax = new HomeCurrencyTaxRule()));
        var data = Company("Zedland", "zz-tax");
        var invoice = Invoice(Line("ZZ:standard", 100m));
        invoice.OriginalCurrency = "USD";
        invoice.TaxParts = [Vat(100m, 20m)];
        invoice.TaxAmount = 20m;

        var html = Renderer(rules).RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "$");

        Assert.DoesNotContain("Tax in EUR", html);
    }

    [Theory]
    [InlineData("2027-03-15", HomeCurrencyTaxRule.TaxPoint, "2027-03-15")]
    [InlineData("2027-03-15", HomeCurrencyTaxRule.DayBefore, "2027-03-14")]
    [InlineData("2027-03-15", HomeCurrencyTaxRule.LastWorkingDayBefore, "2027-03-12")]
    [InlineData("2027-03-17", HomeCurrencyTaxRule.LastWorkingDayBefore, "2027-03-16")]
    public void TheRateDay_CountsFromTheTaxPoint(string taxPoint, string rule, string expected)
    {
        Assert.Equal(DateTime.Parse(expected), InvoiceParticulars.RateDate(DateTime.Parse(taxPoint), rule));
    }

    [Fact]
    public void TheTaxPoint_IsTheSupplyDate_UnlessTheInvoiceComesFirst()
    {
        var invoice = Invoice();
        invoice.IssueDate = new DateTime(2027, 3, 15);
        invoice.SupplyDate = new DateTime(2027, 3, 10);
        Assert.Equal(new DateTime(2027, 3, 10), InvoiceParticulars.TaxPoint(invoice));

        invoice.SupplyDate = new DateTime(2027, 3, 20);
        Assert.Equal(new DateTime(2027, 3, 15), InvoiceParticulars.TaxPoint(invoice));
    }

    [Fact]
    public void ASupplyBeforeARateChange_IsChargedAndConvertedAtTheSupplyDate()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].HomeCurrencyTax = new HomeCurrencyTaxRule { RateDay = HomeCurrencyTaxRule.DayBefore }));
        var data = Company("Zedland", "zz-tax");
        var invoice = Invoice(Line("ZZ:standard", 100m), Line("ZZ:zero", 50m));
        invoice.OriginalCurrency = "USD";
        invoice.IssueDate = new DateTime(2027, 7, 5);
        invoice.SupplyDate = new DateTime(2027, 6, 20);
        DateTime? asked = null;

        InvoiceMath.RecomputeCodedTax(invoice, new TaxCodeCatalog(data, rules));
        var html = Decoded(Renderer(rules, (_, _, date) =>
        {
            asked = date;
            return 0.5m;
        }).RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "$"));

        Assert.Equal(20m, invoice.TaxAmount);
        Assert.Contains(">20%<", html);
        Assert.Equal(new DateTime(2027, 6, 19), asked);
    }

    // ---- Legal wording ----

    [Fact]
    public void ARegistrationOnCashBasis_PrintsTheMethodsWording()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.FilingMethods[0].CashBasisNote = "Cash accounting"));
        var data = Company("Zedland", "zz-tax");
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var invoice = Invoice(Line("ZZ:standard", 100m));

        Assert.DoesNotContain("Cash accounting", Renderer(rules).RenderInvoice(invoice, template, data));

        data.Settings.Company.SalesTaxRegistrations[0].CashBasis = true;
        Assert.Contains("Cash accounting", Renderer(rules).RenderInvoice(invoice, template, data));
    }

    [Fact]
    public void TheCountrysBusinessWording_PrintsOnlyForABusinessCustomer()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.BusinessInvoiceNote = "Late payment costs 40 crowns."));
        var data = Company("Zedland", "zz-tax", registered: false);
        var customer = AddCustomer(data);
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var invoice = Invoice(Line("ZZ:none", 100m));

        Assert.DoesNotContain("Late payment", Renderer(rules).RenderInvoice(invoice, template, data));

        customer.CompanyName = "Weber Holz GmbH";
        Assert.Contains("Late payment costs 40 crowns.", Renderer(rules).RenderInvoice(invoice, template, data));
    }

    [Fact]
    public void ThePlainText_CarriesTheNewParticulars()
    {
        var rules = SalesTaxTestRules.With(Zedland(z =>
        {
            z.Agencies[0].InvoiceTitle = "Tax Invoice";
            z.Agencies[0].NumberFormats = [new NumberFormatRule { Format = "VAT No.: {number}" }];
            z.Agencies[0].HomeCurrencyTax = new HomeCurrencyTaxRule();
        }));
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data, "ZZ987654", "Weber Holz GmbH");
        var invoice = Invoice(Line("ZZ:standard", 100m, "Chairs"), Line("ZZ:zero", 50m, "Books"));
        invoice.OriginalCurrency = "USD";
        invoice.SupplyDate = new DateTime(2027, 3, 1);
        invoice.TaxParts = [Vat(100m, 20m)];
        invoice.TaxAmount = 20m;

        var text = Renderer(rules, (_, _, _) => 0.5m).RenderPlainText(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "$");

        Assert.StartsWith("TAX INVOICE", text);
        Assert.Contains("Date of supply: March 1, 2027", text);
        Assert.Contains("Weber Holz GmbH", text);
        Assert.Contains("VAT No.: ZZ987654", text);
        Assert.Contains("(Tax 20%)", text);
        Assert.Contains("VAT 20%: Net $100.00, Tax $20.00", text);
        Assert.Contains("Tax in EUR: €10.00 EUR", text);
    }

    // ---- One language ----

    private sealed class MarkingTranslator : ITranslationProvider
    {
        public string Translate(string text) => $"[{text}]";
    }

    private static (Invoice Invoice, CompanyData Data) InvoiceWithEveryTaxPhrase()
    {
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data, "ZZ987654", country: "Atlantis");
        var invoice = Invoice(Line("ZZ:standard", 100m, "Chairs"), Line("ZZ:zero", 50m, "Books"), Line("ZZ:none", 30m, "Advice abroad"));
        invoice.OriginalCurrency = "USD";
        invoice.SupplyDate = new DateTime(2027, 3, 1);
        invoice.TaxParts = [Vat(100m, 20m)];
        invoice.TaxAmount = 20m;
        return (invoice, data);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void ARendererGivenNoTranslations_PrintsTheTaxWordingInEnglish_LikeTheTemplatesOwnLabels(InvoiceTemplateType type)
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].HomeCurrencyTax = new HomeCurrencyTaxRule()));
        var (invoice, data) = InvoiceWithEveryTaxPhrase();

        var html = Decoded(new InvoiceHtmlRenderer(rules, exchangeRate: (_, _, _) => 0.5m).RenderInvoice(invoice, Template(type), data, "$"));

        Assert.Contains("Date of supply", html);
        Assert.Contains("March 1, 2027", html);
        Assert.Contains("Tax number: ZZ987654", html);
        Assert.Contains(">Rate<", html);
        Assert.Contains(">Net<", html);
        Assert.Contains(">Outside the scope of tax<", html);
        Assert.Contains("Tax in EUR: €10.00 EUR", html);
        Assert.Contains("Exchange rate on March 1, 2027", html);
    }

    [Fact]
    public void TheTaxWording_ComesFromTheTranslationsTheRendererIsGiven()
    {
        var rules = SalesTaxTestRules.With(Zedland(z => z.Agencies[0].HomeCurrencyTax = new HomeCurrencyTaxRule()));
        var (invoice, data) = InvoiceWithEveryTaxPhrase();
        var renderer = new InvoiceHtmlRenderer(rules, new MarkingTranslator(), (_, _, _) => 0.5m);

        var html = Decoded(renderer.RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "$"));
        var text = renderer.RenderPlainText(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "$");

        foreach (var printed in new[] { html, text })
        {
            Assert.Contains("[Date of supply]", printed);
            Assert.Contains("[Tax number]: ZZ987654", printed);
            Assert.Contains("[Net]", printed);
            Assert.Contains("[Outside the scope of tax]", printed);
            Assert.Contains("[Tax in EUR]", printed);
            Assert.Contains("[Exchange rate on March 1, 2027]", printed);
        }
        Assert.Contains(">[Rate]<", html);
    }

    // ---- Prices including tax ----

    [Fact]
    public void ANewDocumentForABusiness_StartsWithPricesBeforeTax()
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        var customer = AddCustomer(data);
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);

        Assert.True(chooser.PricesIncludeTaxByDefault("CUS-1"));
        Assert.True(chooser.PricesIncludeTaxByDefault(null));

        customer.TaxNumber = "ZZ987654";
        Assert.False(chooser.PricesIncludeTaxByDefault("CUS-1"));

        customer.TaxNumber = null;
        customer.CompanyName = "Weber Holz GmbH";
        Assert.False(chooser.PricesIncludeTaxByDefault("CUS-1"));
    }

    [Fact]
    public void ATaxNumberNoBlocMemberCouldIssue_DoesNotMakeTheCustomerABusiness()
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        var customer = AddCustomer(data, "n/a");

        Assert.False(InvoiceParticulars.IsBusiness(customer, rules));

        customer.TaxNumber = "ZZ987654";
        Assert.True(InvoiceParticulars.IsBusiness(customer, rules));
    }

    [Fact]
    public void AnInvoiceBuiltForABusiness_ChargesTaxOnTop()
    {
        var rules = SalesTaxTestRules.With(Zedland());
        var data = Company("Zedland", "zz-tax");
        AddCustomer(data, "ZZ987654", country: "Zedland");

        var invoice = InvoiceSendService.BuildNew(data, rules, new NewInvoiceRequest("CUS-1", new DateTime(2027, 3, 15), new DateTime(2027, 4, 15),
            [new LineItem { Description = "Chairs", Quantity = 1, UnitPrice = 100m }], null));

        Assert.False(invoice.PricesIncludeTax);
        Assert.Equal(120m, invoice.Total);
    }

    // ---- The rules file checks ----

    [Fact]
    public void TheValidator_RefusesAnUnknownRateDay_AndACashNoteWithoutCashBasis()
    {
        var zz = Zedland(z =>
        {
            z.Agencies[0].HomeCurrencyTax = new HomeCurrencyTaxRule { RateDay = "tomorrow" };
            z.FilingMethods[1].CashBasisNote = "Cash accounting";
            z.Agencies[0].ConsumerInvoiceTitle = "Simplified";
        });

        var problems = SalesTaxRulesValidator.Validate(zz);

        Assert.Contains(problems, p => p.Contains("home currency rate day"));
        Assert.Contains(problems, p => p.Contains("cash basis note"));
        Assert.Contains(problems, p => p.Contains("consumer invoice title"));
    }

    // ---- Countries' own rules ----

    private static readonly Lazy<SalesTaxRulesService> Countries = new(() =>
        SalesTaxTestRules.Service("PL", "AU", "DE", "SA", "NL", "FR", "HU", "GB", "SK"));

    private static RecordedTaxPart Charged(string agencyId, string name, decimal percent, decimal taxable, decimal amount) =>
        new() { AgencyId = agencyId, PartId = agencyId + "-part", Name = name, Percent = percent, Taxable = taxable, Amount = amount };

    [Fact]
    public void APolishInvoiceInEuros_ShowsTheVatInZloty_AtTheRateOfTheWorkingDayBefore()
    {
        var data = Company("Poland", "pl-ksa");
        var invoice = Invoice(Line("PL:standard", 100m));
        invoice.OriginalCurrency = "EUR";
        invoice.TaxParts = [Charged("pl-ksa", "VAT", 23m, 100m, 23m)];
        invoice.TaxAmount = 23m;
        DateTime? asked = null;

        var html = Decoded(Renderer(Countries.Value, (from, to, date) =>
        {
            asked = date;
            return from == "EUR" && to == "PLN" ? 4.2817m : null;
        }).RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€"));

        // Art. 31a ustawy o VAT: the NBP rate of the last working day before the tax point, here Friday 12 March.
        Assert.Equal(new DateTime(2027, 3, 12), asked);
        Assert.Contains("98.48 PLN", html);
        Assert.Contains("Exchange rate on March 12, 2027: 1 EUR = 4.2817 PLN", html);
    }

    [Fact]
    public void ASlovakInvoiceInDollars_TakesTheRateOfTheDayBefore()
    {
        var data = Company("Slovakia", "sk-fs");
        var invoice = Invoice(Line("SK:standard", 100m));
        invoice.OriginalCurrency = "USD";
        invoice.TaxParts = [Charged("sk-fs", "VAT", 23m, 100m, 23m)];
        invoice.TaxAmount = 23m;
        DateTime? asked = null;

        Renderer(Countries.Value, (_, _, date) => { asked = date; return 0.9m; })
            .RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "$");

        Assert.Equal(new DateTime(2027, 3, 14), asked);
    }

    [Fact]
    public void ABritishInvoiceInEuros_ShowsTheVatInSterling()
    {
        var data = Company("United Kingdom", "gb-hmrc");
        var invoice = Invoice(Line("GB:standard", 100m));
        invoice.TaxParts = [Charged("gb-hmrc", "VAT", 20m, 100m, 20m)];
        invoice.TaxAmount = 20m;

        var html = Decoded(Renderer(Countries.Value, (_, _, _) => 0.85m)
            .RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€"));

        Assert.Contains("VAT in GBP: £17.00 GBP", html);
    }

    [Fact]
    public void AnAustralianRegisteredSeller_GetsATaxInvoice_WithItsAbn()
    {
        var data = Company("Australia", "au-ato", number: "51 824 753 556");
        AddCustomer(data, "53 004 085 616", "Harbour Pty Ltd", "Australia");

        var html = Renderer(Countries.Value).RenderInvoice(Invoice(Line("AU:gst", 100m)), InvoiceTemplateFactory.CreateProfessionalTemplate(), data);

        Assert.Contains(">TAX INVOICE<", html);
        Assert.Contains("ABN 51 824 753 556", html);
        Assert.Contains("ABN 53 004 085 616", html);
    }

    [Fact]
    public void ASaudiSaleToAConsumer_IsASimplifiedTaxInvoice()
    {
        var data = Company("Saudi Arabia", "sa-zatca");
        var customer = AddCustomer(data, country: "Saudi Arabia");
        var template = InvoiceTemplateFactory.CreateModernTemplate();

        Assert.Contains("فاتورة ضريبية مبسطة / Simplified Tax Invoice", Renderer(Countries.Value).RenderInvoice(Invoice(Line("SA:standard", 100m)), template, data));

        customer.TaxNumber = "300000000000003";
        var business = Renderer(Countries.Value).RenderInvoice(Invoice(Line("SA:standard", 100m)), template, data);
        Assert.Contains(">فاتورة ضريبية / Tax Invoice<", business);
        Assert.Contains("VAT registration number: 300000000000003", business);
    }

    [Fact]
    public void AGermanReverseChargeSale_PrintsTheWordingAndTheCustomersVatNumber()
    {
        var data = Company("Germany", "de-fa");
        AddCustomer(data, "FR40303265045", "Société Durand SARL", "France");

        var html = Decoded(Renderer(Countries.Value).RenderInvoice(Invoice(Line("DE:reverse-charge-sale", 100m)), InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€"));

        Assert.Contains("Steuerschuldnerschaft des Leistungsempfängers", html);
        Assert.Contains("Société Durand SARL", html);
        Assert.Contains("FR40303265045", html);
        Assert.Contains("Reverse charge", html);
    }

    [Fact]
    public void ADutchSmallBusinessInvoice_PrintsTheSchemeAndNoVatColumn()
    {
        var data = Company("Netherlands", "nl-bd");

        var html = Renderer(Countries.Value).RenderInvoice(Invoice(Line("NL:kor", 100m)), InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€");

        Assert.Contains("Kleineondernemersregeling (KOR) toegepast", html);
        Assert.DoesNotContain("VAT %", html);
    }

    [Fact]
    public void AHungarianRegistrationOnCashBasis_PrintsPenzforgalmiElszamolas()
    {
        var data = Company("Hungary", "hu-nav");
        data.Settings.Company.SalesTaxRegistrations[0].CashBasis = true;

        var html = Decoded(Renderer(Countries.Value).RenderInvoice(Invoice(Line("HU:standard", 100m)), InvoiceTemplateFactory.CreateProfessionalTemplate(), data));

        Assert.Contains("pénzforgalmi elszámolás", html);
    }

    [Fact]
    public void AFrenchInvoiceToABusiness_StatesTheLatePaymentTerms()
    {
        var data = Company("France", "fr-dgfip");
        var customer = AddCustomer(data, country: "France");
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var invoice = Invoice(Line("FR:standard", 100m));

        Assert.DoesNotContain("indemnité forfaitaire", Decoded(Renderer(Countries.Value).RenderInvoice(invoice, template, data, "€")));

        customer.TaxNumber = "FR40303265045";
        var html = Decoded(Renderer(Countries.Value).RenderInvoice(invoice, template, data, "€"));
        Assert.Contains("majoré de 10 points", html);
        Assert.Contains("indemnité forfaitaire pour frais de recouvrement de 40 €", html);
        Assert.Contains("Escompte pour paiement anticipé : néant.", html);
    }

    // Each wording is the one the country's law or tax authority names, from the source listed in its rules file.
    [Theory]
    [InlineData("SE", "export", "Undantag från skatteplikt enligt 10 kap. 64 § mervärdesskattelagen")]
    [InlineData("PT", "exempt-healthcare", "Isento artigo 9.º, n.º 1 do CIVA")]
    [InlineData("SK", "exempt", "Dodanie je oslobodené od dane")]
    [InlineData("GR", "reverse-charge-sale", "Αντίστροφη επιβάρυνση")]
    [InlineData("HU", "small-business", "Alanyi adómentes (Áfa tv. 187. §)")]
    [InlineData("MT", "groceries", "Exempt with credit supply – Fifth Schedule, Part One, item 9, VAT Act (Cap. 406)")]
    [InlineData("FR", "healthcare", "Exonération de TVA, art. 261-4-1° du CGI")]
    [InlineData("NL", "kor", "Kleineondernemersregeling (KOR) toegepast")]
    [InlineData("FR", "franchise", "TVA non applicable, art. 293 B du CGI")]
    [InlineData("BE", "small-business", "Régime particulier de la franchise de taxe / Bijzondere vrijstellingsregeling van belasting")]
    [InlineData("GR", "small-business", "χωρίς φόρο προστιθέμενης αξίας-απαλλαγή μικρών επιχειρήσεων")]
    [InlineData("LU", "franchise", "TVA non applicable – Article 57bis de la loi modifiée du 12 février 1979")]
    [InlineData("PT", "small-business", "IVA - regime de isenção")]
    [InlineData("IT", "forfettario", "Operazione senza applicazione dell'IVA, regime forfetario (artt. 232-243 D.Lgs. 117/2026)")]
    public void ExemptAndExportCodes_CarryTheLawsWording(string cc, string codeId, string expected)
    {
        Assert.Equal(expected, SalesTaxTestRules.Load(cc).Code(codeId)!.InvoiceNote);
    }

    [Theory]
    [InlineData("PL", HomeCurrencyTaxRule.LastWorkingDayBefore)]
    [InlineData("SK", HomeCurrencyTaxRule.DayBefore)]
    [InlineData("CZ", HomeCurrencyTaxRule.TaxPoint)]
    [InlineData("HU", HomeCurrencyTaxRule.TaxPoint)]
    [InlineData("RO", HomeCurrencyTaxRule.TaxPoint)]
    [InlineData("LT", HomeCurrencyTaxRule.TaxPoint)]
    [InlineData("GB", HomeCurrencyTaxRule.TaxPoint)]
    [InlineData("AE", HomeCurrencyTaxRule.TaxPoint)]
    [InlineData("SA", HomeCurrencyTaxRule.TaxPoint)]
    [InlineData("SE", HomeCurrencyTaxRule.TaxPoint)]
    [InlineData("HR", HomeCurrencyTaxRule.TaxPoint)]
    public void ForeignCurrencyInvoices_ShowTheTaxInTheHomeCurrency(string cc, string rateDay)
    {
        Assert.Equal(rateDay, SalesTaxTestRules.Load(cc).Agencies[0].HomeCurrencyTax?.RateDay);
    }

    [Theory]
    [InlineData("AU", "Tax Invoice")]
    [InlineData("SG", "Tax Invoice")]
    [InlineData("AE", "Tax Invoice")]
    [InlineData("BW", "Tax Invoice")]
    [InlineData("IN", "Tax Invoice")]
    [InlineData("TH", "ใบกำกับภาษี / Tax Invoice")]
    [InlineData("SA", "فاتورة ضريبية / Tax Invoice")]
    public void RegisteredSellers_TakeTheLawsTitle(string cc, string title)
    {
        Assert.Equal(title, SalesTaxTestRules.Load(cc).Agencies[0].InvoiceTitle);
    }
}
