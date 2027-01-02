using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.India.IndiaSampleBooks;

namespace ArgoBooks.Tests.Services.India;

/// <summary>S8: the Indian invoice as the renderer prints it for the PDF, the email and the portal, checked against the sample invoice INV/26-27/0438.</summary>
public class IndiaInvoiceHtmlTests
{
    public static TheoryData<InvoiceTemplateType> Templates =>
    [
        InvoiceTemplateType.Professional, InvoiceTemplateType.Modern, InvoiceTemplateType.Classic,
        InvoiceTemplateType.Elegant, InvoiceTemplateType.Ribbon
    ];

    private static InvoiceTemplate Template(InvoiceTemplateType type = InvoiceTemplateType.Professional)
    {
        var template = type switch
        {
            InvoiceTemplateType.Modern => InvoiceTemplateFactory.CreateModernTemplate(),
            InvoiceTemplateType.Classic => InvoiceTemplateFactory.CreateClassicTemplate(),
            InvoiceTemplateType.Elegant => InvoiceTemplateFactory.CreateElegantTemplate(),
            InvoiceTemplateType.Ribbon => InvoiceTemplateFactory.CreateRibbonTemplate(),
            _ => InvoiceTemplateFactory.CreateProfessionalTemplate()
        };
        template.PaymentInstructions = "HDFC Bank, FC Road, Pune\nA/c 50200012345678 · IFSC HDFC0000123";
        return template;
    }

    private static string Render(CompanyData data, Invoice invoice, InvoiceTemplate? template = null, bool editable = false,
        Func<string, string, DateTime, decimal?>? rate = null) =>
        System.Net.WebUtility.HtmlDecode(new InvoiceHtmlRenderer(SalesTaxTestRules.Service("IN"), DefaultTranslationProvider.Instance, rate ?? ((_, _, _) => null))
            .RenderInvoice(invoice, template ?? Template(), data, "₹", editable));

    [Fact(DisplayName = "S8: the sample invoice prints ₹36,000 taxable, CGST and SGST of ₹3,240 each and ₹42,480 in all")]
    public void SampleInvoice_Figures()
    {
        var data = Books();

        var html = Render(data, CafeMocha(data));

        Assert.Contains(">TAX INVOICE<", html);
        Assert.Contains("ORIGINAL FOR RECIPIENT", html);
        Assert.Contains("GSTIN</span> 27AKXPD4821M1ZM", html);
        Assert.Contains("GSTIN</span> 27AAJFC8821P1ZT", html);
        Assert.Contains("Maharashtra (27)", html);
        Assert.Contains("INV/26-27/0438", html);
        Assert.Contains("21-12-2026", html);
        Assert.Contains("05-01-2027", html);
        Assert.Contains("31,860.00", html);
        Assert.Contains("7,552.00", html);
        Assert.Contains("3,068.00", html);
        Assert.Contains("36,000.00", html);
        Assert.Contains("CGST 9%", html);
        Assert.Contains("SGST 9%", html);
        Assert.Contains("3,240.00", html);
        Assert.Contains("₹42,480.00", html);
        Assert.DoesNotContain("Round off", html);
        Assert.DoesNotContain("IGST", html);
        Assert.Contains("Rupees Forty-Two Thousand Four Hundred and Eighty Only", html);
    }

    [Fact(DisplayName = "S8: the HSN table groups by code: 9401 ₹2,430 each, 9405 ₹576, 9987 ₹234, ₹6,480 of tax in all")]
    public void SampleInvoice_HsnTable()
    {
        var data = Books();

        var html = Render(data, CafeMocha(data));

        Assert.Contains("27,000.00", html);
        Assert.Contains("2,430.00", html);
        Assert.Contains("4,860.00", html);
        Assert.Contains("576.00", html);
        Assert.Contains("1,152.00", html);
        Assert.Contains("234.00", html);
        Assert.Contains("468.00", html);
        Assert.Contains("6,480.00", html);
    }

    [Fact(DisplayName = "S8: the payment box carries the bank, the UPI ID and a QR for the balance, and the signatory line")]
    public void SampleInvoice_PaymentAndSignature()
    {
        var data = Books();

        var html = Render(data, CafeMocha(data));

        Assert.Contains("A/c 50200012345678", html);
        Assert.Contains("UPI " + UpiId, html);
        Assert.Contains("Scan to pay", html);
        Assert.Contains("data:image/png;base64,", html);
        Assert.Contains("For Deshmukh Home Furnishings", html);
        Assert.Contains("Authorised Signatory", html);
    }

