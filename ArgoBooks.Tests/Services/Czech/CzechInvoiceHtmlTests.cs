using System.Net;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.Czech;

/// <summary>Tests that print a Czech invoice run one at a time, because they turn on the Czech pack switch every test reads.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class CzechInvoicePrintCollection
{
    public const string Name = "CzechInvoicePrint";
}

/// <summary>A Czech invoice as the renderer prints it for the PDF, the email and the portal, checked against invoice 2027041 of the approved screens.</summary>
[Collection(CzechInvoicePrintCollection.Name)]
public sealed class CzechInvoiceHtmlTests : IDisposable
{
    private const string Sp = "\u00A0";
    private readonly bool _ready = CzechPack.Ready;

    public CzechInvoiceHtmlTests() => CzechPack.Ready = true;

    public void Dispose() => CzechPack.Ready = _ready;

    private static CompanyData Books(bool payer)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Jana Dvořáková";
        company.Country = "Czechia";
        company.City = "Brno";
        company.Address = "Údolní 53";
        company.PostalCode = "602 00";
        company.Czech = new CompanyCzech { Ico = "08763453", RegisterEntry = CzechIds.TradeRegisterEntry, BankAccount = "19-2000145399/0800" };
        data.Settings.Localization.Currency = "CZK";
        if (payer)
            company.SalesTaxRegistrations.Add(new TaxRegistration
            {
                Id = "REG-CZ", Country = "CZ", AgencyId = CzechIds.VatAgencyId, IsHome = true, Number = "CZ8857121009",
                Frequency = SalesTaxFrequency.Monthly
            });
        data.Customers.Add(new Customer
        {
            Id = "CUS-CZ-1", Name = "Pekárna U Mlýna s.r.o.", TaxNumber = "CZ27049183",
            Address = new Address { Street = "Mlýnská 12", City = "Brno", ZipCode = "602 00", Country = "Czechia" },
            EInvoicing = new CustomerEInvoiceDetails { LegalId = "27049183" }
        });
        data.Customers.Add(new Customer
        {
            Id = "CUS-DE-1", Name = "Bäckerei Krause GmbH", TaxNumber = "DE811907980",
            Address = new Address { Street = "Hauptstraße 5", City = "Dresden", ZipCode = "01067", Country = "Germany" }
        });
        return data;
    }

    // Invoice 2027041: a logo for CZK 12,500 and six hours of artwork at CZK 950, CZK 18,200 before any VAT.
    private static Invoice Shopfront(bool payer, string currency = "CZK", decimal discount = 0, string? code = null, string customer = "CUS-CZ-1")
    {
        code ??= payer ? "CZ:standard" : "CZ:none";
        var invoice = new Invoice
        {
            Id = "INV-CZ-2027041", InvoiceNumber = "2027041", CustomerId = customer,
            IssueDate = new DateTime(2027, 11, 8), DueDate = new DateTime(2027, 11, 22), OriginalCurrency = currency,
            LineItems =
            [
                new LineItem { Description = "Shop front logo", Quantity = 1, UnitPrice = 12_500, TaxCodeId = code },
                new LineItem { Description = "Price card artwork", Quantity = 6, UnitPrice = 950, Unit = "hr", TaxCodeId = code }
            ]
        };
        var subtotal = InvoiceMath.Subtotal(invoice.LineItems);
        var taxable = subtotal - discount;
        var taxed = payer && code == "CZ:standard";
        var tax = taxed ? Math.Round(taxable * 0.21m, 2) : 0m;
        invoice.Subtotal = subtotal;
        invoice.DiscountAmount = discount;
        invoice.TaxRate = taxed ? 21 : 0;
        invoice.TaxAmount = tax;
        invoice.TaxParts = taxed
            ? [new RecordedTaxPart { AgencyId = CzechIds.VatAgencyId, PartId = "cz-vat", Name = "VAT", Percent = 21, Taxable = taxable, Amount = tax }]
            : [];
        invoice.Total = taxable + tax;
        invoice.Balance = invoice.Total;
        return invoice;
    }

    private static string Render(CompanyData data, Invoice invoice, InvoiceTemplate? template = null, Func<string, string, DateTime, decimal?>? rate = null) =>
        WebUtility.HtmlDecode(new InvoiceHtmlRenderer(SalesTaxTestRules.Service("CZ"), DefaultTranslationProvider.Instance, rate ?? ((_, _, _) => null))
            .RenderInvoice(invoice, template ?? InvoiceTemplateFactory.CreateProfessionalTemplate(), data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency)));

    // The templates name their parts in English comments, which the customer never sees.
    private static string Visible(string html) => Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);

    [Fact(DisplayName = "A business that is not a VAT payer prints a Czech invoice with its IČO, registered office, register entry and \"Nejsem plátce DPH\"")]
    public void NonPayer_PrintsTheCivilCodeParticulars()
    {
        var html = Render(Books(payer: false), Shopfront(payer: false));

        Assert.Contains("<html lang=\"cs\">", html);
        Assert.Contains("FAKTURA", html);
        Assert.DoesNotContain("INVOICE", html);
        Assert.Contains("Číslo faktury", html);
        Assert.Contains(">Odběratel<", html);
        Assert.Contains("Datum vystavení", html);
        Assert.Contains("Datum splatnosti", html);
        Assert.Contains("08.11.2027", html);
        Assert.Contains("22.11.2027", html);
        Assert.Contains("IČO: 08763453", html);
        Assert.DoesNotContain("DIČ: CZ8857121009", html);
        Assert.Contains("Údolní 53", html);
        Assert.Contains("602 00 Brno", html);
        Assert.Contains(CzechIds.TradeRegisterEntry, html);
        Assert.Contains("Nejsem plátce DPH.", html);
        Assert.Contains("IČO: 27049183 • DIČ: CZ27049183", html);
        Assert.Contains($"12{Sp}500,00{Sp}Kč", html);
        Assert.Contains($"18{Sp}200,00{Sp}Kč", html);
        Assert.Contains("6</span> hod", html);
        Assert.DoesNotContain("Bill To", Visible(html));
        Assert.DoesNotContain("18,200.00", html);
    }

    [Fact(DisplayName = "A Czech invoice names Czechia in Czech and gives the line descriptions a third of the table")]
    public void CzechInvoice_NamesTheCountryInCzech_AndWidensDescriptions()
    {
        var html = Render(Books(payer: true), Shopfront(payer: true));

        Assert.DoesNotContain("Czechia", Visible(html));
        Assert.Contains("Mlýnská 12<br>Brno<br>602 00<br>" + CzechInvoiceHtml.CountryName, html);
        Assert.Contains("td:has(> span[data-field=\"description\"]) { width: 34%; }", html);
    }

    [Fact(DisplayName = "A VAT payer's invoice prints both DIČ, the rate and the VAT, and leaves out \"Nejsem plátce DPH\"")]
    public void Payer_PrintsTheVatActParticulars()
    {
        var html = Render(Books(payer: true), Shopfront(payer: true));

        Assert.Contains("FAKTURA", html);
        Assert.Contains("IČO: 08763453 • DIČ: CZ8857121009", html);
        Assert.Contains("IČO: 27049183 • DIČ: CZ27049183", html);
        Assert.DoesNotContain("Nejsem plátce DPH", html);
        Assert.Contains(CzechIds.TradeRegisterEntry, html);
        Assert.Contains($">DPH 21{Sp}%<", html);
        Assert.Contains($"3{Sp}822,00{Sp}Kč", html);
        Assert.Contains($"22{Sp}022,00{Sp}Kč", html);
        Assert.Contains("Mezisoučet", html);
        Assert.Contains("K úhradě", html);
    }

    [Fact(DisplayName = "The QR Platba box names the account, the variable symbol and the amount in Czech, written the Czech way")]
    public void PaymentBox_IsCzech()
    {
        var html = Render(Books(payer: true), Shopfront(payer: true));

        Assert.Contains("Číslo účtu", html);
        Assert.Contains("19-2000145399/0800", html);
        Assert.Contains("Variabilní symbol", html);
        Assert.Contains("2027041", html);
        Assert.Contains("Částka k úhradě", html);
        Assert.Contains("alt=\"QR Platba\"", html);
        Assert.DoesNotContain("22,022.00 CZK", html);
    }

    [Fact(DisplayName = "A payer's supply date prints as the date of the taxable supply only when it differs from the issue date")]
    public void Payer_SupplyDate()
    {
        var data = Books(payer: true);
        var same = Shopfront(payer: true);
        same.SupplyDate = same.IssueDate;
        var later = Shopfront(payer: true);
        later.SupplyDate = new DateTime(2027, 11, 5);

        Assert.DoesNotContain("Datum zdanitelného plnění", Render(data, same));
        var html = Render(data, later);
        Assert.Contains("Datum zdanitelného plnění", html);
        Assert.Contains("05.11.2027", html);
    }

    [Fact(DisplayName = "A non-payer's supply date prints as the plain date of supply")]
    public void NonPayer_SupplyDate()
    {
        var invoice = Shopfront(payer: false);
        invoice.SupplyDate = new DateTime(2027, 11, 5);

        var html = Render(Books(payer: false), invoice);

        Assert.Contains("Datum plnění", html);
        Assert.DoesNotContain("zdanitelného", html);
    }

    [Fact(DisplayName = "A discount hides the tax base from the totals, so the payer's invoice adds the VAT recap at each rate")]
    public void Payer_Discount_PrintsTheRecap()
    {
        var html = Render(Books(payer: true), Shopfront(payer: true, discount: 1_000));

        Assert.Contains("Sazba", html);
        Assert.Contains("Základ", html);
        Assert.Contains($"DPH 21{Sp}%", html);
        Assert.Contains($"17{Sp}200,00{Sp}Kč", html);
        Assert.Contains($"3{Sp}612,00{Sp}Kč", html);
        Assert.Contains("Sleva", html);
    }

    [Fact(DisplayName = "One rate over the whole subtotal needs no recap, since the totals already show the base")]
    public void Payer_OneRate_NoRecap()
    {
        var html = Render(Books(payer: true), Shopfront(payer: true));

        Assert.DoesNotContain("Sazba", html);
    }

    [Fact(DisplayName = "An invoice in euros prints the VAT, the base and the ČNB rate in Czech crowns")]
    public void Payer_Euros_PrintsCrowns()
    {
        var invoice = Shopfront(payer: true, currency: "EUR");

        var html = Render(Books(payer: true), invoice, rate: (from, to, _) => from == "EUR" && to == "CZK" ? 25m : null);

        Assert.Contains($"3{Sp}822,00{Sp}€", html);
        Assert.Contains($"22{Sp}022,00{Sp}€ EUR", html);
        Assert.Contains($"DPH v CZK: 95{Sp}550,00{Sp}Kč", html);
        Assert.Contains("Základ v CZK", html);
        Assert.Contains($"455{Sp}000,00{Sp}Kč", html);
        Assert.Contains("Kurz ze dne 08.11.2027: 1 EUR = 25 CZK", html);
        Assert.DoesNotContain("Číslo účtu", html);
    }

    [Fact(DisplayName = "A reverse-charge sale prints \"daň odvede zákazník\" and the customer's DIČ")]
    public void ReverseCharge()
    {
        var invoice = Shopfront(payer: true, code: "CZ:reverse-charge-sale", customer: "CUS-DE-1");

        var html = Render(Books(payer: true), invoice);

        Assert.Contains("daň odvede zákazník", html);
        Assert.Contains("DIČ: DE811907980", html);
        Assert.DoesNotContain("Reverse charge: the customer accounts for the tax.", html);
    }

    [Fact(DisplayName = "A line discount and, when prices hold the VAT, the unit price without it print under the line")]
    public void LineNotes()
    {
        var invoice = Shopfront(payer: true);
        invoice.PricesIncludeTax = true;
        invoice.LineItems[1].Discount = 700;

        var html = Render(Books(payer: true), invoice);

        Assert.Contains($"Cena za MJ bez DPH 10{Sp}330,58{Sp}Kč", html);
        Assert.Contains($"Sleva 700,00{Sp}Kč, Cena za MJ bez DPH 785,12{Sp}Kč", html);
        Assert.Contains("Ceny jsou uvedeny včetně DPH.", html);
    }

    [Fact(DisplayName = "Every template prints the Czech wording, dates and amounts")]
    public void EveryTemplate()
    {
        foreach (var template in new[]
                 {
                     InvoiceTemplateFactory.CreateProfessionalTemplate(), InvoiceTemplateFactory.CreateModernTemplate(),
                     InvoiceTemplateFactory.CreateClassicTemplate(), InvoiceTemplateFactory.CreateElegantTemplate(),
                     InvoiceTemplateFactory.CreateRibbonTemplate()
                 })
        {
            var html = Render(Books(payer: false), Shopfront(payer: false), template);

            Assert.Contains("<html lang=\"cs\">", html);
            Assert.Contains("Odběratel", html);
            Assert.Contains("08.11.2027", html);
            Assert.Contains($"18{Sp}200,00{Sp}Kč", html);
            Assert.Contains("Nejsem plátce DPH.", html);
            Assert.DoesNotContain("Bill To", Visible(html));
            Assert.DoesNotContain("Subtotal", Visible(html));
        }
    }

    [Fact(DisplayName = "With Czech printing off, the words, dates and amounts are English and the Czech particulars stay")]
    public void PrintInCzechOff_KeepsTheParticulars()
    {
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();
        template.PrintInCzech = false;

        var html = Render(Books(payer: false), Shopfront(payer: false), template);

        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains("INVOICE", html);
        Assert.Contains(">Bill To<", html);
        Assert.Contains("November 8, 2027", html);
        Assert.Contains("Kč18,200.00 CZK", html);
        Assert.Contains("IČO: 08763453", html);
        Assert.Contains(CzechIds.TradeRegisterEntry, html);
        Assert.Contains("Nejsem plátce DPH.", html);
        Assert.Contains("Bank account", html);
    }

    [Fact(DisplayName = "A quote prints as a Czech nabídka with its validity date")]
    public void Quote()
    {
        var data = Books(payer: false);
        var quote = new Quote
        {
            Id = "QUO-1", QuoteNumber = "N-2027-7", CustomerId = "CUS-CZ-1", IssueDate = new DateTime(2027, 11, 8), ValidUntil = new DateTime(2027, 12, 8),
            OriginalCurrency = "CZK", LineItems = [new LineItem { Description = "Shop front logo", Quantity = 1, UnitPrice = 12_500, TaxCodeId = "CZ:none" }],
            Subtotal = 12_500, Total = 12_500
        };

        var html = WebUtility.HtmlDecode(new InvoiceHtmlRenderer(SalesTaxTestRules.Service("CZ"), DefaultTranslationProvider.Instance)
            .RenderQuote(quote, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "Kč"));

        Assert.Contains("NABÍDKA", html);
        Assert.Contains("Číslo nabídky", html);
        Assert.Contains("Platnost do", html);
        Assert.Contains("08.12.2027", html);
        Assert.Contains("Nejsem plátce DPH.", html);
    }

    [Fact(DisplayName = "The template designer previews a Czech invoice with the company's own IČO, register entry, VAT state and account")]
    public void DesignerPreview()
    {
        var renderer = new InvoiceHtmlRenderer(SalesTaxTestRules.Service("CZ"), DefaultTranslationProvider.Instance);
        var template = InvoiceTemplateFactory.CreateProfessionalTemplate();

        var nonPayer = WebUtility.HtmlDecode(renderer.RenderCzechPreview(template, Books(payer: false))!);
        var payer = WebUtility.HtmlDecode(renderer.RenderCzechPreview(template, Books(payer: true))!);

        Assert.Contains("IČO: 08763453", nonPayer);
        Assert.Contains(CzechIds.TradeRegisterEntry, nonPayer);
        Assert.Contains("Nejsem plátce DPH.", nonPayer);
        Assert.Contains("19-2000145399/0800", nonPayer);
        Assert.Contains("Ukázkový odběratel s.r.o.", nonPayer);
        Assert.Contains($"18{Sp}200,00{Sp}Kč", nonPayer);
        Assert.Contains("DIČ: CZ8857121009", payer);
        Assert.DoesNotContain("Nejsem plátce DPH", payer);
        Assert.Contains($"22{Sp}022,00{Sp}Kč", payer);
    }

    [Fact(DisplayName = "The designer keeps its ordinary preview for a company outside Czechia")]
    public void DesignerPreview_OtherCountries()
    {
        var data = Books(payer: false);
        data.Settings.Company.Country = "Canada";

        Assert.Null(new InvoiceHtmlRenderer(SalesTaxTestRules.Service("CZ")).RenderCzechPreview(InvoiceTemplateFactory.CreateProfessionalTemplate(), data));
    }

    [Fact(DisplayName = "Until the Czech pack is switched on, a Czech company's invoice prints as before")]
    public void PackOff_PrintsEnglish()
    {
        CzechPack.Ready = false;

        var html = Render(Books(payer: false), Shopfront(payer: false));

        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains(">Bill To<", html);
        Assert.DoesNotContain("Nejsem plátce DPH", html);
    }
}
