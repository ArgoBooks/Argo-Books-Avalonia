using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// Tests for the InvoiceHtmlRenderer class.
/// </summary>
public class InvoiceHtmlRendererTests
{
    private readonly InvoiceHtmlRenderer _renderer = new();

    private static Invoice PartlyWrittenOff() => new()
    {
        Id = "INV-1", InvoiceNumber = "INV-1", CustomerId = "CUS-1",
        IssueDate = new DateTime(2026, 6, 1), DueDate = new DateTime(2026, 7, 1),
        LineItems = [new LineItem { Description = "Work", Quantity = 1, UnitPrice = 100m }],
        Subtotal = 100m, Total = 100m, AmountPaid = 30m, AmountWrittenOff = 50m, Balance = 20m
    };

    [Theory]
    [MemberData(nameof(InvoiceTaxWordingRenderTests.Templates), MemberType = typeof(InvoiceTaxWordingRenderTests))]
    public void AWriteOff_HasItsOwnRow_SoTheRowsAddUpToWhatIsStillOwed(InvoiceTemplateType type)
    {
        var template = type switch
        {
            InvoiceTemplateType.Modern => InvoiceTemplateFactory.CreateModernTemplate(),
            InvoiceTemplateType.Classic => InvoiceTemplateFactory.CreateClassicTemplate(),
            InvoiceTemplateType.Elegant => InvoiceTemplateFactory.CreateElegantTemplate(),
            InvoiceTemplateType.Ribbon => InvoiceTemplateFactory.CreateRibbonTemplate(),
            _ => InvoiceTemplateFactory.CreateProfessionalTemplate()
        };

        var html = _renderer.RenderInvoice(PartlyWrittenOff(), template, new CompanyData());

        Assert.Matches(@">Written off</(td|span)>\s*<(td|span)[^>]*>-\$50\.00<", html);
        Assert.Contains("$20.00", html);
    }

    [Fact]
    public void RenderPlainText_AWriteOff_HasItsOwnLine_AndTheBalanceDue()
    {
        var text = _renderer.RenderPlainText(PartlyWrittenOff(), InvoiceTemplateFactory.CreateProfessionalTemplate(), new CompanyData());

        Assert.Contains("Written off: -$50.00", text);
        Assert.Contains("Balance Due: $20.00", text);

        var writtenOffOnly = PartlyWrittenOff();
        writtenOffOnly.AmountPaid = 0;
        writtenOffOnly.Balance = 50m;
        Assert.Contains("Balance Due: $50.00", _renderer.RenderPlainText(writtenOffOnly, InvoiceTemplateFactory.CreateProfessionalTemplate(), new CompanyData()));
    }

    #region RenderPlainText Tests

    [Fact]
    public void RenderPlainText_WithInvoice_ReturnsNonEmptyString()
    {
        var invoice = new Invoice
        {
            Id = "INV-001",
            InvoiceNumber = "INV-001",
            CustomerId = "CUS-001",
            Total = 100.00m
        };
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var companyData = new CompanyData();

        var result = _renderer.RenderPlainText(invoice, template, companyData);

        Assert.False(string.IsNullOrEmpty(result));
    }

    [Fact]
    public void RenderPlainText_ContainsInvoiceNumber()
    {
        var invoice = new Invoice
        {
            Id = "INV-001",
            InvoiceNumber = "INV-001",
            CustomerId = "CUS-001",
            Total = 50.00m
        };
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var companyData = new CompanyData();

        var result = _renderer.RenderPlainText(invoice, template, companyData);

        Assert.Contains("INV-001", result);
    }

    // The stored total includes shipping and the HTML shows a shipping row, so the plain-text totals block has to as well.
    [Fact]
    public void RenderPlainText_WithShipping_ShowsAShippingLine()
    {
        var invoice = new Invoice
        {
            Id = "INV-002",
            InvoiceNumber = "INV-002",
            CustomerId = "CUS-001",
            Subtotal = 100.00m,
            ShippingAmount = 20.00m,
            Total = 120.00m,
            LineItems = { new LineItem { Description = "Widget", Quantity = 1, UnitPrice = 100.00m } }
        };
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var companyData = new CompanyData();

        var result = _renderer.RenderPlainText(invoice, template, companyData);

        // Otherwise the customer sees "Subtotal: $100.00 ... TOTAL: $120.00" with an unexplained $20.
        Assert.Contains("Shipping", result);
    }