    [Fact(DisplayName = "S8: the QR is hidden once the invoice is paid")]
    public void Paid_HidesQr()
    {
        var data = Books();
        var invoice = CafeMocha(data);
        invoice.AmountPaid = 42_480m;
        invoice.Balance = 0;

        Assert.DoesNotContain("Scan to pay", Render(data, invoice));
    }

    [Fact(DisplayName = "The HSN table adds up to the tax rows: a stool and a lamp at ₹100.05 make CGST of ₹18.01, so 9401 takes ₹9.01 and 9405 ₹9.00")]
    public void HsnTable_AddsUpToTheTaxRows()
    {
        var data = Books();
        var invoice = Invoice("INV/26-27/0460", Cafe, 236.12m, Line(data, Stool, 1, 100.05m), Line(data, Lamp, 1, 100.05m));

        var html = Render(data, invoice);

        Assert.Matches(">CGST 9%</td><td[^>]*>18.01<", html);
        Assert.Matches(">9401</td><td[^>]*>100.05</td><td[^>]*>9%</td><td[^>]*>9.01</td><td[^>]*>9%</td><td[^>]*>9.01</td><td[^>]*>18.02<", html);
        Assert.Matches(">9405</td><td[^>]*>100.05</td><td[^>]*>9%</td><td[^>]*>9.00</td><td[^>]*>9%</td><td[^>]*>9.00</td><td[^>]*>18.00<", html);
        Assert.Matches(">Total</td><td[^>]*>200.10</td><td[^>]*></td><td[^>]*>18.01</td><td[^>]*></td><td[^>]*>18.01</td><td[^>]*>36.02<", html);
    }

    [Fact(DisplayName = "An invoice with a credit note against it prints the credit, so its rows add up to the balance due")]
    public void Credited_RowsAddUpToTheBalance()
    {
        var data = Books();
        var invoice = CafeMocha(data);
        invoice.AmountPaid = 20_000m;
        invoice.AmountCredited = 4_720m;

        var html = Render(data, invoice);

        Assert.Matches(">Amount paid</td><td[^>]*>-20,000.00<", html);
        Assert.Matches(">Credit</td><td[^>]*>-4,720.00<", html);
        Assert.Matches(">Balance due</td><td[^>]*>₹17,760.00<", html);

        invoice.AmountPaid = 0;
        var creditedOnly = Render(data, invoice);
        Assert.Matches(">Credit</td><td[^>]*>-4,720.00<", creditedOnly);
        Assert.Matches(">Balance due</td><td[^>]*>₹37,760.00<", creditedOnly);
    }

    [Fact(DisplayName = "An invoice partly written off as bad debt prints the write-off, and its balance and QR ask only for the rest")]
    public void WrittenOff_StaysOutOfTheBalanceAndQr()
    {
        var data = Books();
        var invoice = CafeMocha(data);
        invoice.AmountPaid = 20_000m;
        invoice.AmountWrittenOff = 12_480m;
        invoice.Balance = 10_000m;

        var html = Render(data, invoice);

        Assert.Matches(">Written off</td><td[^>]*>-12,480.00<", html);
        Assert.Matches(">Balance due</td><td[^>]*>₹10,000.00<", html);
        Assert.Matches("Scan to pay<br><span[^>]*>₹10,000.00</span>", html);

        invoice.AmountPaid = 0;
        invoice.Balance = 30_000m;
        var writtenOffOnly = Render(data, invoice);
        Assert.Matches(">Written off</td><td[^>]*>-12,480.00<", writtenOffOnly);
        Assert.Matches(">Balance due</td><td[^>]*>₹30,000.00<", writtenOffOnly);
    }

    [Fact(DisplayName = "S8: the template's QR setting turns it off")]
    public void QrSetting_Off()
    {
        var data = Books();
        var template = Template();
        template.ShowUpiQr = false;

        Assert.DoesNotContain("Scan to pay", Render(data, CafeMocha(data), template));
    }

    [Fact(DisplayName = "The UPI link holds the UPI ID, the company, the amount in rupees and the invoice number")]
    public void UpiLink()
    {
        Assert.Equal("upi://pay?pa=deshmukhhome@hdfcbank&pn=Deshmukh%20Home%20Furnishings&am=42480.00&cu=INR&tn=INV%2F26-27%2F0438",
            IndiaInvoiceHtml.UpiLink(UpiId, "Deshmukh Home Furnishings", 42_480m, "INV/26-27/0438"));
    }

