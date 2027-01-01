using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.PurchaseOrders;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// On the free plan an invoice, quote or purchase order PDF carries a small "Made with Argo Books" link
/// to the home page, with one source for every document. Premium prints none.
/// </summary>
public class MadeWithArgoBooksTests
{
    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Acme Studio";
        data.Customers.Add(new Core.Models.Entities.Customer { Id = "CUS-001", Name = "Bright Ltd" });
        return data;
    }

    private static Invoice SampleInvoice() => new()
    {
        Id = "INV-1", InvoiceNumber = "#INV-1", CustomerId = "CUS-001",
        IssueDate = new DateTime(2026, 9, 1), DueDate = new DateTime(2026, 10, 1),
        LineItems = [new LineItem { Description = "Design work", Quantity = 1m, UnitPrice = 100m }],
        Subtotal = 100m, Total = 100m, Balance = 100m
    };

    private static Quote SampleQuote() => new()
    {
        Id = "QUO-1", QuoteNumber = "#QUO-1", CustomerId = "CUS-001",
        IssueDate = new DateTime(2026, 9, 1), ValidUntil = new DateTime(2026, 10, 1),
        LineItems = [new LineItem { Description = "Design work", Quantity = 1m, UnitPrice = 100m }],
        Subtotal = 100m, Total = 100m
    };

    private static PurchaseOrder SampleOrder() => new()
    {
        Id = "PO-1", PoNumber = "PO-1", OrderDate = new DateTime(2026, 9, 1), ExpectedDeliveryDate = new DateTime(2026, 9, 8),
        Subtotal = 10m, Total = 10m, OriginalCurrency = "CAD"
    };

    private static string PurchaseOrderPdf(bool madeWithLine)
    {
        var pdf = PurchaseOrderPdfRenderer.Render(SampleOrder(), Company(), madeWithLine);
        var text = Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF", text);
        return text;
    }

    [Fact]
    public void AnInvoice_OnTheFreePlan_EndsWithTheLink()
    {
        var html = new InvoiceHtmlRenderer().RenderInvoice(SampleInvoice(), InvoiceTemplateFactory.CreateProfessionalTemplate(), Company(),
            madeWithLine: true);

        var link = html.IndexOf("https://argorobots.com/?source=made-with-argo", StringComparison.Ordinal);
        Assert.True(link >= 0);
        Assert.True(link < html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(MadeWithArgoBooks.Text, html);
    }

    [Fact]
    public void AnInvoice_OnPremium_HasNoLink()
    {
        var html = new InvoiceHtmlRenderer().RenderInvoice(SampleInvoice(), InvoiceTemplateFactory.CreateProfessionalTemplate(), Company(),
            madeWithLine: false);

        Assert.DoesNotContain(MadeWithArgoBooks.Text, html);
        Assert.DoesNotContain(MadeWithArgoBooks.Source, html);
    }

    [Fact]
    public void AQuote_OnTheFreePlan_EndsWithTheLinkOnce()
    {
        var html = new InvoiceHtmlRenderer().RenderQuote(SampleQuote(), InvoiceTemplateFactory.CreateProfessionalTemplate(), Company(),
            madeWithLine: true);

        var link = html.IndexOf(MadeWithArgoBooks.Url, StringComparison.Ordinal);
        Assert.True(link >= 0);
        Assert.Equal(link, html.LastIndexOf(MadeWithArgoBooks.Url, StringComparison.Ordinal));
        Assert.True(link < html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AQuote_OnPremium_HasNoLink()
    {
        var html = new InvoiceHtmlRenderer().RenderQuote(SampleQuote(), InvoiceTemplateFactory.CreateProfessionalTemplate(), Company(),
            madeWithLine: false);

        Assert.DoesNotContain(MadeWithArgoBooks.Text, html);
        Assert.DoesNotContain(MadeWithArgoBooks.Source, html);
    }

    [Fact]
    public void APurchaseOrder_OnTheFreePlan_LinksToTheHomePage()
    {
        Assert.Contains("argorobots.com/?source=made-with-argo", PurchaseOrderPdf(madeWithLine: true));
    }

    [Fact]
    public void APurchaseOrder_OnPremium_HasNoLink()
    {
        Assert.DoesNotContain("argorobots.com", PurchaseOrderPdf(madeWithLine: false));
    }
}