    // A fixed-amount tax stores the dollar figure in TaxRate; the plain-text path unconditionally
    // prints "(TaxRate%)", labelling a $50 flat tax as "(50%)". Regression test for that bug.
    [Fact]
    public void RenderPlainText_WithFixedTax_DoesNotLabelItAsAPercentage()
    {
        var invoice = new Invoice
        {
            Id = "INV-003",
            InvoiceNumber = "INV-003",
            CustomerId = "CUS-001",
            Subtotal = 100.00m,
            TaxIsFixed = true,
            TaxRate = 50.00m,
            TaxAmount = 50.00m,
            Total = 150.00m,
            LineItems = { new LineItem { Description = "Widget", Quantity = 1, UnitPrice = 100.00m } }
        };
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var companyData = new CompanyData();

        var result = _renderer.RenderPlainText(invoice, template, companyData);

        // A fixed tax must not be labelled with "%". This invoice has no percent discount/fee, so any
        // "%" in the output is the mislabelled fixed tax.
        Assert.DoesNotContain("%", result);
    }

    #endregion

    #region RenderInvoice Tests

    [Fact]
    public void RenderInvoice_ReturnsHtml()
    {
        var invoice = new Invoice
        {
            Id = "INV-001",
            InvoiceNumber = "INV-001",
            CustomerId = "CUS-001",
            Total = 100.00m
        };
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var companyData = new CompanyData();

        var result = _renderer.RenderInvoice(invoice, template, companyData);

        Assert.False(string.IsNullOrEmpty(result));
        Assert.Contains("<", result); // Should contain HTML tags
    }

    #endregion

    #region Unit of measure

    private static Invoice InvoiceWithUnit(string unit) => new()
    {
        Id = "INV-001",
        InvoiceNumber = "INV-001",
        CustomerId = "CUS-001",
        LineItems = [new LineItem { Description = "Sand", Quantity = 17500.50m, UnitPrice = 1m, Unit = unit }],
        Total = 17500.50m
    };

    [Fact]
    public void RenderInvoice_WithAUnit_PrintsItBesideTheQuantity()
    {
        var result = _renderer.RenderInvoice(
            InvoiceWithUnit("kg"), InvoiceTemplateFactory.CreateProfessionalTemplate(), new CompanyData());

        Assert.Contains("17500.50</span> kg", result);
    }

    [Fact]
    public void RenderInvoice_WithEach_PrintsTheQuantityAlone()
    {
        var result = _renderer.RenderInvoice(
            InvoiceWithUnit("Each"), InvoiceTemplateFactory.CreateProfessionalTemplate(), new CompanyData());

        Assert.Contains("17500.50", result);
        Assert.DoesNotContain("Each", result);
        Assert.DoesNotContain("QuantityUnit", result);
    }

    [Fact]
    public void RenderInvoice_WithNoUnit_LeavesNoPlaceholderBehind()
    {
        var result = _renderer.RenderInvoice(
            InvoiceWithUnit(string.Empty), InvoiceTemplateFactory.CreateProfessionalTemplate(), new CompanyData());

        Assert.DoesNotContain("QuantityUnit", result);
    }

    [Fact]
    public void RenderPlainText_WithAUnit_PrintsItBesideTheQuantity()
    {
        var result = _renderer.RenderPlainText(
            InvoiceWithUnit("kg"), InvoiceTemplateFactory.CreateProfessionalTemplate(), new CompanyData());

        Assert.Contains("17500.50 kg x", result);
    }