    [Fact(DisplayName = "S8: an inter-state invoice prints one IGST 18% row: ₹21,600 on ₹1,20,000 to Karnataka")]
    public void InterState_Igst()
    {
        var data = Books();

        var html = Render(data, RaviMenon(data));

        Assert.Contains("Karnataka (29)", html);
        Assert.Contains("IGST 18%", html);
        Assert.Contains("21,600.00", html);
        Assert.Contains("1,20,000.00", html);
        Assert.Contains("₹1,41,600.00", html);
        Assert.DoesNotContain("CGST", html);
        Assert.Contains("IGST rate", html);
    }

    [Theory(DisplayName = "S8: every template prints the Indian blocks")]
    [MemberData(nameof(Templates))]
    public void EveryTemplate_PrintsIndiaBlocks(InvoiceTemplateType type)
    {
        var data = Books();

        var html = Render(data, CafeMocha(data), Template(type));

        Assert.Contains(">TAX INVOICE<", html);
        Assert.Contains("HSN/SAC", html);
        Assert.Contains("CGST 9%", html);
        Assert.Contains("Place of supply", html);
        Assert.Contains("Amount in words", html);
        Assert.Contains("Authorised Signatory", html);
        // The Ribbon template is a fixed 800-wide page with its own margins, so only the table templates widen.
        if (type != InvoiceTemplateType.Ribbon)
            Assert.Contains("width=\"700\"", html);
        Assert.DoesNotContain("{{", html);
    }

    [Fact(DisplayName = "S8: round off adds a row only when the total has paise")]
    public void RoundOff()
    {
        var data = Books();
        var curtain = Line(data, Curtain, 1, code: "IN:cgst-sgst-5");

        var rounded = Render(data, Invoice("R-1", Cafe, 1_523m, curtain));
        Assert.Contains("Round off", rounded);
        Assert.Contains("+0.50", rounded);
        Assert.Contains("₹1,523.00", rounded);

        // A total saved with its paise is what the customer owes, so it prints as saved.
        var asSaved = Render(data, Invoice("R-2", Cafe, 1_522.50m, Line(data, Curtain, 1, code: "IN:cgst-sgst-5")));
        Assert.DoesNotContain("Round off", asSaved);
        Assert.Contains("₹1,522.50", asSaved);
    }

    [Fact(DisplayName = "S8: three copies print the invoice three times with each label")]
    public void ThreeCopies()
    {
        var data = Books();
        var template = Template();
        template.CopyLabel = IndiaCopyLabel.ThreeCopies;

        var html = Render(data, CafeMocha(data), template);

        Assert.Contains("ORIGINAL FOR RECIPIENT", html);
        Assert.Contains("DUPLICATE FOR TRANSPORTER", html);
        Assert.Contains("TRIPLICATE FOR SUPPLIER", html);
        Assert.Contains("page-break-before: always", html);
    }

    [Fact(DisplayName = "S8: a composition dealer's bill of supply has no GST rows and says it cannot collect tax")]
    public void BillOfSupply()
    {
        var data = Books("composition");
        var invoice = Invoice("BOS/26-27/0001", Cafe, 36_000m,
            Line(data, Stool, 6, code: "IN:composition"), Line(data, Lamp, 2, code: "IN:composition"), Line(data, Fitting, 1, 2_600m, "IN:composition"));

        var html = Render(data, invoice);

        Assert.Contains(">BILL OF SUPPLY<", html);
        Assert.Contains("Composition taxable person, not eligible to collect tax on supplies", html);
        Assert.DoesNotContain("CGST", html);
        Assert.Contains("₹36,000.00", html);
    }

    [Fact(DisplayName = "S8: reverse charge prints Yes, leaves the GST out of the total and says the recipient pays ₹6,480")]
    public void ReverseCharge()
    {
        var data = Books();
        var invoice = Invoice("INV/26-27/0438", Cafe, 36_000m,
            Line(data, Stool, 6, code: "IN:reverse-charge-sale"), Line(data, Lamp, 2, code: "IN:reverse-charge-sale"),
            Line(data, Fitting, 1, 2_600m, "IN:reverse-charge-sale"));
        invoice.India = new InvoiceIndia { ReverseCharge = true };

        var html = Render(data, invoice);

        Assert.Matches("Reverse charge</td><td[^>]*>Yes<", html);
        Assert.Matches("GST of <span[^>]*>₹6,480.00</span> is payable by the recipient under reverse charge.", html);
        Assert.Contains("₹36,000.00", html);
    }

