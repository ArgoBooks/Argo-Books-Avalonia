using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.Nonprofit;
using Xunit;

namespace ArgoBooks.Tests.Services.Nonprofit;

/// <summary>A receipt's email goes through the invoice email service with the organization as the sender and the message kept as written.</summary>
public class NonprofitEmailTests
{
    [Fact]
    public void Message_KeepsItsLines_AndNothingInItIsReadAsMarkup()
    {
        var html = NonprofitEmail.Html("Dear <Jane>,\n\nThanks & regards\nLakeview");

        Assert.Contains("<p>Dear &lt;Jane&gt;,</p><p>Thanks &amp; regards<br>Lakeview</p>", html);
    }

    [Fact]
    public void Request_SendsFromTheOrganization_WithTheReceiptAttached()
    {
        var books = new NonprofitTestBooks("Canada", "CAD");
        var donor = books.Donor("Margaret A. Thompson", email: " margaret@example.com ");

        var request = NonprofitEmail.Request(books.Data, donor, "2026-0142", "Your 2026 receipt", "Thank you.", [1, 2, 3], "Receipt-2026-0142.pdf");

        Assert.Equal(("margaret@example.com", "Margaret A. Thompson", "Lakeview Harvest Food Bank", "office@lakeview.example"),
            (request.To, request.ToName, request.FromName, request.ReplyTo));
        Assert.Equal(("2026-0142", "AQID", "Receipt-2026-0142.pdf", "Your 2026 receipt"),
            (request.InvoiceId, request.PdfAttachment, request.PdfFilename, request.Subject));
    }

    [Theory]
    [InlineData("UNAUTHORIZED", true)]
    [InlineData("NETWORK_ERROR", true)]
    [InlineData("RATE_LIMITED", true)]
    [InlineData("INVALID_EMAIL", false)]
    public void Batch_StopsOnlyOnErrorsEveryLaterEmailWouldMeet(string code, bool stops) =>
        Assert.Equal(stops, NonprofitEmail.StopsBatch(new InvoiceEmailResponse { Success = false, ErrorCode = code }));

    [Fact]
    public void Batch_GoesOnAfterASentEmail() =>
        Assert.False(NonprofitEmail.StopsBatch(new InvoiceEmailResponse { Success = true, ErrorCode = "UNAUTHORIZED" }));
}
