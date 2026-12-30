using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Portal;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Mobile.V2;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The portal's link to an invoice is kept on the invoice, so a WhatsApp message can carry it after the send.</summary>
public class InvoiceSendPortalLinkTests
{
    private const string Link = "https://argorobots.com/invoice/9c4e7a1b2d3f";

    private static Invoice NewInvoice(string? link = null) => new() { Id = "INV/26-27/0438", InvoiceNumber = "INV/26-27/0438", OriginalCurrency = "INR", PortalUrl = link };

    [Fact]
    public async Task APublishKeepsTheInvoicesLink()
    {
        var portal = new FakeInvoicePortal();
        portal.Replies.Enqueue(new PortalPublishResponse { Success = true, EmailSent = true, InvoiceUrl = Link });
        var invoice = NewInvoice();

        await new InvoiceSendService(portal, null).PublishAsync(invoice, new CompanyData(), new InvoiceTemplate());

        Assert.Equal(Link, invoice.PortalUrl);
    }

    [Fact]
    public async Task AResendKeepsTheLinkTheSendMissed()
    {
        var portal = new FakeInvoicePortal();
        portal.Replies.Enqueue(new PortalPublishResponse { Success = true, EmailSent = true, InvoiceUrl = Link });
        var invoice = NewInvoice();

        await new InvoiceSendService(portal, null).RepublishAsync(invoice, new CompanyData(), new InvoiceTemplate());

        Assert.Equal(Link, invoice.PortalUrl);
    }

    [Fact]
    public async Task AFailedPublishOrOneWithNoLinkLeavesTheKeptLink()
    {
        var portal = new FakeInvoicePortal();
        portal.Replies.Enqueue(new PortalPublishResponse { Success = false, InvoiceUrl = "https://argorobots.com/invoice/other" });
        portal.Replies.Enqueue(new PortalPublishResponse { Success = true, EmailSent = true });
        var invoice = NewInvoice(Link);
        var sender = new InvoiceSendService(portal, null);

        await sender.PublishAsync(invoice, new CompanyData(), new InvoiceTemplate());
        await sender.RepublishAsync(invoice, new CompanyData(), new InvoiceTemplate());

        Assert.Equal(Link, invoice.PortalUrl);
    }
}