    [Fact(DisplayName = "S8: an export says it is under LUT, prints dollars and the total in rupees at ₹85.40")]
    public void Export()
    {
        var data = Books();
        var invoice = Invoice("INV/26-27/0470", Harbourline, 12_500m, Line(data, Table, 20, 500m, "IN:export"), Line(data, Stool, 50, 50m, "IN:export"));
        invoice.OriginalCurrency = "USD";
        invoice.IssueDate = new DateTime(2027, 1, 12);
        invoice.India = new InvoiceIndia { PortCode = "INNSA1", ShippingBillNumber = "4417823", ShippingBillDate = new DateTime(2027, 1, 14) };

        var html = Render(data, invoice, rate: (from, to, _) => from == "USD" && to == "INR" ? 85.40m : null);

        Assert.Contains(">TAX INVOICE<", html);
        Assert.Contains("Supply meant for export under LUT without payment of IGST", html);
        Assert.Contains(Lut, html);
        Assert.Contains("Outside India (96)", html);
        Assert.Contains("INNSA1", html);
        Assert.Contains("4417823 · 14-01-2027", html);
        Assert.Contains("Total (USD)", html);
        Assert.Contains("$12,500.00", html);
        Assert.Contains("Total in rupees at ₹85.40: ", html);
        Assert.Contains("₹10,67,500.00", html);
        Assert.DoesNotContain("IGST 18%", html);
    }

    [Fact(DisplayName = "S8: a business with no GST registration prints INVOICE with HSN codes, no tax rows, the words and the QR")]
    public void Unregistered()
    {
        var data = Books(registered: false);
        var invoice = Invoice("INV/26-27/0001", Cafe, 36_000m,
            Line(data, Stool, 6, code: ""), Line(data, Lamp, 2, code: ""), Line(data, Fitting, 1, 2_600m, ""));

        var html = Render(data, invoice);

        Assert.Contains(">INVOICE<", html);
        Assert.Contains("HSN/SAC", html);
        Assert.Contains("9401", html);
        Assert.DoesNotContain("CGST", html);
        Assert.Contains("Rupees Thirty-Six Thousand Only", html);
        Assert.Contains("Scan to pay", html);
    }

    [Fact(DisplayName = "S8: the e-way bill number and vehicle print in the details, and a Ship To block when goods go elsewhere")]
    public void TransportAndShipTo()
    {
        var data = Books();
        var invoice = RaviMenon(data);
        invoice.India = new InvoiceIndia
        {
            EwayBillNumber = "1412 2290 0451", VehicleNumber = "MH12CD7788",
            ShipTo = new Address { Street = "Plot 9, Whitefield", City = "Bengaluru", State = "KA", ZipCode = "560066", Country = "India" }
        };

        var html = Render(data, invoice);

        Assert.Contains("1412 2290 0451", html);
        Assert.Contains("MH12CD7788", html);
        Assert.Contains("Ship To", html);
        Assert.Contains("Plot 9, Whitefield", html);
    }

    [Fact(DisplayName = "Prices that include GST split into the taxable value and the tax")]
    public void PricesIncludeTax()
    {
        var data = Books();
        var invoice = Invoice("INV-1", Cafe, 4_720m, Line(data, Stool, 1, 4_720m));
        invoice.PricesIncludeTax = true;

        var html = Render(data, invoice);

        Assert.Contains("4,000.00", html);
        Assert.Contains("360.00", html);
        Assert.Contains("₹4,720.00", html);
    }

    [Fact(DisplayName = "A price that includes GST prints the tax the books record and adds back to the price with no round off")]
    public void PricesIncludeTax_AddBackToThePrice()
    {
        var data = Books();
        var invoice = Invoice("INV-2", Cafe, 1_450m, Line(data, Curtain, 1, code: "IN:cgst-sgst-5"));
        invoice.PricesIncludeTax = true;

        var html = Render(data, invoice);

        // ₹1,450 holds CGST and SGST of ₹34.52 each (1,450 × 2.5 / 105), leaving ₹1,380.96 taxable.
        Assert.Contains("1,380.96", html);
        Assert.Contains("34.52", html);
        Assert.DoesNotContain("1,380.95", html);
        Assert.DoesNotContain("1,449.99", html);
        Assert.DoesNotContain("Round off", html);
        Assert.Contains("₹1,450.00", html);
    }