    /// <summary>
    /// A quantity is read against the price beside it, so what it prints has to be what the amount
    /// was worked out from. Printing 17500.5 for a figure entered as 17500.50 is what started this.
    /// </summary>
    [Theory]
    [InlineData("17500.50", "17500.50")]
    [InlineData("17500.555", "17500.555")]
    [InlineData("17500.5555", "17500.556")]
    [InlineData("2", "2")]
    [InlineData("0.25", "0.25")]
    [InlineData("12.0", "12")]
    public void RenderInvoice_PrintsTheQuantityToTwoPlacesOnlyWhenItHasAFraction(string stored, string printed)
    {
        var invoice = new Invoice
        {
            Id = "INV-001",
            InvoiceNumber = "INV-001",
            CustomerId = "CUS-001",
            LineItems = [new LineItem { Description = "Sand", Quantity = decimal.Parse(stored, CultureInfo.InvariantCulture), UnitPrice = 1m }]
        };

        var result = _renderer.RenderInvoice(
            invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), new CompanyData());

        Assert.Contains($">{printed}</span>", result);
    }

    #endregion

    #region RenderPreview Tests

    [Fact]
    public void RenderPreview_ReturnsHtml()
    {
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        var companySettings = new CompanySettings();

        var result = _renderer.RenderPreview(template, companySettings, false);

        Assert.False(string.IsNullOrEmpty(result));
        Assert.Contains("<", result);
    }

    #endregion
}