    [Fact(DisplayName = "Several prices that include GST at one rate split the rate's tax once, and the lines add up to the taxable value")]
    public void PricesIncludeTax_SeveralLines()
    {
        var data = Books();
        var invoice = Invoice("INV-3", Cafe, 11_120m, Line(data, Chair, 1), Line(data, Stool, 1, 4_720m));
        invoice.PricesIncludeTax = true;

        var html = Render(data, invoice);

        // ₹11,120 at 18% holds CGST and SGST of ₹848.14 each, leaving ₹9,423.72 taxable: ₹5,423.72 on the chair and ₹4,000 on the stool.
        Assert.Contains("9,423.72", html);
        Assert.Contains("5,423.72", html);
        Assert.Contains("848.14", html);
        Assert.DoesNotContain("6,400.01", html);
        Assert.DoesNotContain("9,423.73", html);
        Assert.DoesNotContain("Round off", html);
        Assert.Contains("₹11,120.00", html);
    }

    [Fact(DisplayName = "A quote prints no Indian blocks")]
    public void Quote_NotIndian()
    {
        var data = Books();
        var quote = new Quote { Id = "Q-1", QuoteNumber = "Q-1", CustomerId = Cafe, IssueDate = InvoiceDate, ValidUntil = InvoiceDate.AddDays(30) };

        var html = new InvoiceHtmlRenderer(SalesTaxTestRules.Service("IN")).RenderQuote(quote, Template(), data);

        Assert.DoesNotContain("HSN/SAC", html);
    }

    [Fact(DisplayName = "S7: the editor's paper makes HSN and unit editable and outlines a missing HSN on a business's invoice")]
    public void EditablePaper()
    {
        var data = Books();
        var invoice = CafeMocha(data);
        invoice.LineItems[1].HsnCode = "";

        var html = Render(data, invoice, editable: true);

        Assert.Contains("data-field=\"hsn\" data-line-index=\"0\">9401<", html);
        Assert.Contains("data-field=\"hsn\" data-line-index=\"1\" data-missing=\"1\"", html);
        Assert.Contains("data-field=\"gstUnit\" data-line-index=\"0\">NOS<", html);
        Assert.Contains("data-gst-rate=\"18\"", html);
        Assert.Contains("data-india-out=\"total\"", html);
        Assert.Contains("data-india-out=\"tax-0-18\"", html);
    }

    [Fact(DisplayName = "The template designer previews an Indian company's template as a tax invoice, with its rounding and copy labels")]
    public void DesignerPreview()
    {
        var data = Books();
        var template = Template();
        template.CopyLabel = IndiaCopyLabel.ThreeCopies;
        var renderer = new InvoiceHtmlRenderer(SalesTaxTestRules.Service("IN"));

        var html = System.Net.WebUtility.HtmlDecode(renderer.RenderIndiaPreview(template, data)!);

        Assert.Contains(">TAX INVOICE<", html);
        Assert.Contains("TRIPLICATE FOR SUPPLIER", html);
        Assert.Contains("1,250.50", html);
        Assert.Contains("112.55", html);
        Assert.Contains("+0.40", html);
        Assert.Contains("1,476.00", html);
        Assert.Contains("Scan to pay", html);
    }

    [Fact(DisplayName = "The template designer keeps its usual preview for a company outside India")]
    public void DesignerPreview_NotIndian()
    {
        var data = Books();
        data.Settings.Company.Country = "Canada";

        Assert.Null(new InvoiceHtmlRenderer(SalesTaxTestRules.Service("IN")).RenderIndiaPreview(Template(), data));
    }

    [Fact(DisplayName = "An invoice with shipping on the whole invoice prints the standard layout, whose rows add up to what is owed")]
    public void WholeInvoiceCharges_StandardLayout()
    {
        var data = Books();
        var invoice = CafeMocha(data);
        invoice.ShippingAmount = 500m;

        var html = Render(data, invoice);

        Assert.DoesNotContain("HSN/SAC", html);
        Assert.Null(IndiaInvoices.Details(invoice, data, SalesTaxTestRules.Service("IN"), (_, _, _) => null));
    }
}