/// <summary>How a document with tax codes words its tax: a line per part, the notes its codes need, included tax and the business's registration numbers.</summary>
public class InvoiceTaxWordingRenderTests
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

    private static readonly Lazy<SalesTaxRulesService> Rules = new(() => SalesTaxTestRules.Service("CA", "GB", "GH"));

    private static InvoiceHtmlRenderer Renderer(SalesTaxRulesService? rules = null) => new(rules ?? Rules.Value);

    private static CompanyData Company(string country, string? province, string agencyId, string? number = null)
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Maple Works";
        data.Settings.Company.Address = "1 High Street";
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = SalesTaxRegistrations.CountryOf(agencyId) ?? "ZZ", AgencyId = agencyId, IsHome = true,
            Frequency = SalesTaxFrequency.Quarterly, Number = number
        });
        return data;
    }

    private static Invoice Coded(string codeId, decimal price, decimal tax, params RecordedTaxPart[] parts) => new()
    {
        Id = "INV-1",
        InvoiceNumber = "INV-1",
        IssueDate = new DateTime(2026, 6, 1),
        DueDate = new DateTime(2026, 7, 1),
        LineItems = [new LineItem { Description = "Work", Quantity = 1, UnitPrice = price, TaxCodeId = codeId }],
        Subtotal = price,
        TaxAmount = tax,
        TaxParts = [.. parts],
        Total = price + tax,
        Balance = price + tax
    };

    private static RecordedTaxPart Part(string partId, string name, decimal percent, decimal taxable, decimal amount) =>
        new() { AgencyId = "x", PartId = partId, Name = name, Percent = percent, Taxable = taxable, Amount = amount };

    [Theory]
    [MemberData(nameof(Templates))]
    public void AQuebecInvoice_RendersALinePerPart(InvoiceTemplateType type)
    {
        var data = Company("Canada", "QC", "ca-rq");
        var invoice = Coded("CA:gst-qst", 100m, 14.98m,
            Part("ca-gst", "GST", 5m, 100m, 5.00m), Part("ca-qst", "QST", 9.975m, 100m, 9.98m));

        var html = Renderer().RenderInvoice(invoice, Template(type), data);

        Assert.Contains("GST 5%", html);
        Assert.Contains("QST 9.975%", html);
        Assert.Contains("$5.00", html);
        Assert.Contains("$9.98", html);
        Assert.DoesNotContain("data-total=\"tax\"", html);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void AReverseChargeSale_RendersTheCodesNote_AndNoTaxLine(InvoiceTemplateType type)
    {
        var data = Company("Zedland", null, "zz-tax");
        var invoice = Coded("ZZ:reverse-charge-sale", 100m, 0m);
        invoice.PricesIncludeTax = true;

        var html = Renderer().RenderInvoice(invoice, Template(type), data);

        Assert.Contains(">Reverse charge<", html);
        Assert.DoesNotContain("data-total=\"tax\"", html);
        Assert.DoesNotContain("data-out=\"taxPart\"", html);
        Assert.DoesNotContain("Prices include tax.", html);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void AReverseChargeCodeWithNoNote_RendersTheStandardSentence(InvoiceTemplateType type)
    {
        var zz = SalesTaxTestRules.Fixture("ZZ");
        zz.Code("reverse-charge-sale")!.InvoiceNote = null;
        var data = Company("Zedland", null, "zz-tax");

        var html = Renderer(SalesTaxTestRules.With(zz)).RenderInvoice(Coded("ZZ:reverse-charge-sale", 100m, 0m), Template(type), data);

        Assert.Contains("Reverse charge: the customer accounts for the tax.", html);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void GoodsSoldToABusinessInAnotherEuCountry_PrintTheIntraEuExemption(InvoiceTemplateType type)
    {
        var rules = SalesTaxTestRules.Service("EU", "DE", "FR");
        var data = Company("Germany", null, "de-fa");
        data.Customers.Add(new ArgoBooks.Core.Models.Entities.Customer
        {
            Id = "CUS-FR", Name = "Atelier Lyon", Address = new Address { Country = "France" }, TaxNumber = "FR12345678901"
        });
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        var codeId = chooser.ForSale(new SaleContext(new DateTime(2026, 6, 1), "CUS-FR", null, false)).CodeId!;
        var invoice = Coded(codeId, 100m, 0m);
        invoice.CustomerId = "CUS-FR";

        var html = Renderer(rules).RenderInvoice(invoice, Template(type), data);

        Assert.Contains("innergemeinschaftliche Lieferung", html);
        Assert.DoesNotContain("Ausfuhrlieferung", html);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void AZeroRatedSaleWithANote_RendersTheNote_AndNoTaxLine(InvoiceTemplateType type)
    {
        var zz = SalesTaxTestRules.Fixture("ZZ");
        zz.Code("zero")!.InvoiceNote = "Zero-rated supply";
        var data = Company("Zedland", null, "zz-tax");

        var html = Renderer(SalesTaxTestRules.With(zz)).RenderInvoice(Coded("ZZ:zero", 100m, 0m), Template(type), data);

        Assert.Contains("Zero-rated supply", html);
        Assert.DoesNotContain("data-total=\"tax\"", html);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void ATaxIncludedUkInvoice_RendersTheSentence_WithTheNetAndTaxPerRate(InvoiceTemplateType type)
    {
        var data = Company("United Kingdom", null, "gb-hmrc");
        var invoice = Coded("GB:standard", 120m, 20m, Part("gb-vat", "VAT", 20m, 100m, 20.00m));
        invoice.PricesIncludeTax = true;
        invoice.Total = 120m;
        invoice.Balance = 120m;

        var html = System.Net.WebUtility.HtmlDecode(Renderer().RenderInvoice(invoice, Template(type), data, "£"));

        Assert.Contains("Prices include tax.", html);
        Assert.Matches(">VAT 20%</td><td[^>]*>£100.00</td><td[^>]*>£20.00</td>", html);
        Assert.DoesNotContain("data-out=\"taxPart\"", html);
        Assert.DoesNotContain("data-total=\"tax\"", html);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void TheRegistrationNumbers_AreUnderTheBusinessAddress(InvoiceTemplateType type)
    {
        var data = Company("United Kingdom", null, "gb-hmrc", "GB 123 4567 89");
        var invoice = Coded("GB:standard", 100m, 20m, Part("gb-vat", "VAT", 20m, 100m, 20.00m));

        var html = Renderer().RenderInvoice(invoice, Template(type), data, "£");

        var number = html.IndexOf("VAT registration number: GB 123 4567 89", StringComparison.Ordinal);
        Assert.True(number > html.IndexOf("1 High Street", StringComparison.Ordinal), "The number is printed after the address.");
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void AGhanaSale_LeavesOutTheLevyAtZero_WhileOtherPartsChargeTax(InvoiceTemplateType type)
    {
        var data = Company("Ghana", null, "gh-gra");
        var invoice = Coded("GH:standard", 100m, 20m,
            Part("gh-vat", "VAT", 15m, 100m, 15.00m), Part("gh-nhil", "NHIL", 2.5m, 100m, 2.50m),
            Part("gh-getfund", "GETFund Levy", 2.5m, 100m, 2.50m), Part("gh-covid", "COVID-19 Health Recovery Levy", 0m, 100m, 0m));

        var html = Renderer().RenderInvoice(invoice, Template(type), data, "GH₵");

        Assert.Contains("VAT 15%", html);
        Assert.Contains("NHIL 2.5%", html);
        Assert.Contains("GETFund Levy 2.5%", html);
        Assert.DoesNotContain("COVID", html);
    }

    [Theory]
    [MemberData(nameof(Templates))]
    public void AnUnhealedDocument_RendersAsBefore(InvoiceTemplateType type)
    {
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", IssueDate = new DateTime(2026, 6, 1), DueDate = new DateTime(2026, 7, 1),
            LineItems = [new LineItem { Description = "Work", Quantity = 1, UnitPrice = 100m }],
            Subtotal = 100m, TaxRate = 13m, TaxAmount = 13m, Total = 113m, Balance = 113m
        };
        var registered = Company("Canada", "ON", "ca-cra", "123456789RT0001");
        var unregistered = Company("Canada", "ON", "ca-cra");

        var html = Renderer().RenderInvoice(invoice, Template(type), registered);

        Assert.Equal(Renderer().RenderInvoice(invoice, Template(type), unregistered), html);
        Assert.Contains("GST/HST", html);
        Assert.Contains("(13%)", html);
        Assert.DoesNotContain("123456789RT0001", html);
    }

    [Fact]
    public void TheNumberLines_NameEachAgencyOnce_AndSkipRegistrationsWithNoNumber()
    {
        var data = Company("Canada", "QC", "ca-cra", "123456789RT0001");
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-2", Country = "CA", AgencyId = "ca-rq", Number = "1234567890TQ0001" });
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-3", Country = "CA", AgencyId = "ca-bc" });

        Assert.Equal(["Canada Revenue Agency: 123456789RT0001", "Revenu Québec: 1234567890TQ0001"],
            SalesTaxRegistrations.NumberLines(data, Rules.Value));
    }

    [Fact]
    public void APurchaseOrder_WithARegistrationNumber_StillRendersAPdf()
    {
        var data = Company("United Kingdom", null, "gb-hmrc", "GB 123 4567 89");
        var order = new ArgoBooks.Core.Models.Inventory.PurchaseOrder
        {
            Id = "PO-1", PoNumber = "PO-1", OrderDate = new DateTime(2026, 6, 1), ExpectedDeliveryDate = new DateTime(2026, 6, 8),
            Subtotal = 10m, Total = 10m, OriginalCurrency = "GBP"
        };

        var pdf = ArgoBooks.Core.Services.PurchaseOrders.PurchaseOrderPdfRenderer.Render(order, data, preparedInLine: true, Rules.Value);

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void ThePlainText_CarriesTheNoteTheIncludedTaxAndTheNumber()
    {
        var data = Company("United Kingdom", null, "gb-hmrc", "GB 123 4567 89");
        var invoice = Coded("GB:standard", 120m, 20m, Part("gb-vat", "VAT", 20m, 100m, 20.00m));
        invoice.PricesIncludeTax = true;
        invoice.Total = 120m;

        var text = Renderer().RenderPlainText(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "£");

        Assert.Contains("Prices include tax.", text);
        Assert.Contains("VAT 20%: Net £100.00, VAT £20.00", text);
        Assert.Contains("VAT registration number: GB 123 4567 89", text);

        var reverse = Renderer().RenderPlainText(Coded("ZZ:reverse-charge-sale", 100m, 0m),
            InvoiceTemplateFactory.CreateProfessionalTemplate(), Company("Zedland", null, "zz-tax"));
        Assert.Contains("Reverse charge", reverse);
    }
}
